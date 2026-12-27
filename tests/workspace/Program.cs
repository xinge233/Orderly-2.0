using System.IO.Compression;
using System.Diagnostics;
using System.Text.Json;
using Orderly.Runtime;

var dist = Path.GetFullPath(args[0]);
if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
var crash = args.Contains("--crash");
var seed = args.Contains("--appearance-fixture");
var home = seed || crash ? args[^1] : args.Length == 3 && args[1] == "--fixture"
    ? Path.Combine(Path.GetFullPath(".dev/tests"), Guid.ParseExact(args[2], "N").ToString("N"))
    : throw new InvalidOperationException("Use tests/workspace/Test.ps1 to create the filesystem fixture.");
if (seed && !Path.GetFullPath(home).StartsWith(Path.GetFullPath(".dev/tests/ui-"),StringComparison.OrdinalIgnoreCase))
    throw new InvalidOperationException("Invalid fixture directory");
var dir = Directory.CreateDirectory(seed ? Path.Join(home+"-fixtures","files") : Path.Combine(home,"files")).FullName;
var data = seed ? home : Path.Combine(home,"data");
Workspace Open() => new(data, dist);
var hub = new ToolHub { Workspace = Open() };
var ws = hub.Workspace;
async Task<JsonElement> Call(string name, object input)
{
    var tool = hub.Routes().Single(r => r.Tool.Name == name);
    return (await hub.ExecuteAsync(tool.Source, name, tool.Version, JsonSerializer.SerializeToElement(input))).Result;
}
async Task<string> Plan(string name, object input) => (await Call(name,input)).GetProperty("id").GetString()!;
void Check(bool value, string label)
{
    if (!value) throw new Exception(label);
    Console.WriteLine("PASS " + label);
}
async Task Reject(Func<Task> run, string label)
{
    try { await run(); }
    catch (Exception e) when (e is InvalidDataException or UnauthorizedAccessException or IOException)
    { Check(true, label); return; }
    throw new Exception("Should reject " + label);
}
Change Confirm(string id) => ws.Confirm(id, _ => true);
string FileAt(string name) => Path.Combine(dir, name);
string Read(string name) => File.ReadAllText(FileAt(name));
void Write(string name, string body) => File.WriteAllText(FileAt(name), body);
var batch = new { paths = new[] { "a.txt", "b.txt" }, action = "recycle" };
if (seed)
{
    if (!Path.GetFullPath(home).StartsWith(Path.GetFullPath(".dev/tests/ui-"),StringComparison.OrdinalIgnoreCase)
        || ws.History.Length!=0) throw new InvalidOperationException("Use an empty UI test profile.");
    foreach (var path in new[]{"templates/global-theme/pine.orderly-theme","templates/module-theme/pine.orderly-theme",
        "templates/global-theme/clock.orderly-theme"})
        ws.InstallTheme(path,_=>true);
    ws.AuthorizeRoot(dir);
    foreach (var name in new[]{"工作清单.csv","书单.md","季度计划.pdf","设计笔记.txt"}) Write(name,"fixture");
    var date=DateTime.Today;
    int hour=9;
    foreach(var title in new[]{"产品规划会","整理项目资料","晚间阅读"})
    {
        string Time(int h)=>date.AddHours(h).ToString("yyyy-MM-ddTHH:mm");
        Confirm(await Plan("schedule_create",new {title,start=Time(hour),end=Time(hour+1),category="示例"}));
        hour+=5;
    }
    await hub.DisposeAsync();
    return;
}
if (crash)
{
    ws.AfterTransfer = _ => Environment.Exit(73);
    Confirm(await Plan("files_batch", batch));
    throw new Exception("Fault not reached");
}
Check(hub.Routes().Length == 17 && !hub.Model().Describe("function").EnumerateArray().Any(), "17 private tools, model deny by default");
var sample = new { title = "演示", start = "2032-01-01T09:00", end = "2032-01-01T10:00", category = "test" };
await Reject(() => Call("schedule_create", new { sample.start, sample.end, sample.title, confirmed = true }), "reject forged confirmation");
var create = await Plan("schedule_create", sample);
Check((await Call("schedule_list",new {})).GetArrayLength() == 0, "preview has no effect");
Check(ws.Confirm(create, _ => false).State == "cancelled", "deny");
create = await Plan("schedule_create", sample);
Confirm(create);
await Reject(() => Task.FromResult(Confirm(create)), "no replay");
var row = (await Call("schedule_list", new { day = "2032-01-01", category = "test" }))[0];
var key = row.GetProperty("key").GetString();
Check((await Call("schedule_conflicts",new { sample.start,sample.end })).GetArrayLength() == 1, "interval overlap");
var edit = await Plan("schedule_edit", new { key, revision = 1, title = "new", sample.start, sample.end });
var deletion = await Plan("schedule_delete",new { key, revision = 1 });
Confirm(edit);
await Reject(() => Task.FromResult(Confirm(deletion)), "stale revision");
Confirm(ws.Undo(edit).Id);
Check((await Call("schedule_get", new { key })).GetProperty("revision").GetInt32() == 3, "undo advances revision");
var revoked = await Plan("schedule_delete", new { key, revision = 3 });
await Reject(() => Task.FromResult(ws.Confirm(revoked, _ => { ws.SetAccess("schedule_delete",new(false)); return true; })), "revoke during confirmation");
ws.SetAccess("schedule_delete",new());
var removed = Confirm(await Plan("schedule_delete", new { key, revision = 3 }));
Confirm(ws.Undo(removed.Id).Id);
Check((await Call("schedule_list",new {})).GetArrayLength() == 1,"recover deleted record");
await Reject(() => Call("files_list",new {}), "no root");
ws.AuthorizeRoot(dir);
foreach (var path in new[] { "../escape", "C:\\Windows", "x:stream", "nul.txt", ".orderly-recovery/data", "x\\..\\a", "\\\\host\\x" })
    await Reject(() => Call("files_info",new { path }), "path boundary");
