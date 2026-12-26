using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Package = TestPackages;

var root = Path.GetFullPath(args[0]);
var manifest = Path.Combine(root, "builtin.json");
var count = args.Length > 1 ? int.Parse(args[1]) : 4;
ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
var date = new DateOnly(2026, 12, 24);
static void Check(bool ok, string context)
{
    if (!ok) throw new InvalidOperationException(context);
}

var definition = Orderly.Runtime.ModuleDefinition.Load(manifest);
void Reject(Action check)
{
    try { check(); throw new Exception("accepted invalid contract"); }
    catch (InvalidDataException) { }
}
Reject(() => definition.CheckArguments(JsonSerializer.SerializeToElement(new { date = "2026-01-01", extra = true })));
Reject(() => definition.CheckArguments(JsonSerializer.SerializeToElement(new { date = 123 })));
Reject(() => definition.CheckResult(JsonSerializer.SerializeToElement(new {
    date = "2026-01-01", edition = "1.0", items = new[] {
        new { id = "x", title = "x", start = "25:00", end = "12:00", place = "x", category = "x" }
    }
}), definition.Probe, "1.0"));
Reject(() => definition.CheckResult(JsonSerializer.SerializeToElement(new {
    date = "2026-01-02", edition = "1.0", items = Array.Empty<object>()
}), definition.Probe, "1.0"));
await using (var hostRuntime = new Orderly.Runtime.ModuleRuntime(root, definition))
{
    await hostRuntime.SwitchAsync(Package.One);
    try { await hostRuntime.ReadAsync(definition.Probe, generation: 0); throw new Exception("stale call accepted"); }
    catch (InvalidOperationException e) when (e.Message.Contains("已切换")) { }
}
Console.WriteLine("PASS invalid arguments, time, mismatched echo and stale generation rejected");

foreach (var version in new[] { "2025-11-25", "2026-07-28" })
    await Interop(version);

// Deliberately supply only v1 in an isolated fixture, leaving the real packages intact.
var isolated = Path.Combine(Environment.GetEnvironmentVariable("ORDERLY_DIAGNOSTICS") ?? Path.Combine(".dev", "tests"), "missing-version-" + Guid.NewGuid().ToString("N"));
var firstPackage = Path.Combine(isolated, "modules/calendar/1.0");
Directory.CreateDirectory(firstPackage);
foreach (var file in Directory.GetFiles(Path.Combine(root, "modules/calendar/1.0")))
    File.Copy(file, Path.Combine(firstPackage, Path.GetFileName(file)));
await using (var missing = new CalendarFixture(isolated, manifest))
{
    await missing.SwitchAsync(Package.One);
    var before = missing.Current;
    try { await missing.SwitchAsync(Package.Two); throw new Exception("loaded missing candidate"); }
    catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode is 2 or 3 or 267) { }
    Check((await missing.ReadAsync(date)).Module == before, "launch failure changed active worker");
    Console.WriteLine("PASS missing executable preserved current route");
}

await using var runtime = new CalendarFixture(root, manifest);
var host = Process.GetCurrentProcess();
await runtime.SwitchAsync(Package.One);
Check((await runtime.ReadAsync(date)).Agenda.Items.Length == 4, "first load");
var original = runtime.Current!;
try { await runtime.SwitchAsync(Package.Incompatible); throw new Exception("accepted invalid package"); }
catch (InvalidDataException e) when (e.Message.Contains("契约不匹配")) { }
Check(runtime.Current == original && (await runtime.ReadAsync(date)).Module == original, "rollback");
Console.WriteLine("PASS rejected incompatible candidate; same worker still serving");

