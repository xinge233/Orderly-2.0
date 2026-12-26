using System.Diagnostics;
using System.Text.Json;
using ModelContextProtocol.Protocol;
using Orderly.Runtime;

static void Check(bool ok, string name)
{
    if (!ok) throw new Exception(name);
}
static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);
static async Task Reject(Func<Task> callback)
{
    try { await callback(); }
    catch (Exception ex) when (ex is UnauthorizedAccessException or InvalidDataException or InvalidOperationException or OperationCanceledException) { return; }
    throw new Exception("expected rejection");
}

ProviderCases.Run();
var root = Path.GetFullPath(args[0]);
await using var hub = new ToolHub();
foreach (var file in new[] { "builtin.json", "builtins/utility.json" })
{
    var definition = ModuleDefinition.Load(Path.Combine(root, file));
    hub.Register(definition.Id, new(root, definition));
    await hub.Module(definition.Id).SwitchAsync(new("1.0"));
}
Check(hub.Routes().Length == 3, "2 modules / 3 tools");
var date = Json(new { date = "2026-12-24" });
var sum = Json(new { left = int.MaxValue, right = 1 });
var view = await hub.ExecuteAsync("calendar", "calendar_agenda", "1", date);
var rule = await hub.RuleAsync("calendar", "calendar_agenda", "1", date);
Check(JsonElement.DeepEquals(view.Result, rule.Result), "rule mismatch");
var model = hub.Model();
var alias = hub.Routes().Single(t => t.Source == "calendar").Alias;
var textRequest = Json(new { id = "t1", name = alias, arguments = date });
var textResult = await model.RespondAsync("text", textRequest);
var functionResult = await model.RespondAsync("function",
    Json(new { id = "f1", type = "function", function = new { name = alias, arguments = date.GetRawText() } }));
Check(model.Describe("function").GetArrayLength() == 3 && functionResult.GetProperty("tool_call_id").GetString() == "f1" &&
    JsonElement.DeepEquals(JsonDocument.Parse(functionResult.GetProperty("content").GetString()!).RootElement.GetProperty("result"), view.Result) &&
    JsonElement.DeepEquals(textResult.GetProperty("result"), view.Result), "provider mismatch");
Check(hub.History.Length == 4 && hub.History.All(e => e.Status == "成功" && e.Fields.SequenceEqual(["date"])), "missing audit");
Check((await hub.ExecuteAsync("utility", "utility_sum", "1", sum)).Result.GetProperty("sum").GetInt64() == 2147483648, "sum");
await Reject(() => hub.ExecuteAsync("utility", "utility_sum", "1", Json(new { left = "1", right = 2 })));
await Reject(() => hub.ExecuteAsync("utility", "utility_sum", "1", Json(new { left = 1, right = 2, confirmed = true })));
await Reject(() => hub.ExecuteAsync("utility", "utility_sum", "1", sum, new CancellationToken(true)));
Console.WriteLine("PASS simultaneous modules, multi-tool, schema, cancellation, view / rule / model parity, audit");
var local = new ServiceConfig("extra", "stdio", Path.Combine(root, "modules/utility/1.0/Utility.exe"), []);
await hub.ConnectAsync(local);
var other = hub.Routes().Single(r => r.Source == "extra" && r.Tool.Name == "utility_sum");
Check(!other.Allowed && hub.Routes().Select(r => r.Alias).Distinct().Count() == 5, "source conflict");
await Reject(() => hub.ExecuteAsync(other.Source, other.Tool.Name, other.Version, sum));
hub.Grant(other, true);
Check((await hub.ExecuteAsync(other.Source, other.Tool.Name, other.Version, sum)).Result.GetProperty("sum").GetInt64() == 2147483648, "external stdio");
await Reject(async () => { await using var bad = new ReadOnlyExport(hub, other, root, _ => Task.FromResult(true)); });
await hub.ReconnectAsync("extra");
Check(!hub.Routes().Any(r => r.Source == "extra" && r.Allowed), "grants survived reconnect");
await Reject(() => hub.ExecuteAsync(other.Source, other.Tool.Name, other.Version, sum));
await hub.DisconnectAsync("extra", false);
Check(hub.Services.Length == 1 && !hub.Services[0].Connected && hub.Routes().Length == 3, "disable");
await hub.DisconnectAsync("extra", true);
Check(hub.Services.Length == 0, "remove");
Console.WriteLine("PASS stdio duplicate names, default deny, explicit grant, no re-export, reconnect, disable, remove");

var builder = WebApplication.CreateBuilder();
builder.Logging.ClearProviders();
builder.WebHost.UseUrls("http://127.0.0.1:0");
var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
var revision = 1;
builder.Services.AddMcpServer().WithHttpTransport()
    .WithListToolsHandler((request, _) => ValueTask.FromResult(new ListToolsResult {
        Tools = [new Tool {
            Name = "utility_echo", Description = $"Echo v{Volatile.Read(ref revision)}",
            InputSchema = Json(new { type = "object", properties = new { message = new { type = "string" } }, required = new[] { "message" } }),
            Annotations = new() { ReadOnlyHint = true }
        }]
    }))
    .WithCallToolHandler(async (request, ct) =>
    {
        var message = request.Params!.Arguments!["message"].GetString();
        if (message == "blocked")
        {
            entered.TrySetResult();
            await release.Task.WaitAsync(ct);
        }
        return new CallToolResult { Content = [new TextContentBlock { Text = "loop:" + message }] };
    });
