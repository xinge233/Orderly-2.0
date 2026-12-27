using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Orderly.Runtime;

namespace Orderly.Desktop;

sealed partial class Workbench
{
    sealed record Options(bool Offline=false, bool Floating=false, bool Resident=false);
    Options settings = new();
    string optionFile = "", build = "开发版", accent = "#156b61";
    bool reduceEntry, quitting;
    bool TestRun => smoke || measure || idle;
    static readonly string Manager = Path.Combine(AppContext.BaseDirectory,"Orderly.Manager.exe");

    void LoadSystem(string home)
    {
        optionFile=Path.Combine(home,"desktop.json");
        try
        {
            if (File.Exists(optionFile))
                settings=JsonSerializer.Deserialize<Options>(File.ReadAllText(optionFile)) ?? throw new InvalidDataException();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            settings = new(Offline:true);
        }
        var stamp=Path.Combine(AppContext.BaseDirectory,"build.txt");
        if (File.Exists(stamp) && File.ReadAllText(stamp).Trim() is string text && Regex.IsMatch(text,@"\A[0-9]{14}\z"))
            build=text;
    }

    void RefreshEntry()
    {
        if (!TestRun && !safeMode && !closing && (settings.Floating || settings.Resident || entryEventsHooked)) ConfigureEntry(settings.Floating, settings.Resident, accent, reduceEntry);
    }
    void EntryNavigate(string page)
    {
        if (closing || !EntryIsAllowedPage(page)) return;
        PrepareEntryRestore();
        releaseAfter = null;
        if (released)
        {
            wakePage = page;
            ResumeView();
        }
        else if (wakePage != null) wakePage = page;
        Show();
        if (WindowState==WindowState.Minimized) WindowState=WindowState.Normal;
        Activate();
        if (wakePage == null) Send(new { navigate=page });
    }

    async Task SetOption(string key,bool enable)
    {
        var next = key switch {
            "offline" => settings with { Offline=enable },
            "floating" => settings with { Floating=enable },
            "resident" => settings with { Resident=enable },
            _ => throw new InvalidDataException("没有此选项。")
        };
        if (settings.Offline && !next.Offline && !TestRun && !Approve("退出离线模式？联网操作仍需单独确认。"))
            throw new OperationCanceledException();
        if (!settings.Offline && next.Offline)
        {
            foreach (var s in hub.Services) await hub.DisconnectAsync(s.Id,false);
            foreach (var p in hub.Workspace!.Packages.Where(p=>p.Generation!=null && p.Kind=="native"))
                await hub.Workspace.DisableAsync(p.Id,false);
        }
        var temp=optionFile+"."+Guid.NewGuid().ToString("N");
        File.WriteAllText(temp,JsonSerializer.Serialize(next));
        File.Move(temp,optionFile,true);
        settings=next;
        RefreshEntry();
    }

    void Online()
    {
        if (settings.Offline) throw new InvalidDataException("离线模式已停用此功能，请到系统设置调整。");
    }

    object SystemState(string? message=null) => new {
        settings.Offline,settings.Floating,settings.Resident,build,message,
        canUpdate=File.Exists(Manager), paired=export?.IsWrite==true ? export.State : null
    };

    string Report()
    {
        // Positive list. Never serialize exception text, paths, request arguments, titles or service URLs.
        var ws=hub.Workspace!;
        return JsonSerializer.Serialize(new {
            format=1, build, os=Environment.OSVersion.Version.ToString(), runtime=Environment.Version.ToString(),
            webview=view.CoreWebView2.Environment.BrowserVersionString,
            settings.Offline,settings.Floating,settings.Resident,safeMode,
            modules=ws.Features.Length, packages=ws.Packages.Length, connections=hub.Services.Count(s=>s.Connected),
            operations=hub.History.Length, uncertain=ws.History.Count(c=>c.State=="uncertain"),
            pending=ws.History.Count(c=>c.State=="pending"), managedMiB=GC.GetTotalMemory(false)/1048576,
            privateMiB=Process.GetCurrentProcess().PrivateMemorySize64/1048576
        },new JsonSerializerOptions{WriteIndented=true});
    }

