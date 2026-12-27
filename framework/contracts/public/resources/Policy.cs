using System.Text.Json;

namespace Orderly.Contracts;

public sealed record Row(string Key, int Revision, Dictionary<string,string>? Data);
public sealed record RecordProposal(Row? Original, Row Replacement, string Preview);
public sealed record FileIntent(string Action, string[] Paths, string? Target, string? Directory, string? Name, bool Overwrite);
public sealed record FileItem(string Path, bool Folder, long Size, DateTime Modified, string? Hash);

// Only trusted native backends in a separate worker implement these pure business policies.
public interface IPolicy
{
    string Id { get; }
    int ApiVersion { get; }
    string[] Operations { get; }
}

public interface IRecords : IPolicy
{
    object Evaluate(string op, JsonElement args, IReadOnlyList<Row> records, IReadOnlyDictionary<string,string> fields);
}

public interface IFiles : IPolicy
{
    FileIntent Propose(string op, JsonElement args);
    List<FileItem> Filter(string op, JsonElement args, List<FileItem> rows, Func<string,string?> digest);
}

public static class Input
{
    public static string Text(JsonElement args, string key) => args.TryGetProperty(key, out var value) ? value.GetString()!.Trim() : "";
    public static InvalidDataException Error(string message) => new(message);
}
