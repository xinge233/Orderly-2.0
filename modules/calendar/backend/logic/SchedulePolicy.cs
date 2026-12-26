using System.Globalization;
using System.Text.Json;
using Orderly.Contracts;
using static Orderly.Contracts.Input;

namespace Orderly.Logic;

public sealed class SchedulePolicy : IRecords
{
    public string Id => "schedule";
    public int ApiVersion => 1;
    public string[] Operations => ["list","get","conflicts","create","edit","reschedule","delete"];
    static readonly JsonSerializerOptions Display = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    static DateTime ParseTime(string value)
    {
        if (!DateTime.TryParseExact(value, "yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
            throw Error("请填写有效的本地日期和时间，精确到分钟。");
        return time;
    }

    public object Evaluate(string op, JsonElement args, IReadOnlyList<Row> records, IReadOnlyDictionary<string,string> fields)
    {
        var key = Text(args, "key");
        var old = records.FirstOrDefault(r => r.Key == key);
        var rows = records.Where(r => r.Data != null).OrderBy(r => r.Data!["start"]);
        if (op == "list")
        {
            var day = Text(args, "day");
            var label = Text(args, "category");
            var query = Text(args, "query");
            return rows.Where(r => (day == "" || string.CompareOrdinal(r.Data!["start"][..10], day) <= 0 &&
                    string.CompareOrdinal(r.Data["end"], day + "T00:00") > 0) &&
                (label == "" || label == r.Data!["category"]) &&
                r.Data!.Values.Any(v => v.Contains(query, StringComparison.OrdinalIgnoreCase))).ToArray();
        }
        if (op is not ("create" or "conflicts") && old?.Data == null) throw Error("找不到该记录。");
        if (op == "get") return old!;
        if (old != null && op != "conflicts" && args.GetProperty("revision").GetInt32() != old.Revision)
            throw Error("该记录已被修改，请刷新。");
        if (op == "create") key = Guid.NewGuid().ToString("N");
        var values = fields.Keys.ToDictionary(k => k, k => args.TryGetProperty(k, out _) ? Text(args,k) : old?.Data?[k] ?? "");
        var start = ParseTime(values["start"]);
        var end = ParseTime(values["end"]);
        if (start >= end) throw Error("结束时间必须晚于开始时间。");
        var overlaps = rows.Where(r => r.Key != key && ParseTime(r.Data!["end"]) > start && ParseTime(r.Data["start"]) < end).ToArray();
        if (op == "conflicts") return overlaps;
        if (values["title"] == "") throw Error("标题不能为空。");
        var next = new Row(key, (old?.Revision ?? 0) + 1, op == "delete" ? null : values);
        string Describe(Row? row) => row?.Data == null ? "无" :
            string.Join("\n", fields.Select(p => p.Value + "  " + JsonSerializer.Serialize(row.Data[p.Key], Display)));
        var warning = overlaps.Length == 0 || next.Data == null ? "" : $"注意，有 {overlaps.Length} 条时间重叠。\n";
        var detail = $"{warning}变更前\n{Describe(old)}\n\n变更后\n{Describe(next)}";
        return new RecordProposal(old, next, detail);
    }
}
