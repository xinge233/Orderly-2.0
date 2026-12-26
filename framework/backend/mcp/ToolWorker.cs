using System.Diagnostics;
using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Orderly.Runtime;

public enum DiagnosticMode { Normal, Incompatible, Slow }
public record Package(string Version, DiagnosticMode Diagnostic = DiagnosticMode.Normal);
public record ActiveModule(long Generation, string Edition, int Pid);
public record Response(ActiveModule Module, JsonElement Result);

sealed class ToolWorker(Process process, McpClient client, ModuleDefinition definition, string edition, ToolContract[] tools) : IAsyncDisposable
{
    public ToolContract[] Tools => tools;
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
        else if (Directory.Exists(Path.Combine(AppContext.BaseDirectory, "runtime")))
            settings.Environment["DOTNET_ROOT"] = Path.Combine(AppContext.BaseDirectory, "runtime");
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
            var discovered = await Catalog.DiscoverAsync(candidate, ct);
            var allowed = new[] { definition.Tool }.Concat(definition.AdditionalTools ?? []).ToArray();
            if (candidate.ServerInfo?.Name != definition.ServerName || candidate.ServerInfo.Version != version ||
                !allowed.Order().SequenceEqual(discovered.Select(t => t.Name).Order()) ||
                discovered.Any(t => !t.ReadOnly || t.Output == null))
                throw new InvalidDataException($"候选模块的 {definition.Tool} 契约不匹配。");
            var worker = new ToolWorker(proc, candidate, definition, version, discovered);
            await worker.ReadAsync(definition.Tool, definition.Probe, ct);
            return worker;
        }
        catch
        {
            await StopAsync(proc, candidate);
            throw;
        }
    }

    public async Task<JsonElement> ReadAsync(string name, JsonElement args, CancellationToken ct)
    {
        var tool = tools.Single(t => t.Name == name);
        if (name == definition.Tool) definition.CheckArguments(args);
        var data = await Catalog.InvokeAsync(client, tool, args, ct);
        if (name == definition.Tool) definition.CheckResult(data, args, Info.Edition);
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
