using ModelContextProtocol.Server;

var options = new McpServerOptions
{
    ServerInfo = new() { Name = "orderly-utility", Version = "1.0" },
    ToolCollection = [
        McpServerTool.Create(Echo, new()
        {
            Name = "utility_echo",
            Description = "原样返回输入的文本，不修改任何状态。message 为需要回显的字符串。",
            ReadOnly = true,
            UseStructuredContent = true
        }),
        McpServerTool.Create(Sum, new()
        {
            Name = "utility_sum",
            Description = "精确计算两个 32 位整数的和，并以 64 位整数返回，不修改任何状态。",
            ReadOnly = true,
            UseStructuredContent = true
        })
    ]
};
await using var server = McpServer.Create(new StdioServerTransport(options), options);
await server.RunAsync();

static EchoResult Echo(string message) => new(message);

static SumResult Sum(int left, int right) => new((long)left + right);

public record EchoResult(string Message);

public record SumResult(long Sum);