Write("a.txt","one"); Write("b.txt","two"); Write("c.txt","two");
Check((await Call("files_duplicates",new {})).GetProperty("rows").GetArrayLength() == 2, "hash duplicates");
var external = Directory.CreateDirectory(Path.Join(home,"outside")).FullName;
var outside = Path.Join(external,"x.txt");
File.WriteAllText(outside,"outside");
if (!TestLinks.CreateHardLinkW(FileAt("link.txt"),outside,0)) throw new IOException("Hardlink fixture failed");
await Reject(()=>Call("files_info",new { path="link.txt" }),"hard link refused");
var junction = new DirectoryInfo(FileAt("junction"));
Check(junction.Attributes.HasFlag(FileAttributes.ReparsePoint) && File.ReadAllText(FileAt("junction/x.txt"))=="outside",
    "real directory junction fixture");
await Reject(()=>Call("files_recycle",new { path="junction/x.txt" }),"directory junction refused");
var copy = new { path = "a.txt", target = "b.txt", overwrite = true };
var replaced = Confirm(await Plan("files_copy",copy));
Check(Read("b.txt") == "one", "overwrite");
Confirm(ws.Undo(replaced.Id).Id);
Check(Read("b.txt") == "two", "restore backup");
var stale = await Plan("files_move", copy);
Write("a.txt","new");
await Reject(() => Task.FromResult(Confirm(stale)), "file changed since preview");
var moved = Confirm(await Plan("files_rename", new { path = "a.txt", name = "d.txt" }));
Write("d.txt","changed");
await Reject(() => Task.FromResult(ws.Undo(moved.Id)), "protect edits on undo");
File.Move(FileAt("d.txt"), FileAt("a.txt"));
var preview = await Plan("files_batch",batch);
ws.AuthorizeRoot(null);
await Reject(() => Task.FromResult(Confirm(preview)), "root revoked");
ws.AuthorizeRoot(dir);
ws.AfterTransfer = _ => throw new IOException("synthetic");
var failed = await Plan("files_batch",batch);
await Reject(() => Task.FromResult(Confirm(failed)), "batch interruption");
ws.AfterTransfer = null;
Check(Read("a.txt") == "changed" && ws.History.Single(c => c.Id == failed).State == "rolledBack","reverse partial changes");
var interrupted = await Plan("files_batch",batch);
ws.AfterTransfer = _ => { Write("a.txt","other owner"); throw new IOException("synthetic conflict"); };
await Reject(() => Task.FromResult(Confirm(interrupted)), "collision on compensation");
ws.AfterTransfer = null;
Check(ws.History.Single(c => c.Id == interrupted).State=="uncertain" && Read("a.txt")=="other owner",
    "uncertainty preserves external changes");
await Reject(() => Call("schedule_create",sample),"block writes until reconciled");
File.Move(FileAt("a.txt"),FileAt("external.txt"));
Check(ws.Reconcile(interrupted).State=="rolledBack" && Read("a.txt")=="changed","reconcile after conflict removed");
var folder = Confirm(await Plan("files_mkdir", new {path="inside"}));
Write("inside/test.dat","abc");
await Reject(()=>Task.FromResult(ws.Undo(folder.Id)),"protect non-empty directory");
Check((await Call("files_search", new { extension = ".dat", minBytes=3,maxBytes=3 })).GetProperty("rows").GetArrayLength()==1,
    "recursive filters");
