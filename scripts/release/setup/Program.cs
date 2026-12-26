using System;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using System.Threading;
using System.Diagnostics;
using System.Text.RegularExpressions;

static class Program
{
    const string Title = "归序 2.0 · 安装与维护";
    static void Show(string text) { MessageBox.Show(text,Title); }
    static bool Ask(string text)
    {
        return MessageBox.Show(text,Title,MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes;
    }
    [STAThread]
    static int Main(string[] args)
    {
        Application.EnableVisualStyles();
        try
        {
            var app = new Installation(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","Orderly2"));
            string mode = args.Length == 0 ? "--setup" : args[0];
            if (mode=="--uninstall")
            {
                string temp=Path.Combine(Path.GetTempPath(),"Orderly-"+Guid.NewGuid().ToString("N")+".exe");
                File.Copy(Application.ExecutablePath,temp);
                Process.Start(new ProcessStartInfo(temp,"--remove"){WorkingDirectory=Path.GetTempPath(),UseShellExecute=false});
                return 0;
            }
            using (var gate = new Mutex(false,@"Local\Orderly2-Install"))
            {
                bool acquired;
                try { acquired=gate.WaitOne(0); } catch (AbandonedMutexException) { acquired=true; }
                if (!acquired) { Show("已有安装或维护操作，请稍后重试。"); return 1; }
                try
                {
                    if (mode=="--launch") { Start(app); return 0; }
                    if (mode=="--remove")
                    {
                        if (Ask("卸载当前用户的归序？所有已安装版本将移除，个人资料、主题与文件恢复区会保留。"))
                        {
                            app.Remove();
                            Show("已卸载，个人资料已保留。");
                        }
                        return 0;
                    }
                    string path = null, expected = null;
                    bool bundled=mode=="--setup";
                    if (mode=="--apply" && args.Length==4) {
                        path=args[1]; expected=args[2];
                        try {
                            using (var parent=Process.GetProcessById(int.Parse(args[3])))
                                if (!parent.WaitForExit(30000)) throw new InvalidDataException("请完全退出归序后再更新。");
                        } catch (ArgumentException) { }
                    }
                    else if (!bundled) throw new InvalidDataException("请从归序的系统设置中选择更新包。");
                    using (var package=bundled ? Assembly.GetExecutingAssembly().GetManifestResourceStream("payload") : File.OpenRead(path))
                    {
                        if (package==null) throw new InvalidDataException("请运行包含完整程序的安装包。");
                        var id=Installation.Inspect(package);
                        if (bundled) expected=Installation.Digest(package);
                        if (!Ask("为当前用户安装归序 " + id + "？\n\n" + app.Root + "\n来源  " + (path??"内置发行包") +
                            "\nSHA-256  " + expected + "\n\n仅运行你信任的包。将使用临时资料测试启动，请先完全退出正在运行的安装版。")) return 0;
                        app.Apply(package,expected);
                    }
                    if (Ask("安装完成。现在打开归序？")) Start(app);
                }
                finally { gate.ReleaseMutex(); }
            }
            return 0;
        }
        catch (Exception ex) { Show("操作未完成。\n"+ex.Message); return 1; }
    }
    static void Start(Installation app)
    {
        Process.Start(new ProcessStartInfo(app.ProgramPath) {WorkingDirectory=Path.GetDirectoryName(app.ProgramPath),UseShellExecute=false});
    }
}
