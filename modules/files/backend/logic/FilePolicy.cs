using System.Text.Json;
using Orderly.Contracts;
using static Orderly.Contracts.Input;

namespace Orderly.Logic;

public sealed class FilePolicy : IFiles
{
    public string Id => "files";
    public int ApiVersion => 1;
    public string[] Operations => ["list","search","info","duplicates","mkdir","rename","move","copy","recycle","batch"];
    static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;

    public FileIntent Propose(string op, JsonElement args)
    {
        var batch = op == "batch";
        var action = batch ? Text(args, "action") : op;
        string[] paths = batch ? args.GetProperty("paths").EnumerateArray().Select(s => s.GetString()!).ToArray()
            : [Text(args, "path")];
        var overwrite = args.TryGetProperty("overwrite", out var flag) && flag.GetBoolean();
        return new(action, paths, Text(args,"target"), batch ? Text(args,"directory") : null, Text(args,"name"), overwrite);
    }

    public List<FileItem> Filter(string op, JsonElement args, List<FileItem> rows, Func<string,string?> digest)
    {
        var query = Text(args, "query");
        var extension = Text(args,"extension").TrimStart('.');
        var min = args.TryGetProperty("minBytes", out var lo) ? lo.GetInt64() : 0;
        var max = args.TryGetProperty("maxBytes", out var hi) ? hi.GetInt64() : long.MaxValue;
        if (min > max) throw Error("大小范围无效。");
        rows = rows.Where(row => row.Size >= min && row.Size <= max &&
            Path.GetFileName(row.Path).Contains(query, StringComparison.OrdinalIgnoreCase) &&
            (extension == "" || Names.Equals(Path.GetExtension(row.Path), "." + extension))).ToList();
        if (op == "duplicates")
            rows = rows.GroupBy(r => r.Size).Where(g => g.Count() > 1).SelectMany(g => g)
                .Select(r => r with { Hash = digest(r.Path) }).GroupBy(r => r.Hash)
                .Where(g => g.Key != null && g.Count() > 1).SelectMany(g => g).ToList();
        else rows = rows.OrderByDescending(r => r.Folder).ThenBy(r => r.Path, Names).ToList();
        return rows;
    }
}