var move = Confirm(await Plan("files_batch",new { paths=batch.paths,action="move",directory="inside" }));
Confirm(ws.Undo(move.Id).Id);
Check(Read("a.txt")=="changed" && Read("b.txt")=="two","batch move and undo");
var stop = new CancellationTokenSource();
ws.AfterTransfer = _=>stop.Cancel();
var interruptedByUser = await Plan("files_batch",batch);
try { ws.Confirm(interruptedByUser,_=>true,stop.Token); throw new Exception("cancel ignored"); }
catch (OperationCanceledException) { Check(Read("a.txt")=="changed","cooperative cancellation compensation"); }
ws.AfterTransfer = null;
await Reject(()=>Task.Run(()=>ws.SetAccess("files_recycle",new(true,true,true))), "no automatic high risk writes");
ws.SetAccess("schedule_create",new(true,true,true));
Check((await Call("schedule_create",sample)).GetProperty("state").GetString()=="done","explicit low-risk UI automation");
var model = hub.Model();
var function = hub.Routes().Single(t=>t.Tool.Name=="schedule_create");
var generated = JsonSerializer.SerializeToElement(new { index=0,id="test",type="function",
    function=new { name=function.Alias,arguments=JsonSerializer.Serialize(sample) } });
var answer = await model.RespondAsync("function", DeepSeek.Normalize(generated));
var candidate = JsonSerializer.Deserialize<JsonElement>(answer.GetProperty("content").GetString()!).GetProperty("result");
Check(candidate.GetProperty("state").GetString()=="pending","model does not inherit UI automation");
ws.Cancel(candidate.GetProperty("id").GetString()!);
ws.SetAccess("schedule_create",new());
var pending = await Plan("schedule_create",sample);
if (args.Contains("--live"))
{
    ws.SetAccess("schedule_create",new(true,true));
    var response = await new DeepSeek(hub).AskAsync("调用工具创建 2032年1月1日09:00 至10:00 的演示安排，标题为演示。", _ => true);
    Check(response.TryGetProperty("result", out var plan) && plan.GetProperty("state").GetString() == "pending" &&
        plan.GetProperty("detail").GetString()!.Contains("2032-01-01T09:00"), "live DeepSeek -> function -> validated local preview");
    ws.Cancel(plan.GetProperty("id").GetString()!);
}
var themeFile = Path.Join(home, "local.orderly-theme");
void Theme(string extra) => File.WriteAllText(themeFile,
    "{\"api\":1,\"id\":\"user-local\",\"base\":\"harbor\",\"version\":\"1.0.0\",\"title\":\"Local\"" + extra + "}");
