using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Orderly.Runtime;

public record ModelTool(string Alias, string Description, JsonElement Schema);
public record ModelCall(string Id, string Alias, JsonElement Arguments);

/// <summary>
/// 只转换模型工具声明、调用与结果，不校验参数 Schema，也不决定工具权限。
/// function 声明为 OpenAI 风格的函数数组；text 声明为
/// { name, description, parameters } 数组。
/// 两种格式都只接受已知别名和对象参数，任何不匹配都抛出 InvalidDataException。
/// </summary>
public static class ProviderAdapters
{
    const int MaxJsonDepth = 24;

    static readonly JsonDocumentOptions StrictJson = new()
    {
        AllowTrailingCommas = false,
        CommentHandling = JsonCommentHandling.Disallow,
        MaxDepth = MaxJsonDepth
    };

    /// <summary>
    /// function: [{ type: "function", function: { name, description, parameters } }]。
    /// text: [{ name, description, parameters }]。
    /// </summary>
    public static JsonElement Describe(string format, IReadOnlyList<ModelTool> tools)
    {
        RequireFormat(format);
        var catalog = ValidateTools(tools);
        if (format == "function")
            return JsonSerializer.SerializeToElement(catalog.Select(tool => new
            {
                type = "function",
                function = new
                {
                    name = tool.Alias,
                    description = tool.Description,
                    parameters = tool.Schema
                }
            }).ToArray());

        return JsonSerializer.SerializeToElement(catalog.Select(tool => new
        {
            name = tool.Alias,
            description = tool.Description,
            parameters = tool.Schema
        }).ToArray());
    }

    /// <summary>
    /// function: 仅接受带 id、type、function 字段的单个对象；function 只含 name、arguments，
    /// 且 arguments 是编码为字符串的对象。text: 仅接受带 id、name、arguments 字段的单个对象，
    /// 或只包含该 JSON 对象的字符串；arguments 必须是对象本身。
    /// </summary>
    public static ModelCall Parse(string format, JsonElement request, IReadOnlyList<ModelTool> tools)
    {
        RequireFormat(format);
        var catalog = ValidateTools(tools).ToDictionary(tool => tool.Alias, StringComparer.Ordinal);
        return format == "function"
            ? ParseFunction(request, catalog)
            : ParseText(request, catalog);
    }

    /// <summary>
    /// function: { role: "tool", tool_call_id, content }，content 是包含 result 与 isError 的 JSON 字符串。
    /// text: { id, name, result, isError }。
    /// </summary>
    public static JsonElement Reply(string format, ModelCall call, JsonElement result, bool isError)
    {
        RequireFormat(format);
        if (call is null || string.IsNullOrWhiteSpace(call.Id) || string.IsNullOrWhiteSpace(call.Alias))
            throw new InvalidDataException("工具调用缺少有效的 ID 或工具名。");
        if (result.ValueKind == JsonValueKind.Undefined)
            throw new InvalidDataException("工具结果不是有效的 JSON 值。");

        if (format == "function")
        {
            var content = JsonSerializer.Serialize(new { result, isError });
            return JsonSerializer.SerializeToElement(new
            {
                role = "tool",
                tool_call_id = call.Id,
                content
            });
        }

        return JsonSerializer.SerializeToElement(new
        {
            id = call.Id,
            name = call.Alias,
            result,
            isError
        });
    }

