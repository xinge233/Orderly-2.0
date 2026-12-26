using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Orderly.Runtime;

public sealed record Route(string Source, string Version, string Alias, ToolContract Tool, bool Allowed, bool Builtin);
public sealed record ServiceState(string Id, string Kind, string Target, string Version, bool Connected, bool Changed);
public sealed record AuditEntry(DateTimeOffset Time, string Caller, string Source, string Tool, string Version,
    string Status, long Duration, string[] Fields);
public sealed record Invocation(JsonElement Result, ActiveModule? Module);

public sealed class ToolHub : IAsyncDisposable
{
    sealed class Connection(ServiceConfig config, ExternalService peer)
    {
        public ServiceConfig Config => config;
        public volatile ExternalService? Peer = peer;
        public readonly SemaphoreSlim Gate = new(1, 1);
    }

    readonly ConcurrentDictionary<string, ModuleRuntime> modules = new();
    readonly ConcurrentDictionary<string, Connection> services = new();
    readonly ConcurrentQueue<AuditEntry> log = new();
    readonly SemaphoreSlim limits = new(8, 8);
    readonly CancellationTokenSource stop = new();

    public Workspace? Workspace { get; init; }
    public AuditEntry[] History => log.Reverse().Take(100).ToArray();
    public ServiceState[] Services => services.Values.Select(s => new ServiceState(s.Config.Id, s.Config.Kind,
        s.Config.Target, s.Peer?.Version ?? "", s.Peer != null, s.Peer?.Changed == true)).OrderBy(s => s.Id).ToArray();

    public void Register(string id, ModuleRuntime runtime)
    {
        if (!modules.TryAdd(id, runtime)) throw new InvalidOperationException("模块标识重复。");
    }

    public ModuleRuntime Module(string source) => modules.TryGetValue(source, out var value)
        ? value : throw new InvalidOperationException("找不到内置模块。");

    public Route[] Routes()
    {
        List<Route> routes = [];
        foreach (var (source, module) in modules)
        {
            var (info, tools) = module.Snapshot();
            if (info == null) continue;
            foreach (var tool in tools) routes.Add(new(source, info.Generation.ToString(), Alias(source, tool.Name), tool, true, true));
        }
        foreach (var (source, service) in services)
        {
            if (service.Peer is not { } peer) continue;
            foreach (var tool in peer.Tools)
                routes.Add(new(source, peer.Version, Alias(source, tool.Name), tool,
                    !peer.Changed && tool.ReadOnly && peer.Grants.ContainsKey(tool.Name), false));
        }
        if (Workspace != null)
            foreach (var cap in Workspace.Tools)
                routes.Add(new(cap.Source, cap.Version, Alias(cap.Source, cap.Tool.Name), cap.Tool, cap.Access.Enabled, false));
        if (Workspace != null) routes.AddRange(Workspace.PackageRoutes());
        return routes.OrderBy(t => t.Source).ThenBy(t => t.Tool.Name).ToArray();
    }

