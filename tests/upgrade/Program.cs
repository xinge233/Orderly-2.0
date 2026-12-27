using Orderly.Runtime;
using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

var dist = args[0];
var home = args[1];
var data = Path.Combine(home, "data");
var dir = Directory.CreateDirectory(Path.Combine(home, "fixtures")).FullName;
var rounds = int.Parse(args[2]);
void Check(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}
async Task Reject(Func<Task> action, string label)
{
    try { await action(); }
    catch (Exception e) when ((label=="stale route" && e is InvalidOperationException) || e is InvalidDataException or UnauthorizedAccessException or OperationCanceledException or IOException)
    { Console.WriteLine($"PASS {label} ({e.GetType().Name})"); return; }
    throw new Exception(label);
}
string Package(string id) => Path.Combine(home, id+"-5.1.0.orderly-backend");
var paths = new Dictionary<string,string>();
var report = new Dictionary<string,object>();
var host = Environment.ProcessId;
await using (var hub = new ToolHub { Workspace = new(data, dist) })
{
    var ws = hub.Workspace;
    ws.AuthorizeRoot(dir);
    BackendState State(string id) => ws.Backends.Single(b => b.Id == id);
    Route Route(string name) => hub.Routes().Single(r => r.Tool.Name == name);
    Task<Invocation> Call(Route route, object input) =>
        hub.ExecuteAsync(route.Source, route.Tool.Name, route.Version, JsonSerializer.SerializeToElement(input));
    Check(ws.Backends.All(b=>b.Pid==null), "cold lazy activation");
    foreach (var id in new[] { "schedule","files" })
    {
        string? archive = Package(id);
        var list = id + "_list";
        var write = id == "schedule" ? "schedule_create" : "files_mkdir";
        object input = id == "schedule" ? new { title="Test",start="2026-12-28T09:00",end="2026-12-28T10:00" } : new { path="abc" };
        var pending = (await Call(Route(write),input)).Result.GetProperty("id").GetString()!;
        var original = State(id);
        Check(original.Pid != null, "call starts worker");
        await Reject(()=>ws.ReplaceBackendAsync(id, archive, _=>false), "decline before launch");
        await Reject(()=>ws.ReplaceBackendAsync(id, Package(id=="files"?"schedule":"files"), _=>true), "cross-source");
        var wrong = Path.Combine(dist,"features", (id=="files"?"schedule":"files")+".dll");
        foreach (var fault in new[]{"contract","hash","binary","migration"})
        {
            var bad = Path.Combine(home, id+fault+".orderly-backend");
            var dll = File.ReadAllBytes(wrong);
            var spec = new BackendPackage(1,id,"9.0","Test",fault=="contract" ? "wrong" : original.Contract,
                fault=="migration"?2:1, fault=="hash" ? original.Sha256 : Convert.ToHexString(SHA256.HashData(dll)));
            using (var zip = ZipFile.Open(bad,ZipArchiveMode.Create))
            {
                using (var manifest = zip.CreateEntry("backend.json").Open()) JsonSerializer.Serialize(manifest,spec,JsonSerializerOptions.Web);
                using var file = zip.CreateEntry("policy.dll").Open();
                file.Write(dll);
            }
            await Reject(()=>ws.ReplaceBackendAsync(id,bad,_=>true),fault);
        }
        Check(original==State(id) && ws.History.Single(c=>c.Id==pending).State=="pending","candidate failure preserves state");
        ws.SetAccess(list,new(true,true));
        List<double> samples = [];
        var approvals = 0;
        bool Approve(string text) { approvals++; return text.Contains("SHA-256") && text.Contains("当前用户权限"); }
        var oldRoute = Route(list);
        for (var i=0; i<rounds; i++)
        {
            var before = State(id);
            using var process = Process.GetProcessById(before.Pid!.Value);
            var clock = Stopwatch.StartNew();
            await ws.ReplaceBackendAsync(id, i%2==0 ? archive : null, Approve);
            clock.Stop();
            samples.Add(clock.Elapsed.TotalMilliseconds);
            if (i%10==9)
            {
                using var hostProcess = Process.GetCurrentProcess();
                Console.WriteLine($"handles={hostProcess.HandleCount} threads={hostProcess.Threads.Count} privateMiB={hostProcess.PrivateMemorySize64/1048576}");
            }
            var after = State(id);
            Check(after.Pid!=null && after.Generation!=before.Generation && before.Sha256!=after.Sha256 && process.HasExited &&
                Environment.ProcessId==host && after.Builtin==(i%2==1), "switch process, digest, generation and retire old worker");
            await Call(Route(list),new {});
            if (i%10==9) Console.WriteLine($"{id} {i+1}/{rounds}");
        }
        Check(approvals==rounds && !ws.Tools.Single(c=>c.Tool.Name==list).Access.Model, "fresh approval and grant reset");
        await Reject(()=>Call(oldRoute,new {}), "stale route");
        await Reject(()=>Task.Run(()=>ws.Confirm(pending,_=>true)), "expired preview");
        if (State(id).Builtin) await ws.ReplaceBackendAsync(id,archive,Approve);
        using (var failed = Process.GetProcessById(State(id).Pid!.Value))
        {
            failed.Kill();
            await failed.WaitForExitAsync();
        }
        await Call(Route(list),new {});
        Check(State(id).Pid!=null, "restart after worker crash");
        paths[id] = Path.Join(data,"backends",State(id).Sha256+".dll");
        var p95 = samples.Order().ElementAt((int)Math.Ceiling(.95*rounds)-1);
        Console.WriteLine($"PASS {id} {rounds} replacements, p95={p95:F1}ms, approvals={approvals}");
        report[id] = new { p95, samples };
    }
    // Exercise authorization changes during a real enumeration, with another
    // policy and SQLite reads remaining available at the same time.
    for (int i=0;i<3000;i++) File.WriteAllText(Path.Join(dir,$"{i}.txt"),"fixture");
    var scan = Call(Route("files_duplicates"), new {});
    await Task.Delay(45);
    var parallel = Stopwatch.StartNew();
    await Call(Route("schedule_list"),new {});
    Check(!scan.IsCompleted, "other module must make progress while scanning");
    ws.AuthorizeRoot(null);
    try { await scan; throw new Exception("revoked scan returned results"); }
    catch (OperationCanceledException) { Console.WriteLine($"PASS concurrent list and root revocation in {parallel.ElapsedMilliseconds}ms"); }
    ws.TrimBackends();
    Check(ws.Backends.All(b=>b.Pid==null), "trim");
}
using (var safe = new Workspace(data,dist,true)) Check(safe.Backends.All(x=>x.Builtin),"safe mode");
using (var reopened = new Workspace(data,dist)) Check(reopened.Backends.All(x=>!x.Builtin),"persistence");
File.AppendAllText(paths["files"], "damaged");
using (var fallback = new Workspace(data,dist)) Check(fallback.Backends.Single(x=>x.Id=="files") is {Builtin:true, Warning:not null},"corruption fallback");
File.WriteAllText(Path.Join(home,"samples.json"),JsonSerializer.Serialize(report));
Console.WriteLine("PASS upgrade, crash, restart, safe mode and tamper fallback");
