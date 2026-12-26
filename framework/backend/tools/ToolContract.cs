using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Orderly.Runtime;

public sealed record ToolContract(string Name, string Description, JsonElement Input, JsonElement? Output, bool ReadOnly)
{
    internal void Check()
    {
        if (!Regex.IsMatch(Name, @"\A[a-zA-Z0-9_.-]{1,128}\z") || Description.Length > 2048)
            throw new InvalidDataException("工具名称或描述不受支持。");
        Schema.Check(Input);
        if (Output is { } output) Schema.Check(output);
    }
}

// P1 accepts a bounded subset. Unknown validation keywords never silently pass.
internal static class Schema
{
    static void Require(bool condition)
    {
        if (!condition) throw new InvalidDataException("数据或工具 Schema 不符合支持的契约。");
    }

    static void Unique(JsonElement obj)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in obj.EnumerateObject()) Require(keys.Add(p.Name));
    }

    internal static void Check(JsonElement schema, int depth = 0)
    {
        Require(depth <= 12 && schema.ValueKind == JsonValueKind.Object);
        if (depth == 0) Require(schema.GetRawText().Length <= 32768 && schema.GetProperty("type").GetString() == "object");
        Unique(schema);
        foreach (var field in schema.EnumerateObject())
        {
            var value = field.Value;
            switch (field.Name)
            {
                case "type":
                    Require(value.GetString() is "object" or "array" or "string" or "integer" or "number" or "boolean" or "null");
                    break;
                case "properties":
                    Unique(value);
                    foreach (var p in value.EnumerateObject()) Check(p.Value, depth + 1);
                    break;
                case "items": Check(value, depth + 1); break;
                case "additionalProperties": _ = value.GetBoolean(); break;
                case "required": foreach (var p in value.EnumerateArray()) Require(p.GetString() != null); break;
                case "minimum": case "maximum": _ = value.GetDecimal(); break;
                case "minLength": case "maxLength": case "minItems": case "maxItems": Require(value.GetInt32() >= 0); break;
                case "enum": Require(value.GetArrayLength() > 0); break;
                case "const": case "description": case "title": case "default": case "examples":
                case "$schema": case "$comment": break;
                default: throw new InvalidDataException("此工具包含暂不支持的 Schema 约束。");
            }
        }
    }

    public static void Validate(JsonElement schema, JsonElement value, bool input, int depth = 0)
    {
        Require(depth <= 12);
        if (depth == 0) Require(Encoding.UTF8.GetByteCount(value.GetRawText()) <= (input ? 32768 : 262144));
        if (schema.TryGetProperty("const", out var fixedValue)) Require(JsonElement.DeepEquals(value, fixedValue));
        if (schema.TryGetProperty("enum", out var choices)) Require(choices.EnumerateArray().Any(x => JsonElement.DeepEquals(x, value)));
        string type = value.ValueKind switch
        {
            JsonValueKind.Object => "object", JsonValueKind.Array => "array", JsonValueKind.String => "string",
            JsonValueKind.Number => "number", JsonValueKind.Null => "null", _ => "boolean"
        };
        if (schema.TryGetProperty("type", out var expected))
            Require(type == expected.GetString() || expected.GetString() == "integer" && type == "number" && value.TryGetInt64(out _));
        void Bounds(decimal length, string min, string max)
        {
            if (schema.TryGetProperty(min, out var lo)) Require(length >= lo.GetDecimal());
            if (schema.TryGetProperty(max, out var hi)) Require(length <= hi.GetDecimal());
        }
        switch (type)
        {
            case "object":
                Unique(value);
                if (schema.TryGetProperty("required", out var required))
                    foreach (var key in required.EnumerateArray()) Require(value.TryGetProperty(key.GetString()!, out _));
                foreach (var p in value.EnumerateObject())
                {
                    if (input) Require(p.Name is not ("confirmed" or "approved"));
                    if (schema.TryGetProperty("properties", out var props) && props.TryGetProperty(p.Name, out var prop))
                        Validate(prop, p.Value, input, depth + 1);
                    else
                    {
                        Require(schema.TryGetProperty("additionalProperties", out var extra) ? extra.GetBoolean() : !input);
                        Validate(Empty, p.Value, input, depth + 1);
                    }
                }
                break;
            case "array":
                Bounds(value.GetArrayLength(), "minItems", "maxItems");
                var item = schema.TryGetProperty("items", out var items) ? items : Empty;
                foreach (var v in value.EnumerateArray()) Validate(item, v, input, depth + 1);
                break;
            case "number": Bounds(value.GetDecimal(), "minimum", "maximum"); break;
            case "string": Bounds(value.GetString()!.EnumerateRunes().Count(), "minLength", "maxLength"); break;
        }
    }
    static readonly JsonElement Empty = JsonSerializer.SerializeToElement(new { additionalProperties = true });
}