await using (var app = builder.Build())
{
    app.MapMcp("/mcp");
    await app.StartAsync();
    var url = app.Urls.Single() + "/mcp";
    await Reject(() => hub.ConnectAsync(new("unsafe", "http", "http://example.invalid/mcp", [])));
    await Reject(() => hub.ConnectAsync(new("noauth", "http", url, []), "test"));
    await hub.ConnectAsync(new("loop", "http", url, []));
    var route = hub.Routes().Single(r => r.Source == "loop");
    hub.Grant(route, true);
    var result = await hub.ExecuteAsync("loop", route.Tool.Name, route.Version, Json(new { message = "ok" }));
    Check(result.Result.GetProperty("text").GetString() == "loop:ok", "http call");
    var blocked = hub.ExecuteAsync("loop", route.Tool.Name, route.Version, Json(new { message = "blocked" }));
    await entered.Task.WaitAsync(TimeSpan.FromSeconds(8));
    hub.Grant(route, false);
    try { await Reject(() => blocked.WaitAsync(TimeSpan.FromSeconds(5))); }
    finally { release.TrySetResult(); }
    await Reject(() => hub.ExecuteAsync("loop", route.Tool.Name, route.Version, Json(new {message = "deny"})));
    hub.Grant(route, true);
    Interlocked.Increment(ref revision);
    await Reject(() => hub.ExecuteAsync("loop", route.Tool.Name, route.Version, Json(new { message = "changed" })));
    Check(hub.Services.Single().Changed && !hub.Routes().Any(r => r.Source == "loop" && r.Allowed), "contract change did not freeze grant");
    await hub.DisconnectAsync("loop", true);
    await app.StopAsync();
}
Console.WriteLine("PASS Streamable HTTP loopback server, plaintext token refusal, in-flight revoke, contract changes, cleartext remote refusal");

Process Launch(string? pair)
{
    var info = new ProcessStartInfo(Path.Combine(root, "Orderly.McpBridge.exe")) {
        UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true,
        RedirectStandardError = true, CreateNoWindow = true
    };
    info.Environment["ORDERLY_PAIR"] = pair;
    return Process.Start(info)!;
}
using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(25));
var token = limit.Token;
using (var unauthorized = Launch(null))
{
    await unauthorized.WaitForExitAsync(token);
    Check(unauthorized.ExitCode != 0 && await unauthorized.StandardOutput.ReadToEndAsync(token) == "", "unpaired");
}
var selected = hub.Routes().Single(t => t.Source == "calendar");
await using (var refused = new ReadOnlyExport(hub, selected, root, _ => Task.FromResult(false)))
using (var unapproved = Launch(refused.Pairing))
{
    await unapproved.WaitForExitAsync(token);
    Check(await unapproved.StandardOutput.ReadToEndAsync(token) == "" && refused.State.Contains("拒绝"), "rejected client received data");
}
var export = new ReadOnlyExport(hub, selected, root, _ => Task.FromResult(true));
using (var bridge = Launch(export.Pairing))
{
    int next = 0;
    async Task<JsonElement> Send(string method, object parameters)
    {
        await bridge.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = ++next, method, @params = parameters }));
        var line = await bridge.StandardOutput.ReadLineAsync(token) ?? throw new Exception("bridge EOF: " + export.State);
        var response = JsonDocument.Parse(line).RootElement;
        if (response.TryGetProperty("error", out _)) throw new Exception(line);
        return response.GetProperty("result").Clone();
    }
    try
    {
        await Send("initialize", new { protocolVersion = "2025-11-25", capabilities = new {}, clientInfo = new { name = "probe", version = "1" } });
        await bridge.StandardInput.WriteLineAsync("""{"jsonrpc":"2.0","method":"notifications/initialized"}""");
        var published = (await Send("tools/list", new {})).GetProperty("tools");
        Check(published.GetArrayLength() == 1 && published[0].GetProperty("name").GetString() == selected.Tool.Name, "export filter");
        var response = await Send("tools/call", new { name = selected.Tool.Name, arguments = date });
        Check(JsonElement.DeepEquals(response.GetProperty("structuredContent"), view.Result), "bridge mismatch");
        Check(hub.History[0].Caller == "本机桥接", "bridge audit");
        var denied = await Send("tools/call", new { name = "utility_sum", arguments = sum });
        Check(denied.GetProperty("isError").GetBoolean(), "undeclared tool reached");
        await hub.Module("calendar").SwitchAsync(new("2.0"));
        Check((await Send("tools/list", new {})).GetProperty("tools").GetArrayLength() == 0, "old generation exposed");
        Check((await model.RespondAsync("text", textRequest)).GetProperty("isError").GetBoolean(), "stale model");
    }
    finally { await export.DisposeAsync(); }
    await bridge.WaitForExitAsync(token);
    Check(await bridge.StandardOutput.ReadToEndAsync(token) == "", "data after revocation");
}
using (var replay = Launch(export.Pairing))
{
    await replay.WaitForExitAsync(token);
    Check(replay.ExitCode != 0, "reused pairing");
}
await hub.Module("utility").SwitchAsync(null);
Check(hub.Routes().Length == 1, "unload did not remove tools");
Console.WriteLine("PASS raw MCP bridge, identity check, selective list/call, stale model and grant, revoke, replay, unload");
