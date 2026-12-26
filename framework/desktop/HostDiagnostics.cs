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
            Current = runtime?.Current, webview = web.Environment.BrowserVersionString, browser = web.BrowserProcessId };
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

        var scenario = Environment.GetEnvironmentVariable("ORDERLY_SCENARIO") ??
            throw new InvalidOperationException("缺少冒烟测试场景。");
        var steps = JsonSerializer.Deserialize<Step[]>(File.ReadAllText(scenario), JsonSerializerOptions.Web)!;
        if (steps.Length == 0) throw new InvalidDataException("测试场景为空。");
        foreach (var step in steps)
        {
            if (step.Click != null)
            {
                var target = JsonSerializer.Serialize(step.Click);
                if (await web.ExecuteScriptAsync($"!!document.querySelector({target})?.matches(':enabled')") != "true")
                    throw new InvalidOperationException("控件不可用 " + step.Click);
                await web.ExecuteScriptAsync($"document.querySelector({target}).click()");
            }
            var expected = JsonSerializer.Serialize(step.Expect);
            var condition = $"!document.querySelector('[aria-busy=true]') && Object.entries({expected}).every(([s,n]) => document.querySelectorAll(s).length === n)";
            for (int i = 0; ; i++)
            {
                await Task.Delay(80);
                if (await web.ExecuteScriptAsync(condition) == "true") break;
                if (i >= 160) throw new TimeoutException(condition);
            }
            if (step.Capture is { } name && name.All(char.IsAsciiLetter))
            {
                using var shot = File.Create(Path.Combine(output, name + ".png"));
                await web.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, shot);
            }
        }
        File.WriteAllText(Path.Combine(output, "smoke.txt"), $"PASS {Path.GetFileName(scenario)} ({steps.Length} steps)");
        Close();
    }

    sealed record Step(string? Click, Dictionary<string, int> Expect, string? Capture);
}
