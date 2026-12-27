using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Orderly.Runtime;

public sealed record Installed(string Id, string Publisher, string Version, string Kind, string Hash,
    string Source, string? Text, string? Generation = null);
sealed record Manifest(int ApiVersion, string Id, string Publisher, string Version, string Kind, int DataVersion,
    string? Text = null, string[]? Requires = null);

public sealed partial class Workspace
{
    readonly Dictionary<string, (Installed Entry, ModuleRuntime? Runtime)> loaded = [];
    readonly SemaphoreSlim installing = new(1, 1);
    readonly string packageHome;
    static readonly JsonSerializerOptions Strict = new(JsonSerializerDefaults.Web) {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, AllowDuplicateProperties = false,
        PropertyNameCaseInsensitive = false
    };

    public Installed[] Packages
    {
        get
        {
            lock (gate) return store.All<Installed>("packages").Where(p => p.Kind != "removed")
                .Select(p => loaded.TryGetValue(p.Id, out var current) ? current.Entry : p).ToArray();
        }
    }
    internal Route[] PackageRoutes()
    {
        lock (gate) return loaded.Values.Where(x => x.Runtime != null).SelectMany(x =>
            x.Runtime!.Snapshot().Tools.Select(t => new Route("pkg." + x.Entry.Id, x.Entry.Generation!,
                ToolHub.Alias("pkg." + x.Entry.Id, t.Name), t, true, false))).ToArray();
    }
    internal Task<Response> PackageRead(Route route, JsonElement args, CancellationToken ct)
    {
        lock (gate)
        {
            if (!loaded.TryGetValue(route.Source[4..], out var slot) || slot.Entry.Generation != route.Version)
                throw Error("模块已停止或升级。");
            return slot.Runtime!.InvokeAsync(route.Tool.Name, args, ct, slot.Runtime.Current!.Generation);
        }
    }

