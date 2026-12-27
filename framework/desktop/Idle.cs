using System.IO;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Wpf;

namespace Orderly.Desktop;

sealed partial class Workbench
{
    readonly DispatcherTimer idleTimer = new() { Interval = TimeSpan.FromSeconds(15) };
    string profileHome = "";
    string? wakePage, restoreFile;
    bool released, checkingIdle;
    DateTime? releaseAfter;
    DateTime lastUse = DateTime.UtcNow;

    void ArmRelease() => releaseAfter = DateTime.UtcNow.AddMinutes(2);
    bool CanDiscard() => !closing && !released && !IsVisible && !changing && calls.Count == 0 &&
        export == null && wakePage == null && !safeMode &&
        hub.Workspace!.History.All(x => x.State is not ("pending" or "executing" or "uncertain"));

    async void CheckIdle(object? sender, EventArgs args)
    {
        if (closing || checkingIdle || changing || calls.Count != 0) return;
        checkingIdle = true;
        try
        {
            if (DateTime.UtcNow - lastUse > TimeSpan.FromSeconds(35))
            {
                await Task.Run(hub.Workspace!.TrimBackends);
                lastUse = DateTime.UtcNow;
            }
            if (releaseAfter <= DateTime.UtcNow && settings.Resident) await ReleaseViewAsync();
        }
        catch (Exception ex) { System.Diagnostics.Trace.TraceWarning("Idle: {0}", ex.GetType().Name); }
        finally { checkingIdle = false; }
    }

    async Task<bool> ReleaseViewAsync()
    {
        if (!CanDiscard() || view.CoreWebView2?.Source != Origin) return false;
        var web = view.CoreWebView2;
        if (await web.ExecuteScriptAsync("window.orderlyCanRelease?.()===true") != "true" || !CanDiscard()) return false;
        released = true;
        releaseAfter = null;
        web.WebMessageReceived -= OnMessage;
        Content = null;
        view.Dispose();
        await Task.Run(hub.Workspace!.TrimBackends);
        return true;
    }

    async void ResumeView()
    {
        released = false;
        view = new WebView2();
        Content = view;
        try { await OpenWebAsync(); }
        catch (Exception e) { Fail(e); }
    }

    // Off-screen diagnostic uses the real renderer, host and release path with an isolated profile.
    async Task TestReleaseAsync()
    {
        async Task WaitUntil(Func<bool> ready)
        {
            for (var i=0; i<200; i++) { if (ready()) return; await Task.Delay(100); }
            throw new TimeoutException("界面恢复超时。");
        }
        var original = view;
        await Task.Delay(2500);
        Hide();
        if (!await ReleaseViewAsync()) throw new IOException("空闲首页未能释放。");
        File.WriteAllText(Path.Combine(output,"released"), Environment.ProcessId.ToString());
        await Task.Delay(TimeSpan.FromSeconds(Environment.GetEnvironmentVariable("ORDERLY_TRAY_LONG")=="1" ? 72 : 15));
        wakePage = "assistant";
        Show();
        ResumeView();
        await WaitUntil(() => wakePage == null);
        await Task.Delay(900);
        if (view == original || await view.CoreWebView2.ExecuteScriptAsync(
            "(()=>{const e=document.querySelector('#prompt');if(!e)return false;e.value='test draft';e.dispatchEvent(new Event('input',{bubbles:true}));return true})()")!="true")
            throw new IOException("未恢复到助手。");
        Send(new { navigate="home" });
        await Task.Delay(500);
        Hide();
        if (await ReleaseViewAsync()) throw new IOException("有草稿时错误释放。");
        Show();
        Send(new { navigate="assistant" });
        await Task.Delay(500);
        if (await view.CoreWebView2.ExecuteScriptAsync("document.querySelector('#prompt')?.value==='test draft'")!="true")
            throw new IOException("助手草稿丢失。");
        File.WriteAllText(Path.Combine(output,"restored"), "PASS release, wake, draft retained");
        Close();
    }
}
