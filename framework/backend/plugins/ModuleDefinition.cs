using System.Text.Json;
using System.Text.RegularExpressions;

namespace Orderly.Runtime;

// Read trusted build inputs or validated bytes from a selected package. Never auto-run a discovered manifest.
public sealed record ModuleDefinition(int ApiVersion, string Id, string Title, string ViewLabel,
    string Description, string ServerName, string Executable, string[] Editions,
    string Tool, JsonElement Probe, JsonElement Result, string[]? AdditionalTools = null)
{
    public static ModuleDefinition Load(string path) => Parse(File.ReadAllBytes(path));
    internal static ModuleDefinition Parse(byte[] bytes)
    {
        var m = JsonSerializer.Deserialize<ModuleDefinition>(bytes, JsonSerializerOptions.Web);
        if (m is not { ApiVersion: 1, Editions.Length: > 0 } ||
            !Regex.IsMatch(m.Id, @"\A[a-z][a-z0-9-]{0,63}\z") ||
            !Regex.IsMatch(m.Executable, @"\A[A-Za-z][A-Za-z0-9_-]*\.exe\z") ||
            m.Editions.Any(v => !Regex.IsMatch(v, @"\A[0-9]+\.[0-9]+\z")) ||
            m.Editions.Distinct().Count() != m.Editions.Length ||
            new[] {m.Title, m.ViewLabel, m.ServerName, m.Tool}.Any(string.IsNullOrWhiteSpace) ||
            m.Result.ValueKind != JsonValueKind.Object || !m.Result.EnumerateObject().Any() ||
            m.Probe.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("内置模块清单无效。");
        m.CheckArguments(m.Probe);
        return m;
    }

    public void CheckArguments(JsonElement args)
    {
        if (args.ValueKind != JsonValueKind.Object ||
            !args.EnumerateObject().Select(p => p.Name).Order().SequenceEqual(Probe.EnumerateObject().Select(p => p.Name).Order()) ||
            args.EnumerateObject().Any(p => p.Value.ValueKind != JsonValueKind.String))
            throw new InvalidDataException("工具参数不符合契约。");
    }

    // Small, closed set of constraints for the prototype's read-only tools.
    public void CheckResult(JsonElement data, JsonElement args, string version)
    {
        bool Matches(JsonElement obj, JsonElement fields, bool allowList)
        {
            if (obj.ValueKind != JsonValueKind.Object) return false;
            foreach (var rule in fields.EnumerateObject())
            {
                if (!obj.TryGetProperty(rule.Name, out var value)) return false;
                if (allowList && rule.Value.ValueKind == JsonValueKind.Object)
                {
                    var limit = rule.Value.GetProperty("maxItems").GetInt32();
                    var child = rule.Value.GetProperty("fields");
                    if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() > limit ||
                        !value.EnumerateArray().All(item => Matches(item, child, false))) return false;
                    continue;
                }
                if (value.ValueKind != JsonValueKind.String) return false;
                var text = value.GetString();
                var ok = rule.Value.GetString() switch
                {
                    "text" => !string.IsNullOrEmpty(text),
                    "time" => TimeOnly.TryParseExact(text, "HH:mm", out _),
                    "version" => text == version,
                    "echo" => args.TryGetProperty(rule.Name, out var arg) && arg.GetString() == text,
                    _ => false
                };
                if (!ok) return false;
            }
            return true;
        }
        if (!Matches(data, Result, true)) throw new InvalidDataException("工具结果不符合契约。");
    }
}
