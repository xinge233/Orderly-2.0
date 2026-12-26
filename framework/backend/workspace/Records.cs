using System.Globalization;
using System.Text.Json;

namespace Orderly.Runtime;

sealed record Row(string Key, int Revision, Dictionary<string,string>? Data);

public sealed partial class Workspace
{
    sealed record Layout(int Version, string Kind, string[] Fields);

    // Only additive string fields are supported. No third-party migration scripts.
    void Migrate(Feature feature)
    {
        var current = new Layout(feature.DataVersion, feature.Kind, feature.Fields?.Keys.Order().ToArray() ?? []);
        var old = store.Get<Layout>("layouts", feature.Id);
        if (old == null) { store.Put("layouts", feature.Id, current); return; }
        if (old.Kind != current.Kind || old.Version > current.Version || old.Fields.Except(current.Fields).Any())
            throw Error("不能降级或移除已有字段。");
        if (old.Version == current.Version)
        {
            if (!old.Fields.SequenceEqual(current.Fields)) throw Error("数据结构已变，必须升级版本。");
            return;
        }
        if (current.Version != old.Version + 1) throw Error("缺少中间迁移。");
        var snapshot = $"migration:{feature.Id}:{old.Version}";
        store.Transaction(() => {
            foreach (var row in store.All<Row>(feature.Id))
            {
                store.Put(snapshot, row.Key, row);
                if (row.Data == null) continue;
                foreach (var field in current.Fields) row.Data.TryAdd(field, "");
                store.Put(feature.Id, row.Key, row);
            }
            store.Put("layouts", feature.Id, current);
        });
    }

    static DateTime ParseTime(string value)
    {
        if (!DateTime.TryParseExact(value, "yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
            throw Error("请填写有效的本地日期和时间，精确到分钟。");
        return time;
    }

    object Records(Change item, string op, JsonElement args)
    {
        var source = item.Source;
        var key = Text(args, "key");
        var old = store.Get<Row>(source, key);
        var rows = store.All<Row>(source).Where(r => r.Data != null).OrderBy(r => r.Data!["start"]);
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
        if (op == "create") key = Id();
        var fields = features[source].Fields!;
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
        return new Plan(item with { Detail = detail }, null, old, next, []);
    }
}