    static Dictionary<string,byte[]> ReadArchive(byte[] bytes)
    {
        using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        Dictionary<string,byte[]> files = new(Names);
        long total = 0;
        if (zip.Entries.Count > 256) throw Error("包内文件过多。");
        foreach (var entry in zip.Entries)
        {
            var name = entry.FullName;
            if (name.Length > 180 || name.Contains('\\') || name.Split('/').Any(s => !SafePart(s)) ||
                ((entry.ExternalAttributes >> 16) & 0xf000) is not (0 or 0x8000) ||
                (entry.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0 || files.ContainsKey(name) ||
                entry.Length > 33554432 || (total += entry.Length) > 67108864) throw Error("包路径、链接、大小或重复项不合法。");
            using var stream = entry.Open();
            var payload = new byte[(int)entry.Length];
            stream.ReadExactly(payload);
            if (stream.ReadByte() != -1) throw Error("解包长度异常。");
            files.Add(name, payload);
        }
        return files;
    }

    public async Task InstallAsync(string path, Func<string,bool> approve, string? expectedHash = null)
    {
        await installing.WaitAsync();
        try
        {
            using var input = File.OpenRead(path);
            if (input.Length > 33554432) throw Error("包大小上限为 32 MiB。");
            var bytes = new byte[(int)input.Length];
            input.ReadExactly(bytes);
            var hash = Convert.ToHexString(SHA256.HashData(bytes));
            if (expectedHash != null && hash != expectedHash) throw Error("安装包已被修改。");
            var files = ReadArchive(bytes);
            var spec = JsonSerializer.Deserialize<Manifest>(files["package.json"], Strict)!;
            if (spec.ApiVersion != 1 || spec.DataVersion != 1 || spec.Requires is { Length: > 0 } ||
                !Regex.IsMatch(spec.Id, @"\A[a-z][a-z0-9-]{0,47}\z") ||
                !Regex.IsMatch(spec.Version, @"\A[0-9]{1,6}\.[0-9]{1,6}\z") ||
                !Regex.IsMatch(spec.Publisher, @"\A[\p{L}\p{N} ._-]{1,64}\z") || string.IsNullOrWhiteSpace(spec.Publisher))
                throw Error("包身份、依赖、接口或数据版本不受支持。");
            var id = spec.Id;
            var previous = Packages.SingleOrDefault(p => p.Id == id);
            if (expectedHash != null && previous?.Hash != expectedHash) throw Error("安装版本已变化。");
            var source = expectedHash == null ? Path.GetFullPath(path) : previous!.Source;
            var prefix = $"modules/{id}/{spec.Version}/";
            ModuleDefinition? definition = null;
            string permission;
            if (spec.Kind == "card")
            {
                if (files.Count != 1 || spec.Text is not { Length: > 0 and <= 1024 } ||
                    Regex.IsMatch(spec.Text, @"[<>]|://|[\p{Cf}\p{Cc}]")) throw Error("受限卡片只允许纯文本。");
                permission = "受限卡片 · 纯文本，无脚本和工具权限";
            }
            else if (spec.Kind == "native")
            {
                definition = ModuleDefinition.Parse(files["module.json"]);
                if (definition.Id != id || !definition.Editions.SequenceEqual(new[] { spec.Version }) ||
                    !files.ContainsKey(prefix + definition.Executable) || files.Keys.Any(k =>
                    k is not ("module.json" or "package.json") && !k.StartsWith(prefix, StringComparison.Ordinal)))
                    throw Error("入口或模块身份不匹配。");
                permission = $"以当前用户权限运行 {definition.Executable}。无沙箱，可自行访问文件、网络和进程。仅运行可信来源。\n工具  " +
                    string.Join("、", new[] { definition.Tool }.Concat(definition.AdditionalTools ?? []));
            }
            else throw Error("未知安装类别。");
            if (!approve($"{permission}\n\n{id}  {spec.Version}  {spec.Publisher}（自述，未验签）\n{source}\nSHA-256  {hash}\n" +
                (previous == null ? "" : $"\n原版本 {previous.Version}  {previous.Publisher}  {previous.Kind}\n{previous.Source}\n{previous.Hash}")))
                throw new OperationCanceledException();
            var entry = new Installed(id, spec.Publisher, spec.Version, spec.Kind, hash, source,
                definition == null ? spec.Text : null);
            var generation = Id();
            var folder = Path.Join(packageHome, hash, generation);
            Directory.CreateDirectory(folder);
            var archive = Path.Join(folder, "bundle.orderly");
            using (var saved = new FileStream(archive, FileMode.CreateNew)) saved.Write(bytes);
            ModuleRuntime? candidate = null, retired = null;
            try
            {
                if (definition != null)
                {
                    foreach (var (name, payload) in files)
                    {
                        var file = Path.Combine(folder, name);
                        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                        using var output = new FileStream(file, FileMode.CreateNew);
                        output.Write(payload);
                    }
                    candidate = new ModuleRuntime(folder, definition);
                    await candidate.SwitchAsync(new(spec.Version));
                }
                lock (gate)
                {
                    store.Transaction(() => {
                        store.Put("packages", id, entry);
                        store.Put("archives", id, archive);
                    });
                    retired = loaded.GetValueOrDefault(id).Runtime;
                    loaded[id] = (entry with { Generation = generation }, candidate);
                    candidate = null;
                }
            }
            finally { if (candidate != null) await candidate.DisposeAsync(); }
            if (retired != null) await retired.DisposeAsync();
        }
        finally { installing.Release(); }
    }

    public Task EnableAsync(string id, Func<string,bool> approve)
    {
        string path, hash;
        lock (gate)
        {
            path = store.Get<string>("archives", id) ?? throw Error("未安装。");
            hash = Packages.Single(p => p.Id == id).Hash;
        }
        return InstallAsync(path, approve, hash);
    }
    public async Task DisableAsync(string id, bool uninstall)
    {
        await installing.WaitAsync();
        try
        {
            ModuleRuntime? old;
            lock (gate)
            {
                var p = Packages.Single(x => x.Id == id);
                if (uninstall) store.Put("packages", id, p with { Kind = "removed", Generation = null });
                loaded.Remove(id, out var slot);
                old = slot.Runtime;
            }
            if (old != null) await old.DisposeAsync();
        }
        finally { installing.Release(); }
    }
    public async ValueTask DisposeAsync()
    {
        await installing.WaitAsync();
        try
        {
            foreach (var slot in loaded.Values)
                if (slot.Runtime != null) await slot.Runtime.DisposeAsync();
            lock (gate)
            {
                if (disposed) return;
                disposed = true;
                rootChange.Cancel();
                loaded.Clear();
            }
            await Task.Run(TrimBackends);
            lock (gate) { rootChange.Dispose(); reading.Dispose(); store.Dispose(); }
        }
        finally { installing.Release(); }
    }
}
