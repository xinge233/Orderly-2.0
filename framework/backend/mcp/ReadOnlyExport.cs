using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Orderly.Runtime;

// One user-issued invitation, one local client, one built-in tool and one activation.
public sealed class ReadOnlyExport : IAsyncDisposable
{
    readonly ToolHub hub;
    readonly Route route;
    readonly NamedPipeServerStream pipe;
    readonly CancellationTokenSource lifetime = new();
    readonly Task session;
    readonly Guid secret = Guid.NewGuid();
    public string Pairing { get; }
    public string Source => route.Source;
    public string Name => route.Tool.Name;
    public string Version => route.Version;
    public volatile string State = "等待连接";

    public ReadOnlyExport(ToolHub hub, Route selected, string root, Func<int, Task<bool>> confirm)
    {
        this.hub = hub;
        route = hub.Resolve(selected.Source, selected.Tool.Name, selected.Version);
        if (!route.Builtin || !route.Allowed || !route.Tool.ReadOnly) throw new UnauthorizedAccessException("仅能导出内置只读工具。");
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
            var options = new McpServerOptions { ServerInfo = new() { Name = "orderly", Version = "2.0" } };
            options.Handlers.ListToolsHandler = (_, _) => ValueTask.FromResult(new ListToolsResult {
                Tools = Available() ? [new Tool {
                    Name = Name, Description = route.Tool.Description, InputSchema = route.Tool.Input,
                    OutputSchema = route.Tool.Output, Annotations = new() { ReadOnlyHint = true }
                }] : []
            });
            options.Handlers.CallToolHandler = async (request, ct) =>
            {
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
            State = "已断开";
        }
        catch (OperationCanceledException) { State = lifetime.IsCancellationRequested ? "已撤销" : "配对过期"; }
        catch (Exception) { State = "连接关闭或被拒绝"; }
        finally { pipe.Dispose(); }
    }

    bool Available() => !lifetime.IsCancellationRequested &&
        hub.Routes().Any(t => t.Source == Source && t.Version == Version && t.Tool.Name == Name && t.Builtin && t.Allowed);

    public async ValueTask DisposeAsync()
    {
        await lifetime.CancelAsync();
        pipe.Dispose();
        await session;
        lifetime.Dispose();
    }
}
