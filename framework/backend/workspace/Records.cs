using Orderly.Contracts;
using System.Text.Json;

namespace Orderly.Runtime;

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
        store.Backup();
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

    object Records(PolicyProcess policy, Change item, Capability cap, JsonElement args, List<Row> rows, CancellationToken ct)
    {
        var result = policy.Call(cap.Op, new { args, rows, fields = features[item.Source].Fields }, ct);
        if (cap.Risk == 0) return result;
        var proposal = result.Deserialize<RecordProposal>(JsonSerializerOptions.Web)!;
        if (proposal.Replacement == null || string.IsNullOrWhiteSpace(proposal.Preview) ||
            proposal.Replacement.Revision != (proposal.Original?.Revision ?? 0) + 1 ||
            (cap.Op == "create" ? proposal.Original != null : proposal.Original?.Key != proposal.Replacement.Key) ||
            (cap.Op == "delete") != (proposal.Replacement.Data == null)) throw Error("记录提案无效。");
        return new Plan(item with { Detail = proposal.Preview }, null, proposal.Original, proposal.Replacement, []);
    }
}
