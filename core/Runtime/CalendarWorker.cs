using System.Diagnostics;
using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Orderly.Calendar;

namespace Orderly.Runtime;

public enum Package { One, Two, Incompatible, SlowOne }
public record ActiveModule(long Generation, string Edition, int Pid);
public record Response(ActiveModule Module, Agenda Agenda);

// Only locally built, fixed calendar packages are eligible in the prototype.
sealed class CalendarWorker(Process process, McpClient client, string edition) : IAsyncDisposable
{
    public ActiveModule Info { get; set; } = new(0, edition, process.Id);

    public static async Task<CalendarWorker> StartAsync(string root, Package package, CancellationToken ct)
    {
        var version = package == Package.Two ? "2.0" : "1.0";
        var directory = Path.Combine(root, "modules", "calendar", version);
        var settings = new ProcessStartInfo(Path.Combine(directory, "Calendar.exe"))
        {
            WorkingDirectory = directory,
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        settings.Environment.Clear();
        foreach (var key in new[] { "SystemRoot", "TEMP", "TMP", "DOTNET_ROOT" })
            if (Environment.GetEnvironmentVariable(key) is string value)
                settings.Environment[key] = value;
        if (Directory.Exists(Path.Combine(root, "runtime")))
            settings.Environment["DOTNET_ROOT"] = Path.Combine(root, "runtime");
        if (package == Package.Incompatible) settings.ArgumentList.Add("--incompatible");
        if (package == Package.SlowOne) settings.ArgumentList.Add("--slow");
        var proc = Process.Start(settings) ?? throw new IOException("无法启动日程模块。");
        McpClient? candidate = null;
        try
        {
            proc.ErrorDataReceived += (_, e) => { if (e.Data is not null) Trace.WriteLine(e.Data); };
            proc.BeginErrorReadLine();
            var transport = new StreamClientTransport(proc.StandardInput.BaseStream, proc.StandardOutput.BaseStream);
            candidate = await McpClient.CreateAsync(transport, cancellationToken: ct);
            var tools = await candidate.ListToolsAsync(cancellationToken: ct);
            if (candidate.ServerInfo?.Name != "orderly-calendar" || candidate.ServerInfo.Version != version ||
                tools.Count != 1 || tools[0].Name != Agenda.Tool ||
                tools[0].ProtocolTool.Annotations?.ReadOnlyHint != true ||
                !tools[0].JsonSchema.GetProperty("properties").TryGetProperty("date", out var date) ||
                date.GetProperty("type").GetString() != "string" || tools[0].ProtocolTool.OutputSchema is null)
                throw new InvalidDataException("候选模块的 calendar_agenda 契约不匹配。");
            var worker = new CalendarWorker(proc, candidate, version);
            await worker.ReadAsync("2026-01-01", ct);
            return worker;
        }
        catch
        {
            await StopAsync(proc, candidate);
            throw;
        }
    }

    public async Task<Agenda> ReadAsync(string date, CancellationToken ct)
    {
        var result = await client.CallToolAsync(Agenda.Tool,
            new Dictionary<string, object?> { ["date"] = date }, cancellationToken: ct);
        if (result.IsError == true || result.StructuredContent is not JsonElement content)
            throw new InvalidDataException("日程服务未返回有效结果。");
        var data = content.Deserialize<Agenda>(JsonSerializerOptions.Web);
        if (data?.Date != date || data.Edition != Info.Edition || data.Items is not { Length: <= 200 } ||
            data.Items.Any(e => e is null || string.IsNullOrEmpty(e.Title) || string.IsNullOrEmpty(e.Id)
                || !TimeOnly.TryParseExact(e.Start, "HH:mm", out _) || !TimeOnly.TryParseExact(e.End, "HH:mm", out _)))
            throw new InvalidDataException("日程结果不符合契约。");
        return data;
    }

    static async Task StopAsync(Process proc, McpClient? connection)
    {
        try
        {
            if (connection != null) await connection.DisposeAsync();
        }
        finally
        {
            using (proc)
            {
                proc.StandardInput.Close();
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                try { await proc.WaitForExitAsync(timeout.Token); }
                catch (OperationCanceledException)
                {
                    proc.Kill(entireProcessTree: true);
                    await proc.WaitForExitAsync();
                }
            }
        }
    }

    public async ValueTask DisposeAsync() => await StopAsync(process, client);
}