    // Keep the original MCP name for dispatch. Only the model sees the short, stable alias.
    internal static string Alias(string source, string name)
    {
        var key = source + "." + name;
        var suffix = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..16];
        return new string(key.Take(46).Select(c => char.IsAsciiLetterOrDigit(c) ? c : '_').ToArray()) + "_" + suffix;
    }

    public async Task ConnectAsync(ServiceConfig config, string? bearer = null, CancellationToken ct = default)
    {
        config.Check();
        if (Workspace?.Owns(config.Id) == true || modules.ContainsKey(config.Id) || services.ContainsKey(config.Id) || services.Count >= 16)
            throw new InvalidOperationException("来源标识重复或超出服务上限。");
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(stop.Token, ct);
        var peer = await ExternalService.ConnectAsync(config, bearer, cancel.Token);
        if (!services.TryAdd(config.Id, new(config, peer)))
        {
            await peer.DisposeAsync();
            throw new InvalidOperationException("服务已存在。");
        }
        if (stop.IsCancellationRequested) await DisconnectAsync(config.Id, true);
    }

    public ServiceConfig Config(string id) => services[id].Config;

    public async Task ReconnectAsync(string id, string? bearer = null, CancellationToken ct = default)
    {
        var entry = services[id];
        await entry.Gate.WaitAsync(ct);
        try
        {
            using var cancel = CancellationTokenSource.CreateLinkedTokenSource(stop.Token, ct);
            var candidate = await ExternalService.ConnectAsync(entry.Config, bearer, cancel.Token);
            if (!services.TryGetValue(id, out var live) || live != entry || stop.IsCancellationRequested)
            {
                await candidate.DisposeAsync();
                throw new InvalidOperationException("服务已移除。");
            }
            var old = entry.Peer;
            entry.Peer = candidate;
            if (old != null) await old.DisposeAsync();
        }
        finally { entry.Gate.Release(); }
    }

    public async Task DisconnectAsync(string id, bool remove)
    {
        if (!services.TryGetValue(id, out var entry)) return;
        await entry.Gate.WaitAsync();
        try
        {
            if (remove) services.TryRemove(new KeyValuePair<string, Connection>(id, entry));
            var old = entry.Peer;
            entry.Peer = null;
            if (old != null) await old.DisposeAsync();
        }
        finally { entry.Gate.Release(); }
    }

    public void Grant(Route route, bool enable)
    {
        var entry = services[route.Source];
        if (entry.Peer is not { Changed: false } peer || peer.Version != route.Version ||
            !peer.Tools.Any(t => t.Name == route.Tool.Name && t.ReadOnly))
            throw new InvalidOperationException("仅支持审核当前只读工具。");
        if (enable) peer.Grants.TryAdd(route.Tool.Name, new());
        else if (peer.Grants.TryRemove(route.Tool.Name, out var grant)) grant.Cancel();
    }

    public Route Resolve(string source, string name, string version) =>
        Routes().SingleOrDefault(r => r.Source == source && r.Tool.Name == name && r.Version == version)
        ?? throw new InvalidOperationException("工具不可用或版本已变化。");

    public Task<Invocation> ExecuteAsync(string source, string name, string version, JsonElement args,
        CancellationToken ct = default) => Execute("界面", source, name, version, args, ct);

    public Task<Invocation> RuleAsync(string source, string name, string version, JsonElement args,
        CancellationToken ct = default) => Execute("规则", source, name, version, args, ct);

    internal Task<Invocation> ExportAsync(Route route, JsonElement args, CancellationToken ct)
    {
        if (!route.Builtin) throw new InvalidOperationException("禁止转发外部工具。");
        return Execute("本机桥接", route.Source, route.Tool.Name, route.Version, args, ct);
    }

    public ModelSession Model() => new(this, Routes().Where(r => r.Allowed && !r.Source.StartsWith("pkg.") &&
        (Workspace?.Owns(r.Source) != true || Workspace.Tools.Any(c => c.Tool.Name == r.Tool.Name && c.Access.Model))).ToArray());

    internal async Task<Invocation> Execute(string caller, string source, string name,
        string version, JsonElement args, CancellationToken ct)
    {
        var time = Stopwatch.StartNew();
        var state = "拒绝";
        string[] fields = [];
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct, stop.Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(12));
        var token = timeout.Token;
        bool acquired = false;
        try
        {
            await limits.WaitAsync(token);
            acquired = true;
            var route = Resolve(source, name, version);
            var local = Workspace?.Owns(source) == true;
            if (!route.Allowed || !local && !route.Tool.ReadOnly || caller != "界面" && source.StartsWith("pkg.")) throw new UnauthorizedAccessException("工具尚未授权。");
            Schema.Validate(route.Tool.Input, args, true);
            fields = args.EnumerateObject().Select(p => p.Name).Take(32).ToArray();
            state = "失败";
            Invocation result;
            if (local)
            {
                var request = Catalog.Request(route.Tool, args);
                var reply = await Task.Run(() => Workspace!.Invoke(route, request, caller, token), token);
                result = new(reply.StructuredContent!.Value.GetProperty("result"), null);
            }
            else if (route.Source.StartsWith("pkg."))
                result = new((await Workspace!.PackageRead(route, args, token)).Result, null);
            else if (route.Builtin)
            {
                var reply = await modules[source].InvokeAsync(name, args, token, long.Parse(version));
                result = new(reply.Result, reply.Module);
            }
            else
            {
                var entry = services[source];
                await entry.Gate.WaitAsync(token);
                try
                {
                    if (entry.Peer is not { } peer || peer.Version != version || !peer.Grants.TryGetValue(name, out var grant))
                        throw new UnauthorizedAccessException("授权已撤销。");
                    using var access = CancellationTokenSource.CreateLinkedTokenSource(token, grant.Token);
                    var data = await peer.InvokeAsync(route.Tool, args, access.Token);
                    if (grant.IsCancellationRequested) throw new UnauthorizedAccessException("授权已撤销。");
                    result = new(data, null);
                }
                finally { entry.Gate.Release(); }
            }
            token.ThrowIfCancellationRequested();
            state = "成功";
            return result;
        }
        catch (OperationCanceledException) { state = ct.IsCancellationRequested ? "取消" : token.IsCancellationRequested ? "超时" : "撤权"; throw; }
        catch (UnauthorizedAccessException) { state = "拒绝"; throw; }
        finally
        {
            if (acquired) limits.Release();
            log.Enqueue(new(DateTimeOffset.Now, caller, source, name, version, state, time.ElapsedMilliseconds, fields));
            while (log.Count > 100) log.TryDequeue(out _);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await stop.CancelAsync();
        if (Workspace != null) await Workspace.DisposeAsync();
        await Task.WhenAll(services.Keys.Select(id => DisconnectAsync(id, true))
            .Concat(modules.Values.Select(m => m.DisposeAsync().AsTask())));
    }
}

public sealed class ModelSession
{
    readonly ToolHub hub;
    readonly Route[] snapshot;
    readonly ModelTool[] tools;
    internal ModelSession(ToolHub hub, Route[] routes)
    {
        this.hub = hub;
        snapshot = routes;
        tools = routes.Select(t => new ModelTool(t.Alias, t.Tool.Description, t.Tool.Input)).ToArray();
    }
    public JsonElement Describe(string format) => ProviderAdapters.Describe(format, tools);
    public async Task<JsonElement> RespondAsync(string format, JsonElement request, CancellationToken ct = default)
    {
        if (request.GetRawText().Length > 65536) throw new InvalidDataException("模型请求过长。");
        var call = ProviderAdapters.Parse(format, request, tools);
        var route = snapshot.Single(t => t.Alias == call.Alias);
        try
        {
            var data = await hub.Execute("模型/" + format, route.Source, route.Tool.Name, route.Version, call.Arguments, ct);
            return ProviderAdapters.Reply(format, call, data.Result, false);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception) { return ProviderAdapters.Reply(format, call, JsonSerializer.SerializeToElement(new { error = "工具调用失败或授权已失效" }), true); }
    }
}