    static ModelCall ParseFunction(JsonElement request, IReadOnlyDictionary<string, ModelTool> catalog)
    {
        if (request.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("function 格式只接受单个工具调用对象。");
        RejectDuplicateProperties(request);

        var fields = ReadFields(request, "id", "type", "function");
        var id = ReadString(fields["id"], "id");
        if (string.IsNullOrWhiteSpace(id))
            throw new InvalidDataException("工具调用 ID 不能为空。");
        if (ReadString(fields["type"], "type") != "function")
            throw new InvalidDataException("工具调用的 type 必须是 function。");

        var function = fields["function"];
        if (function.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("function 必须是对象。");
        var functionFields = ReadFields(function, "name", "arguments");
        var alias = ReadString(functionFields["name"], "function.name");
        if (string.IsNullOrWhiteSpace(alias) || !catalog.ContainsKey(alias))
            throw new InvalidDataException("工具调用引用了未知的工具别名。");
        if (functionFields["arguments"].ValueKind != JsonValueKind.String)
            throw new InvalidDataException("function.arguments 必须是包含 JSON 对象的字符串。");

        var arguments = ParseObject(functionFields["arguments"].GetString()!, "function.arguments");
        return new ModelCall(id, alias, arguments);
    }

    static ModelCall ParseText(JsonElement request, IReadOnlyDictionary<string, ModelTool> catalog)
    {
        JsonElement root;
        switch (request.ValueKind)
        {
            case JsonValueKind.Object:
                root = request;
                RejectDuplicateProperties(root);
                break;
            case JsonValueKind.String:
                root = ParseObject(request.GetString()!, "text 工具调用字符串");
                break;
            default:
                throw new InvalidDataException("text 格式只接受工具调用对象或仅含该对象的 JSON 字符串。");
        }

        var fields = ReadFields(root, "id", "name", "arguments");
        var id = ReadString(fields["id"], "id");
        if (string.IsNullOrWhiteSpace(id))
            throw new InvalidDataException("工具调用 ID 不能为空。");
        var alias = ReadString(fields["name"], "name");
        if (string.IsNullOrWhiteSpace(alias) || !catalog.ContainsKey(alias))
            throw new InvalidDataException("工具调用引用了未知的工具别名。");
        if (fields["arguments"].ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("text 工具调用的 arguments 必须是对象。");

        return new ModelCall(id, alias, fields["arguments"].Clone());
    }

    static JsonElement ParseObject(string text, string field)
    {
        try
        {
            using var document = JsonDocument.Parse(text, StrictJson);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException(field + " 必须是 JSON 对象。");
            RejectDuplicateProperties(root);
            return root.Clone();
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException(field + " 必须是一个有效的 JSON 对象。", exception);
        }
    }

    static void RejectDuplicateProperties(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in element.EnumerateObject())
            {
                if (!names.Add(property.Name))
                    throw new InvalidDataException("JSON 对象包含重复属性：" + property.Name);
                RejectDuplicateProperties(property.Value);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
                RejectDuplicateProperties(item);
        }
    }

    static Dictionary<string, JsonElement> ReadFields(JsonElement value, params string[] expected)
    {
        var allowed = new HashSet<string>(expected, StringComparer.Ordinal);
        var fields = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var property in value.EnumerateObject())
        {
            if (!allowed.Contains(property.Name))
                throw new InvalidDataException("工具调用包含未知字段：" + property.Name);
            if (!fields.TryAdd(property.Name, property.Value))
                throw new InvalidDataException("工具调用包含重复字段：" + property.Name);
        }
        if (fields.Count != expected.Length)
            throw new InvalidDataException("工具调用缺少必需字段。");
        return fields;
    }

    static string ReadString(JsonElement value, string field)
    {
        if (value.ValueKind != JsonValueKind.String)
            throw new InvalidDataException(field + " 必须是字符串。");
        return value.GetString()!;
    }

    static ModelTool[] ValidateTools(IReadOnlyList<ModelTool> tools)
    {
        if (tools is null)
            throw new InvalidDataException("工具声明列表不能为空引用。");
        var catalog = new ModelTool[tools.Count];
        var aliases = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < tools.Count; index++)
        {
            var tool = tools[index];
            if (tool is null || string.IsNullOrWhiteSpace(tool.Alias) || tool.Description is null ||
                tool.Schema.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
                throw new InvalidDataException("工具声明无效。");
            if (!aliases.Add(tool.Alias))
                throw new InvalidDataException("工具声明包含重复别名：" + tool.Alias);
            catalog[index] = tool;
        }
        return catalog;
    }

    static void RequireFormat(string format)
    {
        if (format is not ("function" or "text"))
            throw new InvalidDataException("未知的模型工具格式。");
    }
}
