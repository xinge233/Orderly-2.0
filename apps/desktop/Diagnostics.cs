using System.Diagnostics;
using System.IO;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;

namespace Orderly.Desktop;

sealed partial class Workbench
{
    async Task DiagnosticsAsync()
    {
        var elapsed = (DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds;
        Directory.CreateDirectory(output);
        var web = view.CoreWebView2;
        var info = new { startupMs = Math.Round(elapsed), pid = Environment.ProcessId,
            runtime.Current, webview = web.Environment.BrowserVersionString, browser = web.BrowserProcessId };
        File.AppendAllText(Path.Combine(output, "startup.jsonl"), JsonSerializer.Serialize(info) + Environment.NewLine);
        if (idle)
        {
            await Task.Delay(TimeSpan.FromMinutes(7));
            if (!closing) Close();
            return;
        }
        if (measure && !smoke) { Close(); return; }
        await Task.Delay(400);
        using (var file = File.Create(Path.Combine(output, "workbench.png")))
            await web.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, file);

        async Task CheckAsync(string selector, string condition)
        {
            if (await web.ExecuteScriptAsync($"!!document.querySelector('{selector}')") != "true")
                throw new InvalidOperationException("缺少控件 " + selector);
            await web.ExecuteScriptAsync($"document.querySelector('{selector}').click()");
            for (int i = 0; i < 160; i++)
            {
                await Task.Delay(80);
                if (await web.ExecuteScriptAsync(condition) == "true") return;
            }
            throw new TimeoutException(condition);
        }
        const string four = "document.querySelectorAll('.entry').length === 4";
        const string five = "document.querySelectorAll('.entry').length === 5";
        await CheckAsync("#next-day", four + " && !document.querySelector('#today').disabled && !document.querySelector('[aria-busy=true]')");
        await CheckAsync("#modules", "!!document.querySelector('#switch')");
        await CheckAsync("#switch", "!!document.querySelector('[data-edition=\"2.0\"]') && !document.querySelector('[aria-busy=true]')");
        await CheckAsync("#fault", "!!document.querySelector('[role=alert]') && !!document.querySelector('[data-edition=\"2.0\"]')");
        await CheckAsync("#agenda", five);
        await CheckAsync("#modules", "!!document.querySelector('#unload')");
        await CheckAsync("#unload", "!!document.querySelector('#load') && !document.querySelector('[aria-busy=true]')");
        await CheckAsync("#load", "!!document.querySelector('[data-edition=\"1.0\"]') && !document.querySelector('[aria-busy=true]')");
        await CheckAsync("#agenda", four);
        File.WriteAllText(Path.Combine(output, "smoke.txt"), "PASS date navigation, swap, fault, unload, reload, agenda");
        Close();
    }
}
