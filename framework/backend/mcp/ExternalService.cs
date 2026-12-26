using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.RegularExpressions;
using ModelContextProtocol.Client;

namespace Orderly.Runtime;

public sealed record ServiceConfig(string Id, string Kind, string Target, string[] Arguments)
{
    public void Check()
    {
        if (!Regex.IsMatch(Id, @"\A[a-z][a-z0-9-]{0,30}\z") || Target.Length is 0 or > 2048 ||
            Target.Any(char.IsControl) || Arguments.Length > 32 ||
            Arguments.Any(x => x is null || x.Length > 2048 || x.Any(char.IsControl)))
            throw new InvalidDataException("请检查服务名称、地址与参数。");
        if (Kind == "stdio")
        {
            if (!Regex.IsMatch(Target, @"\A[A-Za-z]:[\\/]") || !Target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
                !File.Exists(Target)) throw new InvalidDataException("请选择本机可信的 .exe 绝对路径。");
            return;
        }
        if (Kind != "http" || Arguments.Length != 0 || !Uri.TryCreate(Target, UriKind.Absolute, out var uri) ||
            uri.UserInfo != "" || uri.Fragment != "" || uri.Query != "" ||
            (uri.Scheme != "https" && !(uri.Scheme == "http" && IsLocal(uri))))
            throw new InvalidDataException("只接受 HTTPS 或本机回环 HTTP 地址，禁止内嵌凭据、查询串和片段。");
    }

    internal static bool IsLocal(Uri uri) => uri.Host is "localhost" or "127.0.0.1" or "[::1]";
}

internal sealed class ExternalService(McpClient client, ToolContract[] tools) : IAsyncDisposable
{
    public ToolContract[] Tools => tools;
    public string Version { get; } = Guid.NewGuid().ToString("N");
    public volatile bool Changed;
    public readonly System.Collections.Concurrent.ConcurrentDictionary<string, CancellationTokenSource> Grants = new();

    public static async Task<ExternalService> ConnectAsync(ServiceConfig config, string? bearer, CancellationToken ct)
    {
        config.Check();
        using var timer = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timer.CancelAfter(TimeSpan.FromSeconds(15));
        IClientTransport transport;
        HttpClient? http = null;
        if (config.Kind == "stdio")
        {
            if (bearer != null) throw new InvalidOperationException("凭据仅用于 HTTPS。");
            var env = new Dictionary<string,string?>();
            foreach (var key in new[] { "SystemRoot", "TEMP", "TMP", "DOTNET_ROOT" })
                if (Environment.GetEnvironmentVariable(key) is string value) env[key] = value;
            var bundled = Path.Combine(AppContext.BaseDirectory, "runtime");
            if (Directory.Exists(bundled)) env["DOTNET_ROOT"] = bundled;
            transport = new StdioClientTransport(new() {
                Command = config.Target, Arguments = config.Arguments,
                WorkingDirectory = Path.GetDirectoryName(config.Target), InheritEnvironmentVariables = false,
                EnvironmentVariables = env, ShutdownTimeout = TimeSpan.FromSeconds(2)
            });
        }
        else
        {
            var endpoint = new Uri(config.Target);
            if (bearer != null && endpoint.Scheme != "https") throw new InvalidDataException("令牌仅允许 HTTPS。");
            http = new HttpClient(Handler(endpoint)) { Timeout = TimeSpan.FromSeconds(15) };
            if (bearer != null) http.DefaultRequestHeaders.Authorization = new("Bearer", bearer);
            transport = new HttpClientTransport(new() {
                Endpoint = endpoint, TransportMode = HttpTransportMode.StreamableHttp,
                EnableStandaloneGetStream = false, MaxReconnectionAttempts = 0
            }, http, ownsHttpClient: true);
        }
        McpClient? peer = null;
        try
        {
            peer = await McpClient.CreateAsync(transport, cancellationToken: timer.Token);
            return new(peer, await Catalog.DiscoverAsync(peer, timer.Token));
        }
        catch
        {
            if (peer != null) await peer.DisposeAsync();
            http?.Dispose();
            throw;
        }
    }

    // Resolve and connect to exactly the checked address. Never follow redirects or inherit proxy credentials.
    static SocketsHttpHandler Handler(Uri endpoint) => new()
    {
        AllowAutoRedirect = false, UseProxy = false, UseCookies = false,
        ConnectCallback = async (context, ct) =>
        {
            var target = context.DnsEndPoint;
            if (!target.Host.Equals(endpoint.IdnHost, StringComparison.OrdinalIgnoreCase) || target.Port != endpoint.Port)
                throw new IOException("目标不匹配。");
            var ips = await Dns.GetHostAddressesAsync(target.Host, ct);
            if (ips.Length == 0 || ips.Any(ip => ServiceConfig.IsLocal(endpoint) ? !IPAddress.IsLoopback(ip) : !Public(ip)))
                throw new IOException("仅支持公网站点或明确的本机回环地址。");
            var socket = new Socket(SocketType.Stream, ProtocolType.Tcp);
            try
            {
                await socket.ConnectAsync(ips, target.Port, ct);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch { socket.Dispose(); throw; }
        }
    };

    static bool Public(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        var b = ip.GetAddressBytes();
        if (b.Length == 16) return b[0] is >= 0x20 and <= 0x3f && !(b[0] == 0x20 && b[1] is 1 or 2);
        return b[0] is not (0 or 10 or 127 or >= 224)
            && !(b[0] == 169 && b[1] == 254 || b[0] == 172 && b[1] is >= 16 and <= 31 ||
                 b[0] == 192 && b[1] is 0 or 168 || b[0] == 100 && b[1] is >= 64 and <= 127 ||
                 b[0] == 198 && b[1] is 18 or 19);
    }

    public async Task<JsonElement> InvokeAsync(ToolContract tool, JsonElement args, CancellationToken ct)
    {
        ToolContract[] fresh;
        try { fresh = await Catalog.DiscoverAsync(client, ct); }
        catch (OperationCanceledException) { throw; }
        catch { Changed = true; throw; }
        if (!JsonElement.DeepEquals(JsonSerializer.SerializeToElement(tools), JsonSerializer.SerializeToElement(fresh)))
            Changed = true;
        if (Changed) throw new InvalidDataException("服务声明已变化，请重新连接并审核。");
        ct.ThrowIfCancellationRequested();
        return await Catalog.InvokeAsync(client, tool, args, ct);
    }

    public ValueTask DisposeAsync() => client.DisposeAsync();
}
