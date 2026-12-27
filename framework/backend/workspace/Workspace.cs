using Orderly.Contracts;
using ModelContextProtocol.Protocol;
using System.Text.Json;
using System.Text.Encodings.Web;

namespace Orderly.Runtime;

public sealed record ActionSpec(string Op, string Description, string[] Parameters);
public sealed record Feature(string Id, string Label, string Kind, int DataVersion, ActionSpec[] Actions,
    Dictionary<string, string>? Fields, int ToolApi = 1, string Edition = "2.0");
public sealed record Access(bool Enabled = true, bool Model = false, bool Automatic = false);
public sealed record Capability(string Source, string Op, string Version, ToolContract Tool, int Risk, Access Access);
public sealed record Change(string Id, string Source, string Tool, string Version, string Caller, DateTimeOffset At,
    string State, string Detail, string? InverseOf = null);
sealed record Plan(Change Summary, string? Root, Row? Before, Row? After, Step[] Steps, string? RootIdentity = null);

public sealed partial class Workspace : IDisposable, IAsyncDisposable
{
    static readonly JsonSerializerOptions Display = new(JsonSerializerDefaults.Web) { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    readonly object gate = new();
    readonly Store store;
    readonly Dictionary<string, Feature> features = [];
    readonly Dictionary<string, Capability> capabilities = [];
    readonly string[] protectedPaths;
    string? root, identity;
    readonly HashSet<string> confirming = [];
    readonly HashSet<string> interrupted = [];
    public sealed record Contribution(string Id, bool QuickEntry, bool LocalCreate, bool PairedCreate, string? Noun);
    public Feature? EntryTarget { get; }
    public string? LocalCreate { get; }
    public string? PairedCreate { get; }
    internal string? PairedNoun { get; }
    public Feature[] Features => features.Values.ToArray();
    public string? Root { get { lock (gate) return root; } }
    public Capability[] Tools { get { lock (gate) return capabilities.Values.ToArray(); } }
    public Change[] History
    {
        get
        {
            lock (gate)
            {
                var now = DateTimeOffset.UtcNow;
                return store.All<Change>("history").OrderByDescending(c => c.At).Select(c =>
                    c.State == "pending" && now - c.At > TimeSpan.FromMinutes(5) ? Save(c, "expired") : c).ToArray();
            }
        }
    }
    public bool Owns(string source) => features.ContainsKey(source);
    static string Id() => Guid.NewGuid().ToString("N");
    static InvalidDataException Error(string message) => new(message);

    public Workspace(string home, string distribution, bool safeMode = false)
    {
        distributionRoot = Path.GetFullPath(distribution);
        backendHome = Path.Combine(home, "backends");
        recoveryMode = safeMode;
        packageHome = Path.Combine(home, "packages");
        protectedPaths = Protected(home, distribution);
        store = new(home);
        try
        {
            root = store.Get<string>("access", "root");
            identity = store.Get<string>("access", "identity");
            var path = Path.Combine(distribution, "features");
            if (Directory.Exists(path))
                foreach (var file in Directory.GetFiles(path, "*.json").Order())
                {
                    var bytes = File.ReadAllBytes(file);
                    var feature = JsonSerializer.Deserialize<Feature>(bytes, JsonSerializerOptions.Web)!;
                    if (feature.Id is null || !System.Text.RegularExpressions.Regex.IsMatch(feature.Id, @"\A[a-z][a-z0-9-]{0,47}\z"))
                        throw Error("无效的内置资源标识。");
                    var contract = Digest(bytes);
                    AddBackend(feature, contract, Path.Combine(path, feature.Id + ".dll"));
                    Register(feature, contract);
                }
            // Only the application distribution may contribute host roles.
            foreach (var feature in Features)
            {
                var role = Path.Combine(path, feature.Id + ".roles");
                if (!File.Exists(role)) continue;
                var spec = JsonSerializer.Deserialize<Contribution>(File.ReadAllBytes(role), Strict)!;
                if (spec.Id != feature.Id) throw Error("入口来源不符。");
                if (spec.QuickEntry) EntryTarget = EntryTarget == null ? feature : throw Error("快捷入口冲突。");
                if (!spec.LocalCreate && !spec.PairedCreate) continue;
                var name = feature.Id + "_create";
                if (feature.Kind != "interval" || !capabilities.TryGetValue(name, out var cap) || cap.Risk != 1 ||
                    feature.Fields == null || !feature.Fields.Keys.ToHashSet().SetEquals(
                        feature.Actions.Single(a => a.Op == "create").Parameters.Select(k => k.TrimEnd('?'))))
                    throw Error("新建入口契约无效。");
                if (spec.LocalCreate) LocalCreate = LocalCreate == null ? name : throw Error("规则入口冲突。");
                if (spec.PairedCreate)
                {
                    PairedCreate = PairedCreate == null ? name : throw Error("配对入口冲突。");
                    PairedNoun = spec.Noun ?? feature.Label;
                }
            }
            foreach (var item in History)
            {
                if (item.State == "pending") Save(item, "expired");
                if (item.State is "executing" or "uncertain") interrupted.Add(item.Id);
            }
            foreach (var id in interrupted.ToArray()) Reconcile(id);
        }
        catch { Dispose(); throw; }
    }

    void Register(Feature feature, string version)
    {
        if (feature.DataVersion < 1 || feature.Kind is not ("interval" or "filesystem"))
            throw Error("不支持的数据版本或类型。");
        features.Add(feature.Id, feature);
        Migrate(feature);
        foreach (var action in feature.Actions)
        {
            var risk = action.Op switch
            {
                "list" or "get" or "conflicts" or "search" or "info" or "duplicates" => 0,
                "create" or "mkdir" => 1,
                "edit" or "reschedule" or "rename" or "copy" or "move" => 2,
                "delete" or "recycle" or "batch" => 3,
                _ => throw Error("不支持的操作。")
            };
            var name = feature.Id + "_" + action.Op;
            var keys = action.Parameters.Select(k => k.TrimEnd('?')).ToArray();
            var schema = JsonSerializer.SerializeToElement(new {
                type = "object", additionalProperties = false,
                required = action.Parameters.Where(k => !k.EndsWith('?')).ToArray(),
                properties = keys.ToDictionary(k => k, k => (object)(k switch {
                    "paths" => new { type = "array", minItems = 1, maxItems = 32, items = new { type = "string", maxLength = 240 } },
                    "overwrite" => new { type = "boolean" },
                    "revision" or "minBytes" or "maxBytes" => new { type = "integer", minimum = 0 },
                    "action" => new { type = "string", @enum = new[] { "copy", "move", "recycle" } },
                    _ => new { type = "string", maxLength = k == "notes" ? 1024 : 240 }
                }))
            });
            var tool = new ToolContract(name, action.Description, schema, null, risk == 0);
            tool.Check();
            capabilities.Add(name, new(feature.Id, action.Op, slots[feature.Id].Generation, tool, risk,
                store.Get<Access>("access", version + name) ?? new()));
        }
    }

    public void SetAccess(string name, Access access)
    {
        lock (gate)
        {
            var cap = capabilities[name];
            if (access.Automatic && cap.Risk != 1) throw Error("仅低风险新增可免确认。");
            store.Transaction(() => {
                store.Put("access", slots[cap.Source].Original.Contract + name, access);
                Expire(c => c.Tool == name);
            });
            capabilities[name] = cap with { Access = access };
        }
    }

    void Expire(Func<Change,bool> match)
    {
        foreach (var item in History.Where(c => c.State == "pending" && match(c))) Save(item, "expired");
    }

    internal CallToolResult Invoke(Route route, CallToolRequestParams request, string caller, CancellationToken ct)
    {
        var slot = slots[route.Source];
        var args = JsonSerializer.SerializeToElement(request.Arguments);
        Capability Authorized()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            ct.ThrowIfCancellationRequested();
            var current = capabilities[request.Name];
            if (!current.Access.Enabled || current.Version != route.Version || current.Source != route.Source ||
                caller.StartsWith("模型") && !current.Access.Model) throw new UnauthorizedAccessException("工具未授权或已更新。");
            return current;
        }

        object result;
        lock (slot)
        {
            Capability cap;
            List<Row>? records;
            lock (gate)
            {
                cap = Authorized();
                records = features[cap.Source].Kind == "interval" ? store.All<Row>(cap.Source) : null;
            }
            if (slot.Process?.Pid == null)
            {
                PolicyProcess? failed;
                lock (gate) failed = Interlocked.Exchange(ref slot.Process, null);
                failed?.Dispose();
                var worker = PolicyProcess.Start(distributionRoot, features[cap.Source], slot.Path, slot.Current.Sha256, ct);
                lock (gate) slot.Process = worker;
            }
            var change = new Change(Id(), cap.Source, cap.Tool.Name, slot.Original.Contract, caller, DateTimeOffset.UtcNow, "pending", "");
            CancellationToken rootToken = default;
            if (records != null)
                result = Records(slot.Process, change, cap, args, records, ct);
            else
            {
                lock (gate)
                {
                    Authorized();
                    rootToken = rootChange.Token;
                    reading.EnterReadLock();
                }
                try
                {
                    using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, rootToken);
                    result = Files(slot.Process, change, cap.Op, args, linked.Token);
                }
                finally { reading.ExitReadLock(); }
            }
            lock (gate)
            {
                rootToken.ThrowIfCancellationRequested();
                if (Authorized() != cap) throw Error("授权已变更。");
                if (result is Plan plan)
                {
                    if (cap.Risk == 0) throw Error("只读操作不能提交提案。");
                    Prepare(plan);
                    result = cap.Access.Automatic && caller == "界面" ? Apply(plan.Summary.Id, ct) : plan.Summary;
                }
            }
        }
        var data = JsonSerializer.SerializeToElement(new { result }, Display);
        return new CallToolResult { StructuredContent = data, Content = [new TextContentBlock { Text = data.GetRawText() }] };
    }

    static string Text(JsonElement args, string key) => args.TryGetProperty(key, out var value) ? value.GetString()!.Trim() : "";
    void Prepare(Plan plan)
    {
        if (interrupted.Count != 0) throw Error("发现未核对的操作，请先检查恢复记录。");
        store.Transaction(() => {
            store.Put("plans", plan.Summary.Id, plan);
            Save(plan.Summary, "pending");
        });
    }
    Change Save(Change item, string state)
    {
        var updated = item with { State = state };
        store.Put("history", item.Id, updated);
        return updated;
    }
    Change Current(string id) => store.Get<Change>("history", id) ?? throw Error("操作不存在。");
    Plan Snapshot(string id) => store.Get<Plan>("plans", id) ?? throw Error("快照不存在。");
    Change Pending(string id)
    {
        var item = Current(id);
        if (item.State != "pending") throw Error("操作已处理或已失效，请重新生成预览。");
        if (DateTimeOffset.UtcNow - item.At > TimeSpan.FromMinutes(5) ||
            !capabilities.TryGetValue(item.Tool, out var cap) || !cap.Access.Enabled || slots[cap.Source].Original.Contract != item.Version)
        {
            Save(item, "expired");
            throw Error("确认已过期或授权已变化。");
        }
        return item;
    }

    public Change Undo(string id)
    {
        lock (gate)
        {
            var old = Current(id);
            var plan = Snapshot(id);
            if (old.State != "done" || old.InverseOf != null || !capabilities.TryGetValue(old.Tool, out var cap) ||
                !cap.Access.Enabled || old.Version != slots[cap.Source].Original.Contract) throw Error("无法撤销该版本的操作。");
            var item = old with { Id = Id(), At = DateTimeOffset.UtcNow, State = "pending", Caller = "界面",
                Detail = "撤销以下操作，恢复原状\n" + old.Detail, InverseOf = id };
            var reverse = new Plan(item, plan.Root, plan.After,
                plan.After == null ? null : new(plan.After.Key, plan.After.Revision + 1, plan.Before?.Data),
                Reverse(plan.Steps, item.Id), plan.RootIdentity);
            Validate(reverse);
            Prepare(reverse);
            return item;
        }
    }

    public Change Cancel(string id) { lock (gate) return Save(Pending(id), "cancelled"); }

    public Change Confirm(string id, Func<Change,bool> approve, CancellationToken ct = default)
    {
        Change item;
        lock (gate)
        {
            item = Pending(id);
            if (item.Caller == "本机桥接") throw Error("此请求只能在对应的本机配对窗口批准。");
            if (!confirming.Add(id)) throw Error("已在确认中。");
        }
        try
        {
            var yes = approve(item);
            lock (gate) return yes ? Apply(id, ct) : Cancel(id);
        }
        finally { lock (gate) confirming.Remove(id); }
    }

    void Validate(Plan plan)
    {
        if (plan.Summary.InverseOf is string prior && Current(prior).State != "done") throw Error("原操作已撤销。");
        if (plan.After is Row row)
        {
            if (store.Get<Row>(plan.Summary.Source, row.Key)?.Revision != plan.Before?.Revision)
                throw Error("记录已发生变化，不能覆盖。");
        }
        else CheckFiles(plan);
    }

    Change Apply(string id, CancellationToken ct)
    {
        var item = Pending(id);
        var plan = Snapshot(id);
        if (interrupted.Count > 0) throw Error("请先核对中断操作。");
        try { Validate(plan); ct.ThrowIfCancellationRequested(); }
        catch { Save(item, ct.IsCancellationRequested ? "cancelled" : "conflict"); throw; }
        if (plan.After is Row row)
        {
            store.Transaction(() => { store.Put(item.Source, row.Key, row); Finish(item); });
        }
        else RunSteps(plan, ct);
        return Current(id);
    }
    void Finish(Change item)
    {
        Save(item, "done");
        if (item.InverseOf is string original) Save(Current(original), "undone");
        if (externalStaged.Remove(item.Id, out var receipt))
            store.Put("external-writes", receipt.RequestId, receipt);
    }
    public void Dispose() => DisposeAsync().AsTask().GetAwaiter().GetResult();
}
