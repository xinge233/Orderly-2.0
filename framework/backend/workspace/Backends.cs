using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Orderly.Runtime;

public sealed record BackendPackage(int ApiVersion, string Id, string Version, string Publisher,
    string Contract, int DataVersion, string Sha256);
public sealed record BackendState(string Id, string Version, string Publisher, string Contract, string Sha256,
    bool Builtin, string Generation, int? Pid, string? Warning);

public sealed partial class Workspace
{
    sealed class Slot(BackendPackage original, string path)
    {
        public readonly BackendPackage Original = original;
        public readonly string OriginalPath = path;
        public BackendPackage Current = original;
        public string Path = path;
        public string Generation = Id();
        public string? Warning;
        public PolicyProcess? Process;
    }

    readonly Dictionary<string, Slot> slots = [];
    readonly string distributionRoot, backendHome;
    readonly bool recoveryMode;
    bool disposed;
    public BackendState[] Backends
    {
        get
        {
            lock (gate) return slots.Values.Select(s => new BackendState(s.Current.Id, s.Current.Version, s.Current.Publisher,
                s.Original.Contract, s.Current.Sha256, s.Path == s.OriginalPath, s.Generation, s.Process?.Pid, s.Warning)).ToArray();
        }
    }

    static string Digest(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
    string Location(BackendPackage package) => Path.Combine(backendHome, package.Sha256 + ".dll");
    static void CheckPackage(BackendPackage package, BackendPackage original)
    {
        if (package.Id != original.Id || package.ApiVersion != 1 || package.Contract != original.Contract ||
            package.DataVersion != original.DataVersion || !Regex.IsMatch(package.Sha256, @"\A[0-9A-F]{64}\z") ||
            !Regex.IsMatch(package.Version, @"\A\d{1,6}\.\d{1,6}(\.\d{1,6})?\z") ||
            !Regex.IsMatch(package.Publisher, @"\A[\p{L}\p{N} ._-]{1,64}\z") || string.IsNullOrWhiteSpace(package.Publisher))
            throw Error("执行器身份、摘要、接口或数据版本不匹配。数据迁移需备份后单独处理。");
    }

    void AddBackend(Feature feature, string contract, string path)
    {
        if (feature.ToolApi != 1 || !feature.Actions.Any(a => a.Op == "list")) throw Error("无兼容的只读探针。");
        var original = new BackendPackage(1, feature.Id, feature.Edition, "归序", contract, feature.DataVersion,
            Digest(File.ReadAllBytes(path)));
        var slot = slots[feature.Id] = new(original, path);
        var saved = store.Get<BackendPackage>("backends", feature.Id);
        if (saved == null || recoveryMode) return;
        try
        {
            CheckPackage(saved, original);
            if (Digest(File.ReadAllBytes(Location(saved))) != saved.Sha256) throw Error("执行器已损坏。");
            slot.Current = saved;
            slot.Path = Location(saved);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            slot.Warning = "上次导入的后端已失效，已回退随附版本。";
            store.Transaction(() => {
                store.Put<BackendPackage?>("backends", feature.Id, null);
                ResetGrants(feature, original.Contract);
            });
        }
    }

    void ResetGrants(Feature feature, string contract)
    {
        foreach (var name in feature.Actions.Select(a => feature.Id + "_" + a.Op))
        {
            var key = contract + name;
            store.Put("access", key, new Access(store.Get<Access>("access", key)?.Enabled ?? true));
        }
    }

    public async Task ReplaceBackendAsync(string id, string? archive, Func<string,bool> approve, CancellationToken ct = default)
    {
        await installing.WaitAsync(ct);
        try
        {
            if (recoveryMode || !slots.TryGetValue(id, out var slot)) throw Error("不能替换该执行器。");
            var next = slot.Original;
            var path = slot.OriginalPath;
            byte[]? binary = null;
            var source = path;
            if (archive != null)
            {
                source = Path.GetFullPath(archive);
                if (!source.EndsWith(".orderly-backend", StringComparison.OrdinalIgnoreCase) ||
                    source.StartsWith('\\') || new DriveInfo(source).DriveType != DriveType.Fixed)
                    throw Error("请选择本地磁盘上的后端包。");
                using var stream = File.OpenRead(source);
                if (stream.Length > 33554432) throw Error("后端包过大。");
                var bytes = new byte[(int)stream.Length];
                stream.ReadExactly(bytes);
                var files = ReadArchive(bytes);
                if (files.Count != 2 || !files.TryGetValue("backend.json", out var manifest) ||
                    !files.TryGetValue("policy.dll", out binary)) throw Error("后端包内容不合法。");
                next = JsonSerializer.Deserialize<BackendPackage>(manifest, Strict) ?? throw Error("清单为空。");
                CheckPackage(next, slot.Original);
                if (Digest(binary) != next.Sha256) throw Error("执行器摘要不一致。");
                path = Location(next);
                source += "\n包 SHA-256  " + Digest(bytes);
            }
            if (!approve($"将以当前用户权限运行本机代码，未沙箱隔离。请通过可信渠道核对来源及摘要。\n" +
                $"{id}  {slot.Current.Version} → {next.Version}\n发布者（自述，未验签）  {next.Publisher}\n{source}\n" +
                $"DLL SHA-256  {next.Sha256}\n\n未执行的预览将失效，模型授权和自动执行将关闭。"))
                throw new OperationCanceledException();
            await Task.Run(() => {
                if (binary != null)
                {
                    Directory.CreateDirectory(backendHome);
                    var temp = Path.Combine(backendHome, Id() + ".tmp");
                    try { File.WriteAllBytes(temp, binary); File.Move(temp, path, true); }
                    finally { File.Delete(temp); }
                }
                PolicyProcess? candidate = PolicyProcess.Start(distributionRoot, features[id], path, next.Sha256, ct);
                PolicyProcess? old = null;
                try
                {
                    lock (slot)
                    lock (gate)
                    {
                        ct.ThrowIfCancellationRequested();
                        ObjectDisposedException.ThrowIf(disposed, this);
                        store.Transaction(() => {
                            Expire(c => c.Source == id);
                            ResetGrants(features[id], next.Contract);
                            store.Put("backends", id, archive == null ? null : next);
                        });
                        old = slot.Process;
                        slot.Process = candidate;
                        candidate = null;
                        slot.Path = path;
                        slot.Current = next;
                        slot.Warning = null;
                        slot.Generation = Id();
                        foreach (var cap in capabilities.Values.Where(c => c.Source == id).ToArray())
                            capabilities[cap.Tool.Name] = cap with { Version = slot.Generation, Access = new(cap.Access.Enabled) };
                    }
                }
                finally { candidate?.Dispose(); old?.Dispose(); }
            }, ct);
        }
        finally { installing.Release(); }
    }

    public void TrimBackends()
    {
        foreach (var slot in slots.Values)
            lock (slot)
            {
                PolicyProcess? process;
                lock (gate) process = Interlocked.Exchange(ref slot.Process, null);
                process?.Dispose();
            }
    }
}
