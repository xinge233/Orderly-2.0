using System.Text.Json;

namespace Orderly.Runtime;

sealed record FileItem(string Path, bool Folder, long Size, DateTime Modified, string? Hash);

public sealed partial class Workspace
{
    object Browse(string op, JsonElement args, CancellationToken ct)
    {
        var path = Relative(Text(args, "path"), true);
        var start = ResolvePath(path);
        if (op == "info") return Scan(path, ct) ?? throw Error("文件不存在。");
        var query = Text(args, "query");
        var extension = Text(args,"extension").TrimStart('.');
        var min = args.TryGetProperty("minBytes", out var lo) ? lo.GetInt64() : 0;
        var max = args.TryGetProperty("maxBytes", out var hi) ? hi.GetInt64() : long.MaxValue;
        var queue = new Queue<string>();
        queue.Enqueue(start);
        List<FileItem> rows = [];
        int seen = 0, skipped = 0;
        while (queue.TryDequeue(out var dir))
        {
            ResolvePath(Path.GetRelativePath(root!, dir) is "." ? "" : Path.GetRelativePath(root!, dir));
            foreach (var full in Directory.EnumerateFileSystemEntries(dir))
            {
                ct.ThrowIfCancellationRequested();
                if (++seen > 5000) throw Error("超过 5000 项，请缩小搜索范围。");
                if (Names.Equals(Path.GetFileName(full), Vault)) continue;
                var relative = Path.GetRelativePath(root!, full);
                try
                {
                    ResolvePath(Relative(relative));
                    var folder = Directory.Exists(full);
                    if (folder && op != "list") { queue.Enqueue(full); continue; }
                    var size = folder ? 0 : new FileInfo(full).Length;
                    if (size < min || size > max || !Path.GetFileName(full).Contains(query, StringComparison.OrdinalIgnoreCase) ||
                        extension != "" && !Names.Equals(Path.GetExtension(full), "." + extension)) continue;
                    rows.Add(new(relative, folder, size, File.GetLastWriteTime(full), null));
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or InvalidDataException) { skipped++; }
            }
        }
        if (op == "duplicates")
            rows = rows.GroupBy(r => r.Size).Where(g => g.Count() > 1).SelectMany(g => g)
                .Select(r => r with { Hash = Scan(r.Path, ct)?.Hash }).GroupBy(r => r.Hash)
                .Where(g => g.Key != null && g.Count() > 1).SelectMany(g => g).ToList();
        else rows = rows.OrderByDescending(r => r.Folder).ThenBy(r => r.Path, Names).ToList();
        return new { rows, skipped };
    }

    static string Recovery(string id, int index) => Path.Join(Vault, $"{id}-{index}");
    object Files(Change item, string op, JsonElement args, CancellationToken ct)
    {
        if (op is "list" or "search" or "info" or "duplicates") return Browse(op, args, ct);
        ResolvePath("");
        var batch = op == "batch";
        var action = batch ? Text(args, "action") : op;
        string[] paths = batch ? args.GetProperty("paths").EnumerateArray().Select(s => s.GetString()!).ToArray()
            : [Text(args, "path")];
        var overwrite = args.TryGetProperty("overwrite", out var flag) && flag.GetBoolean();
        List<Step> steps = [];
        List<string> details = [root!];
        HashSet<string> used = new(Names);
        foreach (var value in paths)
        {
            var path = Relative(value);
            if (!used.Add(path)) throw Error("同一对象不能重复操作。");
            var stamp = Scan(path, ct);
            if (action == "mkdir")
            {
                if (stamp != null) throw Error("目录已存在。");
                steps.Add(new("mkdir", "", path, null));
                details.Add("创建目录  " + path);
                break;
            }
            if (stamp == null || stamp.Folder) throw Error("请选择现有普通文件。");
            if (action == "recycle")
            {
                steps.Add(new("move", path, Recovery(item.Id, steps.Count), stamp));
                details.Add("移入回收区  " + path);
                continue;
            }
            var name = Text(args, "name");
            if (action == "rename" && !SafePart(name)) throw Error("文件名无效。");
            var target = Relative(batch
                ? Path.Join(Relative(Text(args, "directory"), true), Path.GetFileName(path))
                : action == "rename" ? Path.Join(Path.GetDirectoryName(path), name) : Text(args, "target"));
            if (!used.Add(target)) throw Error("目标与其他操作冲突。");
            var dest = Scan(target, ct);
            if (dest != null)
            {
                if (!overwrite || dest.Folder) throw Error("目标已存在，请更改目标或明确选择保留备份并覆盖。");
                steps.Add(new("move", target, Recovery(item.Id, steps.Count), dest));
                details.Add("先备份已有文件  " + target);
            }
            steps.Add(new(action == "copy" ? "copy" : "move", path, target, stamp));
            details.Add($"{(action == "copy" ? "复制" : "移动")}  {path} → {target}");
        }
        return new Plan(item with { Detail = string.Join('\n', details) }, root, null, null, steps.ToArray(), identity);
    }
}