    string SaveReport()
    {
        var text=Report();
        if (TestRun) { File.WriteAllText(Path.Combine(output,"support.json"),text); return "已导出测试报告"; }
        if (!Review("导出诊断", "只保存下列内容到本机，不会上传。\n\n"+text)) throw new OperationCanceledException();
        var picker=new SaveFileDialog { Filter="本地诊断文件|*.json",FileName="Orderly-support.json",OverwritePrompt=true };
        if (picker.ShowDialog(this)!=true) throw new OperationCanceledException();
        File.WriteAllText(picker.FileName,text);
        return "诊断报告已保存在本机。";
    }

    async Task<string> UpdateAsync(bool local,string digest,CancellationToken token)
    {
        if (!local) Online();
        if (TestRun || !File.Exists(Manager)) throw new InvalidDataException("请使用完整发行版。");
        string package;
        if (local)
        {
            if (!Regex.IsMatch(digest,@"\A[0-9a-fA-F]{64}\z")) throw new InvalidDataException("请先粘贴可信来源的 64 位 SHA-256。");
            var picker=new OpenFileDialog { Filter="归序完整包|*.zip",CheckFileExists=true };
            if (picker.ShowDialog(this)!=true) throw new OperationCanceledException();
            package=picker.FileName;
            if (new DriveInfo(Path.GetPathRoot(package)!).DriveType!=DriveType.Fixed)
                throw new InvalidDataException("请先将安装包保存到本机固定磁盘。");
        }
        else
        {
            if (!Approve("连接 GitHub 检查 xinge233/Orderly-2.0 的最新正式发行包？不会发送工作区资料。"))
                throw new OperationCanceledException();
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(120));
            using var client=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false})
                {MaxResponseContentBufferSize=1024*1024};
            client.DefaultRequestHeaders.UserAgent.ParseAdd("Orderly/2.0");
            var feed=new ReleaseFeed(client);
            var release=await feed.CheckAsync(build,timeout.Token);
            if (release==null) return "GitHub 未提供更新的兼容正式发行包。";
            if (!Review("下载",release.Name+"\n约 "+release.Size/1048576+" MiB\nSHA-256  "+release.Digest+
                "\n\n将下载到本机临时目录，安装前还会询问。")) throw new OperationCanceledException();
            digest=release.Digest;
            package=Path.Combine(Path.GetTempPath(),"Orderly-"+Guid.NewGuid().ToString("N")+".zip");
            try { await feed.DownloadAsync(release,package,timeout.Token); }
            catch { File.Delete(package); throw; }
        }
        using (var stream=File.OpenRead(package))
        {
            if (stream.Length>ReleaseFeed.Limit || !Convert.ToHexString(await SHA256.HashDataAsync(stream,token)).Equals(digest,StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("校验失败，未启动安装。");
        }
        if (closing || !Approve("包校验通过。退出归序并打开安装器？请先保存草稿。安装到当前用户目录，ZIP 运行目录不会被覆盖。"))
            throw new OperationCanceledException();
        var info=new ProcessStartInfo(Manager){UseShellExecute=false};
        foreach (string arg in new[]{"--apply",package,digest,Environment.ProcessId.ToString()}) info.ArgumentList.Add(arg);
        info.Environment.Remove("DEEPSEEK_API_KEY");
        Process.Start(info);
        quitting=true;
        _=Dispatcher.InvokeAsync(Close);
        return "已启动安装器。";
    }

    async Task ShareCreateAsync()
    {
        if (TestRun || !Approve("仅限可信的本机连接。允许配对一个客户端提出新建安排请求？每笔写入均需在本机再次批准。将撤销旧连接。"))
            throw new OperationCanceledException();
        await RevokeAsync();
        export = new(hub,AppContext.BaseDirectory, pid=>Dispatcher.InvokeAsync(()=>
            Approve($"允许桥接进程 {pid} 提出新建安排请求？无法验证上游应用身份。")).Task,
            (detail,ct)=>Dispatcher.InvokeAsync(()=>Review("外部新建安排",detail,ct),System.Windows.Threading.DispatcherPriority.Normal,ct).Task);
        export.WriteCommitted += () => Dispatcher.BeginInvoke(new Action(()=>Send(new {changed=true})));
        ShowPairing(export.Pairing);
    }
}