await runtime.SwitchAsync(Package.SlowOne);
if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
var oldRoute = runtime.Current!;
var prefix = $"Orderly.Read.{oldRoute.Pid}.";
using (var entered = new EventWaitHandle(false, EventResetMode.ManualReset, prefix + "entered"))
using (var release = new EventWaitHandle(false, EventResetMode.ManualReset, prefix + "release"))
{
    var stale = runtime.ReadAsync(date);
    Task replacement;
    try
    {
        Check(entered.WaitOne(4000), "old read never entered the worker");
        replacement = runtime.SwitchAsync(Package.Two);
        var guard = Stopwatch.StartNew();
        while (runtime.Current?.Edition != "2.0" && !replacement.IsCompleted && guard.ElapsedMilliseconds < 4000)
            await Task.Delay(5);
        if (replacement.IsFaulted) await replacement;
        Check(runtime.Current?.Edition == "2.0", "new route not published during old read");
        var fresh = await runtime.ReadAsync(date).WaitAsync(TimeSpan.FromSeconds(3));
        Check(!stale.IsCompleted && !replacement.IsCompleted && fresh.Module != oldRoute &&
              fresh.Agenda.Edition == "2.0" && fresh.Agenda.Items.Length == 5,
              "new route must respond before old read is released");
    }
    finally { release.Set(); }
    var previous = await stale;
    Check(previous.Module == oldRoute && previous.Agenda.Edition == "1.0", "old read was interrupted");
    await replacement;
}
Console.WriteLine("PASS concurrent old and new reads");
using (var cts = new CancellationTokenSource())
{
    cts.Cancel();
    try { await runtime.ReadAsync(date, cts.Token); throw new Exception("ignored cancellation"); }
    catch (OperationCanceledException) { }
}
var samples = new List<double>();
for (var i = 1; i <= count; i++)
{
    using var old = Process.GetProcessById(runtime.Current!.Pid);
    var timer = Stopwatch.StartNew();
    var package = i % 2 == 1 ? Package.One : Package.Two;
    await runtime.SwitchAsync(package);
    var read = await runtime.ReadAsync(date);
    samples.Add(timer.Elapsed.TotalMilliseconds);
    Check(read.Agenda.Items.Length == (package == Package.One ? 4 : 5) && old.HasExited, "swap or reclamation");
    if (i % 10 == 0 || i == count)
    {
        host.Refresh();
        Console.WriteLine($"round={i} handles={host.HandleCount} threads={host.Threads.Count} privateMiB={host.PrivateMemorySize64 / 1048576.0:F1}");
    }
}
using (var last = Process.GetProcessById(runtime.Current!.Pid))
{
    await runtime.SwitchAsync(null);
    Check(last.HasExited && runtime.Current == null, "unload");
    try { await runtime.ReadAsync(date); throw new Exception("read after unload"); }
    catch (InvalidOperationException e) when (e.Message.Contains("请先加载")) { }
}
samples.Sort();
Console.WriteLine($"PASS swaps={count} medianMs={(samples[(count - 1) / 2] + samples[count / 2]) / 2:F1} p95Ms={samples[(int)Math.Ceiling(count * .95)-1]:F1} maxMs={samples[^1]:F1} unload=ok");
for (var i = 0; i < count; ++i)
{
    await runtime.SwitchAsync(i % 2 == 0 ? Package.One : Package.Two);
    using var loaded = Process.GetProcessById(runtime.Current!.Pid);
    await runtime.SwitchAsync(null);
    Check(loaded.HasExited && runtime.Current == null, "reload or unload failed");
}
Console.WriteLine($"PASS load/unload cycles={count}");

// A second client deliberately uses only newline-delimited JSON-RPC, without the C# SDK.
async Task Interop(string version)
{
    var modern = version == "2026-07-28";
    using var child = Process.Start(new ProcessStartInfo(Path.Combine(root, "modules/calendar/1.0/Calendar.exe"))
    {
        RedirectStandardInput = true, RedirectStandardOutput = true,
        CreateNoWindow = true, UseShellExecute = false
    })!;
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
    var id = 0;
    async Task<JsonNode> Call(string method, JsonObject parameters)
    {
        if (modern)
            parameters["_meta"] = new JsonObject
            {
                ["io.modelcontextprotocol/protocolVersion"] = version,
                ["io.modelcontextprotocol/clientCapabilities"] = new JsonObject(),
                ["io.modelcontextprotocol/clientInfo"] = new JsonObject { ["name"] = "probe", ["version"] = "1" }
            };
        var msg = JsonSerializer.Serialize(new { jsonrpc = "2.0", id = ++id, method, @params = parameters });
        await child.StandardInput.WriteLineAsync(msg);
        var line = await child.StandardOutput.ReadLineAsync(timeout.Token);
        var node = JsonNode.Parse(line!)!;
        Check(node["id"]?.GetValue<int>() == id && node["result"] != null, line!);
        return node["result"]!;
    }
    try
    {
        if (modern)
        {
            var info = await Call("server/discover", new());
            Check(info.ToJsonString().Contains(version), info.ToJsonString());
        }
        else
        {
            var info = await Call("initialize", new()
            {
                ["protocolVersion"] = version, ["capabilities"] = new JsonObject(),
                ["clientInfo"] = new JsonObject { ["name"] = "probe", ["version"] = "1" }
            });
            Check(info["protocolVersion"]?.GetValue<string>() == version, "protocol mismatch");
            await child.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new {jsonrpc = "2.0", method = "notifications/initialized"}));
        }
        var catalog = await Call("tools/list", new());
        Check(catalog["tools"]![0]!["name"]!.GetValue<string>() == "calendar_agenda", "tool discovery");
        JsonObject Day(string value) => new() { ["name"] = "calendar_agenda", ["arguments"] = new JsonObject { ["date"] = value } };
        var result = await Call("tools/call", Day("2026-12-24"));
        Check(result["structuredContent"]!["items"]!.AsArray().Count == 4, "bad contents");
        var error = await Call("tools/call", Day("2026-02-30"));
        Check(error["isError"]!.GetValue<bool>(), "invalid date accepted");
        Console.WriteLine($"PASS {version} discovery, list, query, invalid date");
        child.StandardInput.Close();
        await child.WaitForExitAsync(timeout.Token);
        Check(child.ExitCode == 0, "unexpected server exit");
    }
    finally { if (!child.HasExited) child.Kill(true); }
}
