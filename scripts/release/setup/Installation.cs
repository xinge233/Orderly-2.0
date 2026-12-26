// Built with the Windows .NET Framework compiler so installation has no SDK prerequisite.
using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.Win32;

internal sealed class Installation
{
    const string Uninstall = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Orderly2";
    internal readonly string Root;
    readonly string pointer, launcher;
    internal Installation(string root)
    {
        Root = Path.GetFullPath(root);
        pointer = Path.Combine(Root, "active");
        launcher = Path.Combine(Root, "Orderly.Launcher.exe");
    }
    static void Verify(bool valid, string message)
    {
        if (!valid) throw new InvalidDataException(message);
    }
    static void Local(string path)
    {
        if (File.Exists(path) || Directory.Exists(path))
            Verify((File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0, "路径包含重定向。");
    }
    internal string Active
    {
        get {
            Local(Root);
            Local(pointer);
            if (!File.Exists(pointer)) return null;
            string version = File.ReadAllText(pointer).Trim();
            Verify(Regex.IsMatch(version, @"\A[0-9]{14}\z"), "版本指针无效。");
            Local(VersionPath(version));
            return version;
        }
    }
    string VersionPath(string id) { return Path.Combine(Root, "v" + id); }
    internal string ProgramPath { get { return Path.Combine(VersionPath(Active), "Orderly.exe"); } }

    internal static string Digest(Stream source)
    {
        source.Position = 0;
        using (var sha = SHA256.Create())
            return BitConverter.ToString(sha.ComputeHash(source)).Replace("-", "");
    }
    static string Inside(string dir, string relative)
    {
        string path = dir;
        foreach (string segment in relative.Split('/'))
        {
            Verify(Regex.IsMatch(segment, @"\A[A-Za-z0-9_@.-]{1,128}\z") &&
                   !segment.EndsWith(".") && !Regex.IsMatch(segment, @"^(CON|AUX|PRN|NUL|COM[0-9]|LPT[0-9])(\.|$)", RegexOptions.IgnoreCase),
                   "压缩包包含无效路径。");
            path = Path.Combine(path, segment);
            Local(path);
        }
        return path;
    }
    static string Prefix(ZipArchive archive)
    {
        Verify(archive.Entries.Count > 0 && archive.Entries.Count <= 4096, "文件数量不正确。");
        string name = archive.Entries[0].FullName.Split('/')[0];
        Verify(Regex.IsMatch(name, @"\AOrderly-2\.0-P4-win-x64-[0-9]{8}-[0-9]{6}\z"), "请选择归序 2.0 P4 的 Windows x64 发行包。");
        return name;
    }
    static string Id(string prefix) { return prefix.Substring(prefix.Length - 15).Replace("-", ""); }
    internal static string Inspect(Stream stream)
    {
        stream.Position = 0;
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Read, true)) return Id(Prefix(zip));
    }
    static void Extract(ZipArchive zip, string prefix, string dir)
    {
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long budget = 512L << 20;
        byte[] buffer = new byte[65536];
        foreach (var item in zip.Entries)
        {
            Verify(item.FullName.StartsWith(prefix + "/", StringComparison.Ordinal), "发行目录不一致。");
            string relative = item.FullName.Substring(prefix.Length + 1);
            string dest = Inside(dir, relative);
            Verify(paths.Add(relative) && item.Length <= budget, "重复文件或超出体积限制。");
            Directory.CreateDirectory(Path.GetDirectoryName(dest));
            using (Stream input = item.Open())
            using (Stream output = File.Open(dest, FileMode.CreateNew, FileAccess.Write))
            {
                long remaining = item.Length;
                int n;
                while ((n = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    Verify((remaining -= n) >= 0, "解压长度错误。");
                    output.Write(buffer, 0, n);
                }
                Verify(remaining == 0, "文件不完整。");
                budget -= item.Length;
            }
        }
        foreach (var required in new[] {"Orderly.exe","Orderly.dll","Orderly.McpBridge.exe","Orderly.Manager.exe",
            "runtime/dotnet.exe","ui/index.html","ui/runtime.js","build.txt","builtin.json","features/schedule.dll","features/files.dll"})
            Verify(paths.Contains(required), "缺少必要文件 " + required);
        Verify(File.ReadAllText(Path.Combine(dir,"build.txt")).Trim() == Id(prefix), "版本号不一致。");
        using (var list = new StreamWriter(File.Open(Path.Combine(dir, "inventory"), FileMode.CreateNew)))
            foreach (string path in paths) list.WriteLine(path);
    }
    static void Probe(string dir)
    {
        var probe = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(dir), ".probe-" + Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            string test = Path.Combine(probe, "health.json");
            File.WriteAllText(test, "[{\"expect\":{\"#review\":1,\"#schedule\":1,\"#files\":1,\"[role=alert]\":0}}]");
            var start = new ProcessStartInfo(Path.Combine(dir,"Orderly.exe"), "--smoke") {
                UseShellExecute=false, WorkingDirectory=dir, WindowStyle=ProcessWindowStyle.Hidden };
            start.EnvironmentVariables["ORDERLY_DIAGNOSTICS"] = probe;
            start.EnvironmentVariables["ORDERLY_SCENARIO"] = test;
            start.EnvironmentVariables.Remove("DEEPSEEK_API_KEY");
            using (var child = Process.Start(start))
            {
                if (!child.WaitForExit(45000)) { child.Kill(); throw new TimeoutException(); }
                Verify(child.ExitCode == 0 && File.Exists(Path.Combine(probe,"smoke.txt")), "新版本未通过启动检查。请检查 WebView2 运行环境。");
            }
        }
        finally { TryClean(probe); }
    }
    static void TryClean(string temporary)
    {
        try { Local(temporary); Directory.Delete(temporary, true); }
        catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
    void EnsureIdle()
    {
        if (Active == null) return;
        foreach (var process in Process.GetProcessesByName("Orderly"))
        using (process)
        {
            string exe;
            try { exe = process.MainModule.FileName; }
            catch (InvalidOperationException) { continue; }
            catch (System.ComponentModel.Win32Exception) { continue; }
            Verify(!exe.StartsWith(Root + "\\", StringComparison.OrdinalIgnoreCase), "请先从托盘或主窗口完全退出归序，然后重新操作。");
        }
    }
    internal void Apply(Stream source, string expected)
    {
        Verify(source.Length <= (300L << 20) && Digest(source).Equals(expected, StringComparison.OrdinalIgnoreCase), "SHA-256 不一致。请重新核对可信来源的校验值。");
        string old = Active, next = Inspect(source);
        Verify(old == null || string.CompareOrdinal(next,old)>0, "安装版已是相同或更新版本。");
        Directory.CreateDirectory(Root);
        Local(launcher);
        if (old == null) Verify(!Directory.EnumerateFileSystemEntries(Root).Any(), "安装目录已有文件，请先检查。");
        EnsureIdle();
        var stage = Directory.CreateDirectory(Path.Combine(Root,".stage-"+Guid.NewGuid().ToString("N").Substring(0,16))).FullName;
        var dest = VersionPath(next);
        string temp = pointer + "." + Guid.NewGuid().ToString("N");
        bool moved=false, copied=false;
        try {
            source.Position=0;
            using (var zip=new ZipArchive(source,ZipArchiveMode.Read,true)) Extract(zip,Prefix(zip),stage);
            Probe(stage);
            EnsureIdle();
            Directory.Move(stage,dest);
            moved=true;
            if (old == null)
            {
                File.Copy(Path.Combine(dest,"Orderly.Manager.exe"),launcher);
                copied=true;
                Register(true);
            }
            File.WriteAllText(temp,next);
            if (old==null) File.Move(temp,pointer);
            else File.Replace(temp,pointer,null);
        }
        catch {
            if (copied) { Register(false); File.Delete(launcher); }
            if (moved) TryClean(dest); else TryClean(stage);
            throw;
        }
        finally { File.Delete(temp); }
    }

    // Only delete inventoried files under known version folders. Leave foreign files alone.
    internal void Remove()
    {
        Verify(Active != null, "未找到已安装的归序。");
        EnsureIdle();
        var plans = new List<Tuple<string,string[]>>();
        foreach (string dir in Directory.GetDirectories(Root))
        {
            if (!Regex.IsMatch(Path.GetFileName(dir),@"\Av[0-9]{14}\z")) continue;
            Local(dir);
            string inventory = Path.Combine(dir,"inventory");
            Local(inventory);
            if (!File.Exists(inventory)) continue;
            plans.Add(Tuple.Create(dir, File.ReadAllLines(inventory).Select(p=>Inside(dir,p)).ToArray()));
        }
        foreach (var plan in plans)
        {
            var parents = new HashSet<string>();
            foreach (var path in plan.Item2)
            {
                File.Delete(path);
                for (var d = Path.GetDirectoryName(path); d != plan.Item1; d=Path.GetDirectoryName(d)) parents.Add(d);
            }
            foreach (var d in parents.OrderByDescending(p=>p.Length)) Empty(d);
            File.Delete(Path.Combine(plan.Item1,"inventory"));
            Empty(plan.Item1);
        }
        Register(false);
        File.Delete(launcher);
        File.Delete(pointer);
        Empty(Root);
    }
    static void Empty(string path)
    {
        if (Directory.Exists(path) && !Directory.EnumerateFileSystemEntries(path).Any()) Directory.Delete(path);
    }
    void Register(bool install)
    {
#if FIXTURE
        string shortcut = Path.Combine(Root, "test.lnk");
#else
        string shortcut = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs),"归序 2.0.lnk");
#endif
        if (install)
        {
            Verify(!File.Exists(shortcut),"开始菜单已有同名快捷方式。");
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            dynamic link = shell.CreateShortcut(shortcut);
            link.TargetPath = launcher;
            link.Arguments = "--launch";
            link.WorkingDirectory = Root;
            link.Save();
        }
        else if (File.Exists(shortcut))
        {
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            dynamic link = shell.CreateShortcut(shortcut);
            if (string.Equals((string)link.TargetPath,launcher,StringComparison.OrdinalIgnoreCase)) File.Delete(shortcut);
        }
#if !FIXTURE
        if (!install) Registry.CurrentUser.DeleteSubKeyTree(Uninstall,false);
        else using (var key=Registry.CurrentUser.CreateSubKey(Uninstall))
        {
            key.SetValue("DisplayName","归序 2.0");
            key.SetValue("DisplayVersion","2.0 P4");
            key.SetValue("InstallLocation",Root);
            key.SetValue("UninstallString","\"" + launcher + "\" --uninstall");
            key.SetValue("NoModify",1);
            key.SetValue("NoRepair",1);
        }
#endif
    }
}
