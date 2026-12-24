using System.Diagnostics;
using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Orderly.Runtime;

public enum DiagnosticMode { Normal, Incompatible, Slow }
public record Package(string Version, DiagnosticMode Diagnostic = DiagnosticMode.Normal);
public record ActiveModule(long Generation, string Edition, int Pid);
public record Response(ActiveModule Module, JsonElement Result);

sealed class ToolWorker(Process process, McpClient client, ModuleDefinition definition, string edition) : IAsyncDisposable
{
    public ActiveModule Info { get; set; } = new(0, edition, process.Id);

    public static async Task<ToolWorker> StartAsync(string root, ModuleDefinition definition, Package package, CancellationToken ct)
    {
        var version = package.Version;
        if (!definition.Editions.Contains(version)) throw new InvalidDataException("未知的模块版本。");
        var directory = Path.Combine(root, "modules", definition.Id, version);
        var settings = new ProcessStartInfo(Path.Combine(directory, definition.Executable))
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
        if (package.Diagnostic == DiagnosticMode.Incompatible) settings.ArgumentList.Add("--incompatible");
        if (package.Diagnostic == DiagnosticMode.Slow) settings.ArgumentList.Add("--slow");
        var proc = Process.Start(settings) ?? throw new IOException("无法启动模块。");
        McpClient? candidate = null;
        try
        {
            proc.ErrorDataReceived += (_, e) => { if (e.Data is not null) Trace.WriteLine(e.Data); };
            proc.BeginErrorReadLine();
            var transport = new StreamClientTransport(proc.StandardInput.BaseStream, proc.StandardOutput.BaseStream);
            candidate = await McpClient.CreateAsync(transport, cancellationToken: ct);
            var tools = await candidate.ListToolsAsync(cancellationToken: ct);
            if (candidate.ServerInfo?.Name != definition.ServerName || candidate.ServerInfo.Version != version ||
                tools.Count != 1 || tools[0].Name != definition.Tool ||
                tools[0].ProtocolTool.Annotations?.ReadOnlyHint != true ||
                tools[0].ProtocolTool.OutputSchema is null ||
                definition.Probe.EnumerateObject().Any(p =>
                    !tools[0].JsonSchema.GetProperty("properties").TryGetProperty(p.Name, out var prop) ||
                    prop.GetProperty("type").GetString() != "string"))
                throw new InvalidDataException($"候选模块的 {definition.Tool} 契约不匹配。");
            var worker = new ToolWorker(proc, candidate, definition, version);
            await worker.ReadAsync(definition.Probe, ct);
            return worker;
        }
        catch
        {
            await StopAsync(proc, candidate);
            throw;
        }
    }

    public async Task<JsonElement> ReadAsync(JsonElement args, CancellationToken ct)
    {
        definition.CheckArguments(args);
        var result = await client.CallToolAsync(definition.Tool,
            args.EnumerateObject().ToDictionary(p => p.Name, p => (object?)p.Value.GetString()), cancellationToken: ct);
        if (result.IsError == true || result.StructuredContent is not JsonElement content)
            throw new InvalidDataException("工具未返回有效结果。");
        definition.CheckResult(content, args, Info.Edition);
        return content.Clone();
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
