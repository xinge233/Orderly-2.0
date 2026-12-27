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
        if (idle && Environment.GetEnvironmentVariable("ORDERLY_TRAY_TEST") == "1") { await TestReleaseAsync(); return; }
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
            if (step.Zoom is >= 1 and <= 2) view.ZoomFactor = step.Zoom;
            if (step.Input != null)
            {
                var selector = JsonSerializer.Serialize(step.Input);
                var value = JsonSerializer.Serialize(step.Value);
                await web.ExecuteScriptAsync($"{{const el=document.querySelector({selector});el.focus();el.value={value};el.dispatchEvent(new Event('input',{{bubbles:true}}));el.dispatchEvent(new Event('change',{{bubbles:true}}))}}");
            }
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
            if (step.Contains != null)
                foreach(var entry in step.Contains)
                {
                    string selector = JsonSerializer.Serialize(entry.Key);
                    var text = await web.ExecuteScriptAsync($"document.querySelector({selector})?.textContent");
                    if (JsonSerializer.Deserialize<string>(text)?.Contains(entry.Value)!=true)
                        throw new InvalidOperationException("内容检查失败 " + entry.Key);
                }
            if (step.Focus != null)
            {
                // --smoke is non-activating. Check document focus independently of Windows activation.
                var focused = await web.ExecuteScriptAsync("document.activeElement?.id");
                if (JsonSerializer.Deserialize<string>(focused) != step.Focus)
                    throw new InvalidOperationException("焦点未保留，当前元素 " + focused);
            }
            if (step.CheckValue != null)
            {
                var selector = JsonSerializer.Serialize(step.CheckValue);
                var actual = await web.ExecuteScriptAsync($"document.querySelector({selector})?.value");
                if (JsonSerializer.Deserialize<string>(actual) != step.Value) throw new InvalidOperationException("草稿或选择未保留。");
            }
            if (step.Metrics)
            {
                using var proc = Process.GetCurrentProcess();
                var ui = await web.ExecuteScriptAsync("({nodes:document.querySelectorAll('*').length, styles:document.querySelectorAll('link[data-view]').length,heap:performance.memory?.usedJSHeapSize,overflow:document.querySelector('.scroll').scrollWidth-document.querySelector('.scroll').clientWidth})");
                File.AppendAllText(Path.Join(output,"appearance.jsonl"), JsonSerializer.Serialize(new { handles=proc.HandleCount, privateBytes=proc.PrivateMemorySize64, ui=JsonSerializer.Deserialize<JsonElement>(ui) })+Environment.NewLine);
            }
            if (step.Capture is { } name && name.All(char.IsAsciiLetter))
            {
                await Task.Delay(400);
                using var shot = File.Create(Path.Combine(output, name + ".png"));
                await web.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, shot);
            }
        }
        File.WriteAllText(Path.Combine(output, "smoke.txt"), $"PASS {Path.GetFileName(scenario)} ({steps.Length} steps)");
        Close();
    }

    sealed record Step(string? Click, Dictionary<string, int> Expect, string? Capture, string? Input, string? Value,
        string? CheckValue, string? Focus, double Zoom, bool Metrics, Dictionary<string,string>? Contains);
}
