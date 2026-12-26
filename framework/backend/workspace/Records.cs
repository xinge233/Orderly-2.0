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

    object Records(Change item, string op, JsonElement args)
    {
        var policy = (IRecords)policies[item.Source];
        var result = policy.Evaluate(op, args, store.All<Row>(item.Source), features[item.Source].Fields!);
        if (result is not RecordProposal proposal) return result;
        return new Plan(item with { Detail = proposal.Preview }, null, proposal.Original, proposal.Replacement, []);
    }
}
