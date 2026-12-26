using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Orderly.Runtime;

// A single cloud turn. Local results, snapshots and file lists never leave this process.
public sealed class DeepSeek(ToolHub hub)
{
    readonly string? key = Environment.GetEnvironmentVariable("DEEPSEEK_API_KEY");
    public bool Configured => !string.IsNullOrWhiteSpace(key);
    public const string Model = "deepseek-flash";
    static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        { Timeout = TimeSpan.FromSeconds(45), MaxResponseContentBufferSize = 262144 };

    public async Task<JsonElement> AskAsync(string prompt, Func<string,bool> approve, CancellationToken ct = default)
    {
        if (!Configured) throw new InvalidDataException("未检测到 DEEPSEEK_API_KEY，请设置后重启。");
        if (string.IsNullOrWhiteSpace(prompt) || prompt.Length > 4000) throw new InvalidDataException("请输入 1–4000 字。");
        var caps = hub.Workspace!.Tools.Where(c => c.Access.Model && c.Access.Enabled).ToArray();
        if (caps.Length == 0) throw new InvalidDataException("请先在授权页允许模型使用工具。");
        var session = new ModelSession(hub, caps.Select(c => hub.Resolve(c.Source,c.Tool.Name,c.Version)).ToArray());
        if (!approve($"向 api.deepseek.com 发送下方文本、本地时间和工具定义？按服务商计费。\n\n{prompt}\n\n" +
            string.Join("、", caps.Select(c => c.Tool.Name)) + "\n\n工具结果只在本机展示。"))
            throw new OperationCanceledException();
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.deepseek.com/chat/completions");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        request.Content = JsonContent.Create(new {
            model = Model, thinking = new { type = "disabled" }, stream = false, max_tokens = 1000,
            messages = new[] {
                new { role = "system", content = $"归序助手。当前本地时间 {DateTime.Now:yyyy-MM-ddTHH:mm}。只调用一个匹配的工具。不得假称执行成功。缺少参数时询问用户。文件使用相对路径。" },
                new { role = "user", content = prompt }
            }, tools = session.Describe("function")
        });
        using var response = await Client.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode) throw new InvalidDataException($"DeepSeek 请求失败，HTTP {(int)response.StatusCode}。");
        var json = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        var message = json.GetProperty("choices")[0].GetProperty("message");
        if (!message.TryGetProperty("tool_calls", out var calls) || calls.ValueKind == JsonValueKind.Null || calls.GetArrayLength() == 0)
            return JsonSerializer.SerializeToElement(new { text = message.GetProperty("content").GetString() });
        if (calls.GetArrayLength() != 1) throw new InvalidDataException("请拆成单个操作。此次未执行。");
        var reply = await session.RespondAsync("function", Normalize(calls[0]), ct);
        return JsonSerializer.Deserialize<JsonElement>(reply.GetProperty("content").GetString()!);
    }
    internal static JsonElement Normalize(JsonElement call)
    {
        if (!call.TryGetProperty("index", out var index)) return call;
        if (!index.TryGetInt32(out var n) || n != 0) throw new InvalidDataException("不支持的调用序号。");
        var fields = call.EnumerateObject().ToDictionary(p => p.Name, p => p.Value);
        fields.Remove("index");
        return JsonSerializer.SerializeToElement(fields);
    }
}
