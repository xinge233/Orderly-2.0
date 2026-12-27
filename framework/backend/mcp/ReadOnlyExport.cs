using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Orderly.Runtime;

// One user-issued invitation, one local client, one tool and one activation.
// The original constructor stays read-only and exports a single built-in read tool.
// The write-pilot constructor only exports the trusted create role and requires approveWrite
// for every actual write.
public sealed class ReadOnlyExport : IAsyncDisposable
{
    readonly ToolHub hub;
    readonly Route route;
    readonly NamedPipeServerStream pipe;
    readonly CancellationTokenSource lifetime = new();
    readonly CancellationTokenSource sessionEnd = new();
    readonly Task session;
    readonly Guid secret = Guid.NewGuid();
    readonly PairedWrite? writer;
    long writeTimeoutTicks = TimeSpan.FromSeconds(60).Ticks;
    volatile bool disconnected;
    volatile bool revoked;
    public bool IsWrite => writer != null;
    public string Pairing { get; }
    public string Source => route.Source;
    public string Name => route.Tool.Name;
    public string Version => route.Version;
    public volatile string State = "等待连接";
    public event Action? WriteCommitted;
    public bool WriteEnabled => writer != null;

    public TimeSpan WriteApprovalTimeout
    {
        get => TimeSpan.FromTicks(Interlocked.Read(ref writeTimeoutTicks));
        set
        {
            if (value < TimeSpan.FromMilliseconds(20) || value > TimeSpan.FromMinutes(10))
                throw new ArgumentOutOfRangeException(nameof(value), "写入确认超时应为 20 毫秒至 10 分钟。");
            Interlocked.Exchange(ref writeTimeoutTicks, value.Ticks);
        }
    }

    static Route ReadOnlyRoute(ToolHub hub, Route selected)
    {
        var route = hub.Resolve(selected.Source, selected.Tool.Name, selected.Version);
        if (!route.Builtin || !route.Allowed || !route.Tool.ReadOnly) throw new UnauthorizedAccessException("仅能导出内置只读工具。");
        return route;
    }

    static Route PairedCreateRoute(ToolHub hub)
    {
        if (hub.Workspace is not { } workspace) throw new UnauthorizedAccessException("仅能导出已启用的新建工具。");
        var capability = workspace.Tools.SingleOrDefault(c => c.Tool.Name == workspace.PairedCreate && c.Op == "create" && c.Risk == 1);
        var route = hub.Routes().SingleOrDefault(r => r.Source == capability?.Source && r.Tool.Name == workspace.PairedCreate);
        if (route == null || capability == null || route.Builtin || !route.Allowed || route.Tool.ReadOnly ||
            capability.Version != route.Version || !capability.Access.Enabled || !workspace.Owns(capability.Source))
            throw new UnauthorizedAccessException("仅能导出已启用的新建工具。");
        return route;
    }

    public ReadOnlyExport(ToolHub hub, Route selected, string root, Func<int, Task<bool>> confirm)
        : this(hub, ReadOnlyRoute(hub, selected), root, confirm, null, false) { }

    // Explicit write-pilot session. approveWrite receives a Chinese confirmation
    // detail and a token that is cancelled on timeout, disconnect, revocation,
    // client cancellation or disposal. Returning true after cancellation cannot
    // write; every actual write asks approveWrite again.
    public ReadOnlyExport(ToolHub hub, string root, Func<int, Task<bool>> confirm, Func<string, CancellationToken, Task<bool>> approveWrite)
        : this(hub, PairedCreateRoute(hub), root, confirm, approveWrite ?? throw new ArgumentNullException(nameof(approveWrite)), true) { }

    ReadOnlyExport(ToolHub hub, Route route, string root, Func<int, Task<bool>> confirm,
        Func<string, CancellationToken, Task<bool>>? approveWrite, bool write)
    {
        this.hub = hub;
        this.route = route;
        if (write)
            writer = new PairedWrite(hub, hub.Workspace!, route, approveWrite!, () => WriteApprovalTimeout, WriteAvailable);
        var id = Guid.NewGuid();
        Pairing = $"{Environment.ProcessId}.{id:N}.{secret:N}";
        pipe = new($"Orderly-{id:N}", PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly | PipeOptions.FirstPipeInstance);
        session = ServeAsync(Path.GetFullPath(Path.Combine(root, "Orderly.McpBridge.exe")), confirm);
    }

