using System.Collections.Concurrent;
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

// ---------------- External write pilot: schedule_create only ----------------
static bool IsError(JsonElement result) =>
    result.TryGetProperty("isError", out var flag) && flag.ValueKind == JsonValueKind.True;
static string ResultText(JsonElement result) => result.GetProperty("content")[0].GetProperty("text").GetString() ?? "";
static object PilotArgs(string requestId, string title = "P4 写入试点-正例") => new Dictionary<string, object?>
{
    ["title"] = title, ["start"] = "2026-12-28T09:00", ["end"] = "2026-12-28T10:00",
    ["place"] = "虚构会议室", ["category"] = "测试", ["notes"] = "仅隔离虚构数据", ["requestId"] = requestId
};
static object WriteRangeArgs(string requestId, string title, string start, string end) => new Dictionary<string, object?>
{
    ["title"] = title, ["start"] = start, ["end"] = end, ["requestId"] = requestId
};

var projectRoot = new DirectoryInfo(AppContext.BaseDirectory);
while (projectRoot != null && !File.Exists(Path.Join(projectRoot.FullName,"Directory.Build.props")))
    projectRoot=projectRoot.Parent;
if (projectRoot==null) throw new InvalidOperationException("Run from repository test build");
var pilotRoot = Path.Combine(projectRoot.FullName,".dev","tests", "mcp-write-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(pilotRoot);
var pilotData = Path.Combine(pilotRoot, "data");
var writeHub = new ToolHub { Workspace = new Workspace(pilotData, root) };
var ws = writeHub.Workspace!;
var scheduleVersion = writeHub.Routes().Single(r => r.Source == "schedule" && r.Tool.Name == "schedule_list").Version;
async Task<JsonElement> Rows() =>
    (await writeHub.ExecuteAsync("schedule", "schedule_list", scheduleVersion, Json(new { }))).Result;
async Task<int> RowCount() => (await Rows()).GetArrayLength();
using var writeLimit = new CancellationTokenSource(TimeSpan.FromSeconds(120));
var wt = writeLimit.Token;
async Task WaitUntil(Func<bool> condition, string label)
{
    var until = DateTime.UtcNow.AddSeconds(8);
    while (!condition())
    {
        if (DateTime.UtcNow > until) throw new Exception("timed out waiting for " + label);
        await Task.Delay(20, wt);
    }
}

// Explicit creation only: read-only constructor rejects the workspace route, disabled capability rejects write pilot.
var createRoute = writeHub.Routes().Single(t => t.Source == "schedule" && t.Tool.Name == "schedule_create");
await Reject(async () => { _ = new ReadOnlyExport(writeHub, createRoute, root, _ => Task.FromResult(true)); await Task.CompletedTask; });
ws.SetAccess("schedule_create", new Access(Enabled: false, Model: false, Automatic: false));
await Reject(async () => { _ = new ReadOnlyExport(writeHub, root, _ => Task.FromResult(true), (_, _) => Task.FromResult(true)); await Task.CompletedTask; });
// Turn on the UI automatic flag to prove the external write still asks approveWrite every time.
ws.SetAccess("schedule_create", new Access(Enabled: true, Model: false, Automatic: true));
Check(RowCount().GetAwaiter().GetResult() == 0, "fresh fixture");

var approveCalls = 0;
string seenDetail = "";
var approvalRows = new ConcurrentQueue<int>();
var approvalPending = new ConcurrentQueue<int>();
TaskCompletionSource<bool>? gate = null;
var decision = true;
string aId, bId;
await using (var pilot = new ReadOnlyExport(writeHub, root, _ => Task.FromResult(true), async (detail, ct) =>
{
    Interlocked.Increment(ref approveCalls);
    seenDetail = detail;
    approvalRows.Enqueue(await RowCount());
    approvalPending.Enqueue(ws.History.Count(h => h.Tool == "schedule_create" && h.State == "pending"));
    if (gate != null) return await gate.Task.WaitAsync(ct);
    return decision;
}))
{
    await using var bridge = new BridgeProcess(root, pilot.Pairing);
    await bridge.InitializeAsync(wt);
    var listed = (await bridge.SendAsync("tools/list", new { }, wt)).GetProperty("tools");
    Check(listed.GetArrayLength() == 1, "write export exposes one tool");
    var published = listed[0];
    Check(published.GetProperty("name").GetString() == "schedule_create" &&
        published.GetProperty("description").GetString()!.Contains("逐次批准"), "write export tool identity");
    var annotations = published.GetProperty("annotations");
    Check(annotations.TryGetProperty("readOnlyHint", out var ro) && ro.ValueKind == JsonValueKind.False &&
        annotations.GetProperty("idempotentHint").GetBoolean(), "write export annotations");
    var inputSchema = published.GetProperty("inputSchema");
    Check(inputSchema.GetProperty("additionalProperties").GetBoolean() == false, "write schema closed");
    Check(inputSchema.GetProperty("required").EnumerateArray().Select(e => e.GetString()).SequenceEqual(
        new[] { "title", "start", "end", "requestId" }), "workspace contract plus requestId");
    var propertiesElement = inputSchema.GetProperty("properties");
    Check(propertiesElement.EnumerateObject().Select(p => p.Name).OrderBy(n => n).SequenceEqual(
        new[] { "category", "end", "notes", "place", "requestId", "start", "title" }), "write schema properties");
    Check(propertiesElement.GetProperty("notes").GetProperty("maxLength").GetInt32() == 1024 &&
        propertiesElement.GetProperty("requestId").GetProperty("minLength").GetInt32() == 1 &&
        propertiesElement.GetProperty("requestId").GetProperty("maxLength").GetInt32() == 128, "requestId and notes bounds");
    var outputSchema = published.GetProperty("outputSchema");
    Check(outputSchema.GetProperty("required").EnumerateArray().Select(e => e.GetString()).SequenceEqual(
        new[] { "requestId", "changeId", "state", "replayed" }), "write output schema");

    // Malformed/undeclared/externally rejected arguments never ask for approval and never write.
    var missing = await bridge.CallAsync("schedule_create", new Dictionary<string, object?>
    {
        ["title"] = "P4 缺少请求标识", ["start"] = "2026-12-28T09:00", ["end"] = "2026-12-28T10:00"
    }, wt);
    Check(IsError(missing) && ResultText(missing).Contains("未写入"), "missing requestId rejected");
    var extra = await bridge.CallAsync("schedule_create", new Dictionary<string, object?>
    {
        ["title"] = "P4 额外字段", ["start"] = "2026-12-28T09:00", ["end"] = "2026-12-28T10:00",
        ["requestId"] = "p4-extra", ["approved"] = true
    }, wt);
    Check(IsError(extra) && ResultText(extra).Contains("未写入"), "unknown field rejected");
    var badEmpty = await bridge.CallAsync("schedule_create", PilotArgs("p4-empty", ""), wt);
    var badFormat = await bridge.CallAsync("schedule_create", WriteRangeArgs("p4-format", "P4 格式错误", "2026-12-28 09:00", "2026-12-28T10:00"), wt);
    var badRange = await bridge.CallAsync("schedule_create", WriteRangeArgs("p4-range", "P4 时间倒置", "2026-12-28T10:00", "2026-12-28T09:00"), wt);
    var badId = await bridge.CallAsync("schedule_create", PilotArgs("p4 bad id"), wt);
    var wrongList = await bridge.CallAsync("schedule_list", new { requestId = "p4-list" }, wt);
    var wrongSum = await bridge.CallAsync("utility_sum", new { }, wt);
    Check(new[] { badEmpty, badFormat, badRange, badId, wrongList, wrongSum }.All(IsError), "invalid calls rejected");
    Check(approveCalls == 0 && await RowCount() == 0 && ws.History.All(h => h.State != "pending"), "invalid calls did not write or ask");

    var a = await bridge.CallAsync("schedule_create", PilotArgs("p4-main-001"), wt);
    Check(!IsError(a), "approved create: " + ResultText(a));
    var aData = a.GetProperty("structuredContent");
    aId = aData.GetProperty("changeId").GetString()!;
    Check(aData.GetProperty("requestId").GetString() == "p4-main-001" &&
        aData.GetProperty("state").GetString() == "done" && aData.GetProperty("replayed").ValueKind == JsonValueKind.False &&
        aData.GetProperty("changeId").GetString()!.Length is > 0 and <= 64, "create result shape");
    Check(approveCalls == 1 && approvalRows.Single() == 0 && approvalPending.Single() == 1, "automatic grant did not bypass approveWrite");
    Check(seenDetail.Contains("外部 MCP 客户端请求新建一条安排") && seenDetail.Contains("标题：P4 写入试点-正例") &&
        seenDetail.Contains("开始：2026-12-28T09:00") && seenDetail.Contains("结束：2026-12-28T10:00") &&
        seenDetail.Contains("地点：虚构会议室") && seenDetail.Contains("分类：测试") &&
        seenDetail.Contains("备注：仅隔离虚构数据") && seenDetail.Contains("请求标识：p4-main-001") &&
        seenDetail.Contains("不会写入") && seenDetail.Contains("来源：本机桥接"), "Chinese approval detail");
    Check(ws.History.Any(h => h.Id == aId && h.Caller == "本机桥接" && h.Tool == "schedule_create" && h.State == "done"), "workspace audit");
    Check(writeHub.History.Any(h => h.Tool == "schedule_create" && h.Caller == "本机桥接" && h.Status == "成功"), "hub audit");
    var written = await Rows();
    Check(written.GetArrayLength() == 1 && written[0].GetProperty("data").GetProperty("title").GetString() == "P4 写入试点-正例", "record written");

    var replayA = await bridge.CallAsync("schedule_create", PilotArgs("p4-main-001"), wt);
    var replayAData = replayA.GetProperty("structuredContent");
    Check(!IsError(replayA) && replayAData.GetProperty("replayed").GetBoolean() &&
        replayAData.GetProperty("changeId").GetString() == aId && replayAData.GetProperty("state").GetString() == "done" &&
        approveCalls == 1 && await RowCount() == 1, "idempotent replay without approval or duplicate");

    var undone = ws.Undo(aId);
    Check(undone.InverseOf == aId && undone.State == "pending", "undo prepared");
    ws.Confirm(undone.Id, _ => true);
    Check(await RowCount() == 0 && ws.History.Any(h => h.Id == aId && h.State == "undone") &&
        ws.History.Any(h => h.Id == undone.Id && h.State == "done"), "undo applied through workspace");
    var replayUndone = await bridge.CallAsync("schedule_create", PilotArgs("p4-main-001"), wt);
    Check(!IsError(replayUndone) && replayUndone.GetProperty("structuredContent").GetProperty("replayed").GetBoolean() &&
        replayUndone.GetProperty("structuredContent").GetProperty("changeId").GetString() == aId &&
        approveCalls == 1 && await RowCount() == 0, "replay after undo does not recreate");

    var b = await bridge.CallAsync("schedule_create", PilotArgs("p4-main-002", "P4 写入试点-重建"), wt);
    var bData = b.GetProperty("structuredContent");
    bId = bData.GetProperty("changeId").GetString()!;
    Check(!IsError(b) && bData.GetProperty("replayed").ValueKind == JsonValueKind.False && approveCalls == 2 && await RowCount() == 1, "new requestId after undo writes");
    var conflict = await bridge.CallAsync("schedule_create", PilotArgs("p4-main-002", "P4 写入试点-不同参数"), wt);
    Check(IsError(conflict) && ResultText(conflict).Contains("不同参数") && approveCalls == 2 && await RowCount() == 1, "requestId conflict rejected");

    decision = false;
    var deniedArgs = PilotArgs("p4-main-003", "P4 写入试点-拒绝后重试");
    var denied = await bridge.CallAsync("schedule_create", deniedArgs, wt);
    Check(IsError(denied) && ResultText(denied).Contains("未获本机批准") && approveCalls == 3 && await RowCount() == 1 &&
        ws.History.Any(h => h.Tool == "schedule_create" && h.State == "cancelled" && h.Caller == "本机桥接") &&
        ws.History.All(h => h.State != "pending"), "denial cancels and does not write");
    decision = true;
    var retried = await bridge.CallAsync("schedule_create", deniedArgs, wt);
    Check(!IsError(retried) && retried.GetProperty("structuredContent").GetProperty("replayed").ValueKind == JsonValueKind.False &&
        approveCalls == 4 && await RowCount() == 2, "denied requestId may be retried");

    gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    var concurrentArgs = PilotArgs("p4-main-004", "P4 写入试点-并发");
    var (_, firstRaw) = await bridge.StartCallAsync("schedule_create", concurrentArgs);
    await WaitUntil(() => approveCalls == 5, "concurrent approval entered");
    var pendingExternal = ws.History.Single(c => c.Caller == "本机桥接" && c.State == "pending");
    try { ws.Confirm(pendingExternal.Id, _ => true); throw new Exception("ordinary approval bypass"); }
    catch (InvalidDataException e) when (e.Message.Contains("配对窗口")) { }
    var busy = await bridge.CallAsync("schedule_create", concurrentArgs, wt);
    Check(IsError(busy) && ResultText(busy).Contains("正在处理中") && approveCalls == 5 && await RowCount() == 2, "in-flight duplicate is busy");
    gate.SetResult(true);
    var firstDone = BridgeProcess.Unwrap(await firstRaw.WaitAsync(wt));
    Check(!IsError(firstDone) && firstDone.GetProperty("structuredContent").GetProperty("replayed").ValueKind == JsonValueKind.False &&
        approveCalls == 5 && await RowCount() == 3, "concurrent first commits once");
    gate = null;
}

// Short injectable approval timeout: even a late `true` from an uncooperative callback cannot write.
var before = await RowCount();
var slowCalls = 0;
await using (var slow = new ReadOnlyExport(writeHub, root, _ => Task.FromResult(true), async (detail, ct) =>
{
    Interlocked.Increment(ref slowCalls);
    await Task.Delay(1500);
    return true;
}))
{
    slow.WriteApprovalTimeout = TimeSpan.FromMilliseconds(250);
    await using var bridge = new BridgeProcess(root, slow.Pairing);
    await bridge.InitializeAsync(wt);
    var clock = Stopwatch.StartNew();
    var timedOut = await bridge.CallAsync("schedule_create", PilotArgs("p4-timeout-001", "P4 写入试点-超时"), wt);
    clock.Stop();
    Check(IsError(timedOut) && ResultText(timedOut).Contains("超时") && clock.ElapsedMilliseconds < 1400 && slowCalls == 1, "short timeout cancels approval wait");
    await Task.Delay(1600, wt);
    Check(await RowCount() == before && ws.History.All(h => h.State != "pending") &&
        ws.History.Any(h => h.Tool == "schedule_create" && h.State == "cancelled" && h.Caller == "本机桥接"), "late approval after timeout did not write");
}

// Connection break while the approval is pending: the callback's token is cancelled; late true is ignored.
var disconnectEntered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
var disconnectCancelled = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
var disconnectExport = new ReadOnlyExport(writeHub, root, _ => Task.FromResult(true), async (detail, ct) =>
{
    disconnectEntered.TrySetResult(true);
    using var registration = ct.Register(() => disconnectCancelled.TrySetResult(true));
    try { await Task.Delay(Timeout.InfiniteTimeSpan, ct); return true; }
    catch (OperationCanceledException) { return true; }
});
var disconnectBridge = new BridgeProcess(root, disconnectExport.Pairing);
try
{
    await disconnectBridge.InitializeAsync(wt);
    var (_, raw) = await disconnectBridge.StartCallAsync("schedule_create", PilotArgs("p4-disconnect-001", "P4 写入试点-断开"));
    await disconnectEntered.Task.WaitAsync(wt);
    disconnectBridge.CloseInput();
    await disconnectCancelled.Task.WaitAsync(wt);
    await WaitUntil(() => disconnectExport.State.Contains("已断开"), "disconnect state");
    await WaitUntil(() => ws.History.All(h => h.State != "pending"), "disconnect cancels pending");
    await Task.Delay(150, wt);
    Check(await RowCount() == before && ws.History.Any(h => h.Tool == "schedule_create" && h.State == "cancelled" && h.Caller == "本机桥接"), "disconnect token cancellation and late true did not write");
}
finally
{
    await disconnectExport.DisposeAsync();
    await disconnectBridge.DisposeAsync();
}

// Capability revocation while the approval dialog is open: the tool disappears and even an approved continuation cannot write.
var revokeEntered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
var revokeGate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
await using (var accessExport = new ReadOnlyExport(writeHub, root, _ => Task.FromResult(true), async (detail, ct) =>
{
    revokeEntered.TrySetResult(true);
    return await revokeGate.Task.WaitAsync(ct);
}))
{
    await using var bridge = new BridgeProcess(root, accessExport.Pairing);
    await bridge.InitializeAsync(wt);
    var (_, raw) = await bridge.StartCallAsync("schedule_create", PilotArgs("p4-revoke-001", "P4 写入试点-撤权"));
    await revokeEntered.Task.WaitAsync(wt);
    ws.SetAccess("schedule_create", new Access(Enabled: false, Model: false, Automatic: false));
    var afterRevoke = (await bridge.SendAsync("tools/list", new { }, wt)).GetProperty("tools");
    Check(afterRevoke.GetArrayLength() == 0, "revoked write tool hidden");
    revokeGate.SetResult(true);
    var revoked = BridgeProcess.Unwrap(await raw.WaitAsync(wt));
    Check(IsError(revoked) && ResultText(revoked).Contains("未写入") && await RowCount() == before, "revocation mid-approval blocked write");
    Check(ws.History.All(h => h.State != "pending") &&
        ws.History.Any(h => h.Tool == "schedule_create" && h.State == "expired" && h.Caller == "本机桥接"), "revocation expired pending change");
    ws.SetAccess("schedule_create", new Access(Enabled: true, Model: false, Automatic: true));
    await Task.Delay(150, wt);
    Check(await RowCount() == before, "re-grant does not write an expired approval");
}

// Explicit session disposal (revocation) during approval: token cancelled, nothing written, pairing cannot be replayed.
var disposeEntered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
var disposeCancelled = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
var disposeExport = new ReadOnlyExport(writeHub, root, _ => Task.FromResult(true), async (detail, ct) =>
{
    disposeEntered.TrySetResult(true);
    using var registration = ct.Register(() => disposeCancelled.TrySetResult(true));
    try { await Task.Delay(Timeout.InfiniteTimeSpan, ct); return true; }
    catch (OperationCanceledException) { return true; }
});
var disposeBridge = new BridgeProcess(root, disposeExport.Pairing);
var disposeDone = false;
try
{
    await disposeBridge.InitializeAsync(wt);
    var (_, raw) = await disposeBridge.StartCallAsync("schedule_create", PilotArgs("p4-dispose-001", "P4 写入试点-撤销会话"));
    await disposeEntered.Task.WaitAsync(wt);
    await disposeExport.DisposeAsync();
    disposeDone = true;
    await disposeCancelled.Task.WaitAsync(wt);
    await disposeBridge.WaitForExitAsync(wt);
    await Task.Delay(150, wt);
    var disposeRows = await RowCount();
    var disposeStates = string.Join(",", ws.History.Select(h => h.Tool + ":" + h.State + ":" + h.Caller));
    Check(disposeExport.State.Contains("已撤销") && disposeRows == before && ws.History.All(h => h.State != "pending") &&
        ws.History.Any(h => h.Tool == "schedule_create" && h.State == "cancelled" && h.Caller == "本机桥接"),
        $"session revocation cancelled approval token and blocked late true [state={disposeExport.State}; rows={disposeRows}/{before}; history={disposeStates}]");
    var replayPairing = new BridgeProcess(root, disposeExport.Pairing);
    await replayPairing.WaitForExitAsync(wt);
    var replayExit = replayPairing.ExitCode;
    await replayPairing.DisposeAsync();
    Check(replayExit != 0, "revoked write pairing cannot be reused");
}
finally
{
    if (!disposeDone) await disposeExport.DisposeAsync();
    await disposeBridge.DisposeAsync();
}

// Closing the confirmation window cancels approval (the callback surfaces cancellation), without writing.
await using (var cancelExport = new ReadOnlyExport(writeHub, root, _ => Task.FromResult(true), async (detail, ct) =>
{
    await Task.Delay(60, ct);
    throw new OperationCanceledException("用户关闭了确认窗口", ct);
}))
{
    await using var bridge = new BridgeProcess(root, cancelExport.Pairing);
    await bridge.InitializeAsync(wt);
    var cancelled = await bridge.CallAsync("schedule_create", PilotArgs("p4-cancel-001", "P4 写入试点-用户取消"), wt);
    Check(IsError(cancelled) && ResultText(cancelled).Contains("已取消") && await RowCount() == before &&
        ws.History.All(h => h.State != "pending") &&
        ws.History.Any(h => h.Tool == "schedule_create" && h.State == "cancelled" && h.Caller == "本机桥接"), "confirmation window cancellation rejected without writing");
}

// Receipts live in the workspace store, not only in process memory.
ws.Dispose();
await using (var reopenedHub = new ToolHub { Workspace = new Workspace(pilotData, root) })
{
    var reopenedVersion = reopenedHub.Routes().Single(r => r.Source == "schedule" && r.Tool.Name == "schedule_list").Version;
    var reopenedCalls = 0;
    await using var reopenedExport = new ReadOnlyExport(reopenedHub, root, _ => Task.FromResult(true), (detail, ct) =>
    {
        Interlocked.Increment(ref reopenedCalls);
        return Task.FromResult(true);
    });
    await using var bridge = new BridgeProcess(root, reopenedExport.Pairing);
    await bridge.InitializeAsync(wt);
    var replayedB = await bridge.CallAsync("schedule_create", PilotArgs("p4-main-002", "P4 写入试点-重建"), wt);
    var replayedBData = replayedB.GetProperty("structuredContent");
    Check(!IsError(replayedB) && replayedBData.GetProperty("replayed").GetBoolean() &&
        replayedBData.GetProperty("changeId").GetString() == bId && reopenedCalls == 0, "requestId receipt survives workspace reopen");
    var replayedA = await bridge.CallAsync("schedule_create", PilotArgs("p4-main-001"), wt);
    var reopenedRows = (await reopenedHub.ExecuteAsync("schedule", "schedule_list", reopenedVersion, Json(new { }))).Result;
    Check(replayedA.GetProperty("structuredContent").GetProperty("changeId").GetString() == aId &&
        replayedA.GetProperty("structuredContent").GetProperty("replayed").GetBoolean() &&
        reopenedCalls == 0 && reopenedRows.GetArrayLength() == before, "undone receipt durable and no duplicate rows");
}
Console.WriteLine("PASS external MCP write pilot: schedule_create contract, explicit requestId idempotency, conflict/busy, per-write approval (Automatic ignored), denial, timeout, disconnect, access/session revocation, user cancel, undo and durable receipts");

sealed class BridgeProcess : IAsyncDisposable
{
    readonly Process process;
    readonly ConcurrentDictionary<long, TaskCompletionSource<JsonElement>> pending = new();
    readonly Task pump;
    long next;

    public BridgeProcess(string root, string? pairing)
    {
        var info = new ProcessStartInfo(Path.Combine(root, "Orderly.McpBridge.exe"))
        {
            UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true,
            RedirectStandardError = true, CreateNoWindow = true
        };
        if (pairing != null) info.Environment["ORDERLY_PAIR"] = pairing;
        process = Process.Start(info)!;
        pump = PumpAsync();
    }

    public int ExitCode => process.ExitCode;

    async Task PumpAsync()
    {
        try
        {
            while (await process.StandardOutput.ReadLineAsync() is string line)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                using var document = JsonDocument.Parse(line);
                var root = document.RootElement;
                if (root.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.Number &&
                    pending.TryGetValue(id.GetInt64(), out var waiter))
                    waiter.TrySetResult(root.Clone());
            }
            foreach (var waiter in pending.Values) waiter.TrySetException(new IOException("bridge EOF"));
        }
        catch (Exception ex)
        {
            foreach (var waiter in pending.Values) waiter.TrySetException(ex);
        }
    }

    public async Task<(long Id, Task<JsonElement> Raw)> StartAsync(string method, object parameters)
    {
        var id = Interlocked.Increment(ref next);
        var waiter = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        pending[id] = waiter;
        await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id, method, @params = parameters }));
        _ = waiter.Task.ContinueWith(_ => pending.TryRemove(id, out var _), TaskScheduler.Default);
        return (id, waiter.Task);
    }

    public async Task<JsonElement> SendAsync(string method, object parameters, CancellationToken ct = default)
    {
        var (_, raw) = await StartAsync(method, parameters);
        return Unwrap(await raw.WaitAsync(ct));
    }

    public Task<JsonElement> CallAsync(string name, object arguments, CancellationToken ct = default) =>
        SendAsync("tools/call", new { name, arguments }, ct);

    public async Task<(long Id, Task<JsonElement> Raw)> StartCallAsync(string name, object arguments) =>
        await StartAsync("tools/call", new { name, arguments });

    public Task NotifyAsync(string method, object? parameters = null) => process.StandardInput.WriteLineAsync(
        parameters == null
            ? JsonSerializer.Serialize(new { jsonrpc = "2.0", method })
            : JsonSerializer.Serialize(new { jsonrpc = "2.0", method, @params = parameters }));

    public async Task InitializeAsync(CancellationToken ct)
    {
        await SendAsync("initialize", new { protocolVersion = "2025-11-25", capabilities = new { }, clientInfo = new { name = "write-probe", version = "1" } }, ct);
        await NotifyAsync("notifications/initialized");
    }

    public static JsonElement Unwrap(JsonElement raw)
    {
        if (raw.TryGetProperty("error", out var error)) throw new Exception("RPC error: " + error.GetRawText());
        return raw.GetProperty("result").Clone();
    }

    public void CloseInput() { try { process.StandardInput.Close(); } catch { } }
    public void Kill() { try { if (!process.HasExited) process.Kill(true); } catch { } }
    public Task WaitForExitAsync(CancellationToken ct) => process.WaitForExitAsync(ct);

    public async ValueTask DisposeAsync()
    {
        Kill();
        try { await process.WaitForExitAsync(); } catch { }
        try { await pump.WaitAsync(TimeSpan.FromSeconds(2)); } catch { }
        process.Dispose();
    }
}
