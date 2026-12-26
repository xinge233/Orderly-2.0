using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Orderly.Runtime;

static class Catalog
{
    public static async Task<ToolContract[]> DiscoverAsync(McpClient client, CancellationToken ct)
    {
        var tools = new Dictionary<string, ToolContract>(StringComparer.Ordinal);
        string? cursor = null;
        int total = 0, pages = 0;
        do
        {
            if (++pages > 16) throw new InvalidDataException("工具目录分页超出限制。");
            var page = await client.ListToolsAsync(new ListToolsRequestParams { Cursor = cursor }, ct);
            foreach (var item in page.Tools)
            {
                var tool = new ToolContract(item.Name, item.Description ?? "", item.InputSchema.Clone(),
                    item.OutputSchema?.Clone(), item.Annotations?.ReadOnlyHint == true);
                tool.Check();
                total += tool.Description.Length + tool.Input.GetRawText().Length + (tool.Output?.GetRawText().Length ?? 0);
                if (total > 524288 || tools.Count >= 128 || !tools.TryAdd(tool.Name, tool))
                    throw new InvalidDataException("工具目录过大或存在同源重名。");
            }
            cursor = page.NextCursor;
        } while (cursor != null);
        return tools.Values.ToArray();
    }

    public static CallToolRequestParams Request(ToolContract tool, JsonElement args)
    {
        Schema.Validate(tool.Input, args, true);
        return new() { Name = tool.Name, Arguments = args.EnumerateObject().ToDictionary(p => p.Name, p => p.Value) };
    }

    public static async Task<JsonElement> InvokeAsync(McpClient client, ToolContract tool, JsonElement args, CancellationToken ct)
    {
        var result = await client.CallToolAsync(Request(tool, args), ct);
        if (result.IsError == true) throw new InvalidDataException("服务报告工具执行失败。");
        if (result.StructuredContent is JsonElement data)
        {
            if (data.GetRawText().Length > 262144) throw new InvalidDataException("工具结果过大。");
            if (tool.Output is { } schema) Schema.Validate(schema, data, false);
            return data.Clone();
        }
        if (tool.Output != null) throw new InvalidDataException("缺少声明的结构化结果。");
        var text = string.Join("\n", result.Content.OfType<TextContentBlock>().Select(x => x.Text));
        if (text.Length is 0 or > 65536) throw new InvalidDataException("无可显示的文本或文本过长。");
        return JsonSerializer.SerializeToElement(new { text });
    }
}