    [DllImport("kernel32.dll")]
    static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out int pid);

    async Task ServeAsync(string expected, Func<int, Task<bool>> confirm)
    {
        Task? watch = null;
        try
        {
            using var pair = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            pair.CancelAfter(TimeSpan.FromMinutes(2));
            await pipe.WaitForConnectionAsync(pair.Token);
            if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle, out var pid)) throw new UnauthorizedAccessException();
            using var client = Process.GetProcessById(pid);
            using var host = Process.GetCurrentProcess();
            if (client.SessionId != host.SessionId ||
                !expected.Equals(client.MainModule?.FileName, StringComparison.OrdinalIgnoreCase))
                throw new UnauthorizedAccessException();
            var key = new byte[16];
            await pipe.ReadExactlyAsync(key, pair.Token);
            if (!CryptographicOperations.FixedTimeEquals(key, secret.ToByteArray()) ||
                !await confirm(pid).WaitAsync(pair.Token)) throw new UnauthorizedAccessException();
            pair.Token.ThrowIfCancellationRequested();
            State = "已连接";
            using var live = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, sessionEnd.Token);
            watch = writer == null ? null : WatchAsync(client, live.Token);
            var options = new McpServerOptions { ServerInfo = new() { Name = "orderly", Version = "2.0" } };
            options.Handlers.ListToolsHandler = (_, _) => ValueTask.FromResult(new ListToolsResult {
                Tools = writer != null
                    ? (WriteAvailable() ? [writer.Tool] : [])
                    : (Available() ? [new Tool {
                        Name = Name, Description = route.Tool.Description, InputSchema = route.Tool.Input,
                        OutputSchema = route.Tool.Output, Annotations = new() { ReadOnlyHint = true }
                    }] : [])
            });
            options.Handlers.CallToolHandler = async (request, ct) =>
            {
                if (writer != null)
                {
                    try
                    {
                        if (!WriteAvailable() || request.Params?.Name != Name)
                            return PairedWrite.Error("未获授权或工具不可用，未写入。");
                        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(live.Token, ct);
                        using var window = CancellationTokenSource.CreateLinkedTokenSource(cancel.Token);
                        window.CancelAfter(WriteApprovalTimeout);
                        var args = JsonSerializer.SerializeToElement(request.Params.Arguments ?? new Dictionary<string, JsonElement>());
                        var result = await writer.ExecuteAsync(args, window.Token, cancel.Token);
                        if (result.StructuredContent is { } body && body.TryGetProperty("replayed",out var replayed) && replayed.ValueKind == JsonValueKind.False)
                        {
                            try { WriteCommitted?.Invoke(); }
                            catch (Exception ex) { Trace.WriteLine(ex.GetType().Name); }
                        }
                        return result;
                    }
                    catch
                    {
                        return PairedWrite.Error("操作未完成，未写入。");
                    }
                }
                try
                {
                    if (!Available() || request.Params?.Name != Name) throw new UnauthorizedAccessException();
                    using var cancel = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, ct);
                    var args = JsonSerializer.SerializeToElement(request.Params.Arguments ?? new Dictionary<string, JsonElement>());
                    var answer = await hub.ExportAsync(route, args, cancel.Token);
                    if (!Available()) throw new UnauthorizedAccessException();
                    return new CallToolResult { StructuredContent = answer.Result,
                        Content = [new TextContentBlock { Text = answer.Result.GetRawText() }] };
                }
                catch
                {
                    return new CallToolResult { IsError = true, Content = [new TextContentBlock { Text = "未获授权或查询失败。" }] };
                }
            };
            await using var server = McpServer.Create(new StreamServerTransport(pipe, pipe), options);
            await server.RunAsync(lifetime.Token);
            State = writer != null && revoked ? "已撤销" : "已断开";
        }
        catch (OperationCanceledException)
        {
            State = writer != null
                ? (revoked || lifetime.IsCancellationRequested ? "已撤销" : disconnected ? "已断开" : "配对过期")
                : (lifetime.IsCancellationRequested ? "已撤销" : "配对过期");
        }
        catch (Exception)
        {
            State = writer != null ? (revoked ? "已撤销" : State == "已连接" ? "已断开" : "连接关闭或被拒绝") : "连接关闭或被拒绝";
        }
        finally
        {
            if (writer != null) await sessionEnd.CancelAsync();
            pipe.Dispose();
            if (watch != null) { try { await watch; } catch { } }
        }
    }

    bool Available() => !lifetime.IsCancellationRequested &&
        hub.Routes().Any(t => t.Source == Source && t.Version == Version && t.Tool.Name == Name && t.Builtin && t.Allowed);

    // Rechecked before asking the user and again after approval, right before the
    // workspace transaction. It never consults the UI's automatic-approval flag.
    bool WriteAvailable()
    {
        if (lifetime.IsCancellationRequested || sessionEnd.IsCancellationRequested) return false;
        var current = hub.Routes().FirstOrDefault(t => t.Source == route.Source && t.Tool.Name == route.Tool.Name);
        if (current == null || current.Builtin || !current.Allowed || current.Version != route.Version || current.Tool.ReadOnly)
            return false;
        var capability = hub.Workspace?.Tools.FirstOrDefault(c =>
            c.Source == route.Source && c.Tool.Name == route.Tool.Name && c.Op == "create");
        return capability != null && capability.Access.Enabled && capability.Version == route.Version;
    }

    async Task WatchAsync(Process client, CancellationToken stop)
    {
        try
        {
            while (!stop.IsCancellationRequested)
            {
                if (revoked || stop.IsCancellationRequested) return;
                if (client.HasExited || !pipe.IsConnected)
                {
                    disconnected = true;
                    await sessionEnd.CancelAsync();
                    await lifetime.CancelAsync();
                    return;
                }
                await Task.Delay(40, stop);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception) { /* pipe disposed during revocation */ }
    }

    public async ValueTask DisposeAsync()
    {
        if (writer != null)
        {
            revoked = true;
            await sessionEnd.CancelAsync();
            await lifetime.CancelAsync();
            pipe.Dispose();
            await session;
            sessionEnd.Dispose();
            lifetime.Dispose();
            return;
        }
        await lifetime.CancelAsync();
        pipe.Dispose();
        await session;
        sessionEnd.Dispose();
        lifetime.Dispose();
    }
}