foreach(var extra in new[]{",\"api\":2",",\"entry\":\"x.js\"",",\"target\":\"../outside\"",",\"accent\":\"url()\""})
{
    Theme(extra);
    await Reject(()=>Task.Run(()=>ws.InstallTheme(themeFile,_=>throw new Exception("prompted before validation"))),"unsafe or incompatible theme rejected");
}
Theme("");
try { ws.InstallTheme(themeFile,_=>false);throw new Exception("denial ignored"); }
catch(OperationCanceledException){Check(ws.Appearance().Installed.Length==0,"theme denied before registration");}
ws.InstallTheme(themeFile,_=>true);
var hash = ws.Appearance().Installed.Single().Hash;
Theme(",\"program\":\"return { radius: 12 }\"");
ws.InstallTheme(themeFile,s=>s.Contains(hash)&&s.Contains("JavaScript"));
Check(ws.Appearance().Installed.Single().Hash!=hash && ws.Appearance(true).Installed.Length==0,"theme update reapproval and safe mode");
ws.ChangeTheme("user-local","disableTheme",_=>true);
Check(!ws.Appearance().Installed.Single().Enabled,"theme disabled");
ws.ChangeTheme("user-local","enableTheme",_=>true);
ws.ChangeTheme("user-local","removeTheme",_=>true);
Check(ws.Appearance().Installed.Length==0,"theme removed");
var fixture = Path.Combine(dist, "modules", "utility", "1.0");
if (Directory.Exists(fixture))
{
    string Bundle(bool native = false, bool broken = false, string? extra = null)
    {
        var path = Path.Join(home,Guid.NewGuid().ToString("N") + ".orderly");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        void Entry(string name,string value)
        {
            using var text = new StreamWriter(zip.CreateEntry(name).Open());
            text.Write(value);
        }
        Entry("package.json",JsonSerializer.Serialize(new {
            apiVersion=1, dataVersion=1, id=native?"utility":"demo", publisher="Example",
            version="1.0", kind=native?"native":"card", text=native?null:"Hello"
        }));
        if (native)
        {
            var definition = File.ReadAllText(Path.Combine(dist,"builtins","utility.json"));
            Entry("module.json",broken?definition.Replace("orderly-utility","incompatible"):definition);
            foreach (var file in Directory.GetFiles(fixture))
                zip.CreateEntryFromFile(file,"modules/utility/1.0/"+Path.GetFileName(file));
        }
        if (extra!=null) Entry(extra,"bad");
        return path;
    }
    foreach (var extra in new[] {"../escape","PACKAGE.json","bad.exe"})
        await Reject(()=>ws.InstallAsync(Bundle(extra:extra), _=>throw new Exception("Unexpected prompt")), "reject unsafe package");
    await ws.InstallAsync(Bundle(), _=>true);
    Check(ws.Packages.Single().Text=="Hello","declarative card");
    await ws.DisableAsync("demo",false);
    await ws.EnableAsync("demo",_=>true);
    await ws.DisableAsync("demo",true);
    Check(ws.Packages.Length==0,"reactivation and uninstall");
    var trusted = Bundle(true);
    try { await ws.InstallAsync(trusted, _=>false); throw new Exception("denial ignored"); }
    catch(OperationCanceledException) { Check(ws.Packages.Length==0,"native denied before launch"); }
    await ws.InstallAsync(trusted, s=>s.Contains("当前用户权限"));
    var first = hub.Routes().Single(t=>t.Tool.Name=="utility_sum");
    Check(!first.Builtin && !hub.Model().Describe("function").EnumerateArray().Any(t=>t.ToString().Contains(first.Alias)),
        "installed tools not delegated");
    await Reject(()=>ws.InstallAsync(Bundle(true,true),_=>true),"failed candidate");
    Check((await Call("utility_sum",new { left=17,right=25 })).GetProperty("sum").GetInt32()==42,
        "failed upgrade retains previous MCP worker");
    await ws.InstallAsync(trusted, _=>true);
    Check(hub.Routes().Single(t=>t.Tool.Name=="utility_sum").Version!=first.Version, "hot replacement renews generation");
    await ws.DisableAsync("utility",true);
    Check(hub.Routes().All(r=>r.Source!="pkg.utility"),"revoke package routes");
}
await hub.DisposeAsync();
using var child = Process.Start(new ProcessStartInfo(Environment.ProcessPath!) { ArgumentList = { dist, "--crash", home } })!;
await child.WaitForExitAsync();
Check(child.ExitCode == 73,"hard exit between rename and checkpoint");
using (var reopened = Open()) {
Check(reopened.History.Single(c => c.Id == pending).State == "expired" && Read("a.txt") == "changed" &&
    Read("b.txt") == "two" && reopened.History.All(c => c.State != "uncertain"),"restart recovery and stale confirmation");
}
var updated = Path.Join(home,"upgrade");
Directory.CreateDirectory(Path.Join(updated, "workers"));
foreach (var file in Directory.GetFiles(Path.Join(dist,"workers")))
    File.Copy(file, Path.Join(updated,"workers",Path.GetFileName(file)));
var layouts = Directory.CreateDirectory(Path.Join(updated,"features")).FullName;
File.Copy(Path.Join(dist,"features","schedule.dll"),Path.Join(layouts,"schedule.dll"));
var schema = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Join(dist,"features","calendar.json")))!;
schema["dataVersion"] = 2;
schema["fields"]!["extra"] = "可选字段";
File.WriteAllText(Path.Join(layouts,"updated.json"),schema.ToJsonString());
await using (var newer = new ToolHub { Workspace=new(data, updated) })
{
    var route = newer.Routes().Single(t=>t.Tool.Name=="schedule_list");
    var rows = (await newer.ExecuteAsync(route.Source,route.Tool.Name,route.Version,JsonSerializer.SerializeToElement(new {}))).Result;
    Check(rows.GetArrayLength()==2 && rows[0].GetProperty("data").GetProperty("extra").GetString()=="","additive data migration");
}
await Reject(()=>Task.Run(()=>{using var older=Open();}),"old layout cannot silently downgrade");

await ReleaseCases.Run(home);

static class TestLinks
{
    [System.Runtime.InteropServices.DllImport("kernel32.dll", ExactSpelling=true, CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
    internal static extern bool CreateHardLinkW(string alias, string source, nint security);
}
