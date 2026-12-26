using System.Globalization;
using ModelContextProtocol.Server;
using Orderly.Calendar;

#if EDITION_TWO
const string Edition = "2.0";
#else
const string Edition = "1.0";
#endif

// Test-only fault and latency switches. Neither is a tool argument.
bool broken = args.Contains("--incompatible");
bool slow = args.Contains("--slow");
var options = new McpServerOptions
{
    ServerInfo = new() { Name = "orderly-calendar", Version = Edition },
    ToolCollection = [McpServerTool.Create(ReadDay, new()
    {
        Name = broken ? "unexpected_tool" : Agenda.Tool,
        Description = "读取指定自然日的示例日程。date 格式为 yyyy-MM-dd，时间按本地时间显示。",
        ReadOnly = true,
        UseStructuredContent = true
    })]
};
await using var server = McpServer.Create(new StdioServerTransport(options), options);
await server.RunAsync();

async Task<Agenda> ReadDay(string date, CancellationToken cancellationToken)
{
    if (!DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var day))
        throw new ArgumentException("无效的日期，请使用 yyyy-MM-dd。");
    if (slow)
    {
        // In diagnostic mode the test may hold a read until the replacement has answered.
        // The startup probe runs before the test creates either handle.
        var prefix = $"Orderly.Read.{Environment.ProcessId}.";
        if (OperatingSystem.IsWindows() && EventWaitHandle.TryOpenExisting(prefix + "entered", out var entered))
        {
            using (entered)
            using (var release = EventWaitHandle.OpenExisting(prefix + "release"))
            {
                entered.Set();
                var signal = await Task.Run(() => WaitHandle.WaitAny([release, cancellationToken.WaitHandle], 7500), cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                if (signal != 0) throw new TimeoutException("Diagnostic read was never released.");
            }
        }
        else await Task.Delay(1400, cancellationToken);
    }
    var items = new List<Entry>
    {
        new("focus", day.DayNumber % 2 == 0 ? "整理设计灵感" : "梳理本周计划", "09:00", "09:45", "个人工作区", "专注"),
        new("sync", "归序 · 设计评审", "10:30", "11:30", "松木会议室", "会议"),
        new("read", "阅读与笔记", "14:00", "15:30", "图书馆", "专注"),
        new("walk", "沿河慢跑", "18:00", "18:40", "滨河步道", "生活")
    };
#if EDITION_TWO
    items.Add(new("review", "晚间复盘", "20:30", "20:50", "个人工作区", "生活"));
#endif
    return new(date, Edition, [.. items]);
}
