namespace Orderly.Runtime;

public sealed partial class Workspace
{
    static Step[] Reverse(Step[] steps, string id) => steps.Reverse().Select((step, i) =>
        new Step("move", step.To, step.Mode == "move" ? step.From : Recovery(id, i), step.Result ?? step.Source)).ToArray();

    Stamp? Inspect(string path)
    {
        if (path.StartsWith(Vault + "\\") && !Path.Exists(ResolvePath(Vault))) return null;
        return Scan(path);
    }

    void CheckFiles(Plan plan)
    {
        if (root == null || plan.RootIdentity != identity || !Names.Equals(root, plan.Root)) throw Error("请先授权原工作目录。");
        HashSet<string> vacated = new(Names);
        foreach (var step in plan.Steps)
        {
            if (step.Mode != "mkdir")
            {
                if (Inspect(step.From) != step.Source || step.Source == null ||
                    step.Source.Folder && Directory.EnumerateFileSystemEntries(ResolvePath(step.From)).Any())
                    throw Error("源对象已变化或目录非空，停止操作。");
                if (step.Mode == "move") vacated.Add(step.From);
            }
            if (!vacated.Contains(step.To) && Inspect(step.To) != null) throw Error("目标已变化，停止操作。");
        }
    }

    void MoveChecked(string from, string to, Stamp expected)
    {
        if (Scan(from) != expected || Path.Exists(ResolvePath(to))) throw Error("文件状态冲突。");
        if (expected.Folder)
        {
            if (Directory.EnumerateFileSystemEntries(ResolvePath(from)).Any()) throw Error("目录已非空。");
            Directory.Move(ResolvePath(from), ResolvePath(to));
        }
        else File.Move(ResolvePath(from), ResolvePath(to), false);
        if (Scan(to) != expected) throw Error("移动后对象状态异常。");
    }

    // Stage copies and new folders on the same volume. Each visible step is then a
    // no-replace rename with a known target identity, even if the process dies mid-step.
    sealed record Transfer(string From, string To, Stamp Expected);
    sealed record Progress(Transfer[] Transfers, int Completed, bool RollingBack);
    internal Action<int>? AfterTransfer { get; set; }

    void RunSteps(Plan plan, CancellationToken ct)
    {
        var item = plan.Summary;
        var id = item.Id;
        Save(item, "executing");
        interrupted.Add(id);
        try
        {
            Directory.CreateDirectory(ResolvePath(Vault));
            var transfers = new List<Transfer>();
            for (var i = 0; i < plan.Steps.Length; i++)
            {
                ct.ThrowIfCancellationRequested();
                var step = plan.Steps[i];
                var from = step.From;
                var stamp = step.Source;
                if (step.Mode != "move")
                {
                    from = Recovery(id + "-stage", i);
                    var stage = ResolvePath(from);
                    if (Path.Exists(stage)) throw Error("暂存目标冲突。");
                    if (step.Mode == "mkdir") Directory.CreateDirectory(stage);
                    else
                    {
                        File.Copy(ResolvePath(step.From), stage, false);
                        if (Scan(step.From, ct) != step.Source) throw Error("源文件已变化。");
                    }
                    stamp = Scan(from, ct) ?? throw Error("暂存失败。");
                    if (step.Mode == "copy" && stamp.Hash != step.Source!.Hash) throw Error("复制校验失败。");
                }
                plan.Steps[i] = step with { Result = stamp };
                transfers.Add(new(from, step.To, stamp!));
            }
            var progress = new Progress(transfers.ToArray(), 0, false);
            store.Transaction(() => {
                store.Put("plans", id, plan);
                store.Put("progress", id, progress);
            });
            foreach (var transfer in transfers)
            {
                ct.ThrowIfCancellationRequested();
                MoveChecked(transfer.From, transfer.To, transfer.Expected);
                AfterTransfer?.Invoke(progress.Completed + 1);
                progress = progress with { Completed = progress.Completed + 1 };
                store.Put("progress", id, progress);
            }
            store.Transaction(() => Finish(item));
            interrupted.Remove(id);
        }
        catch
        {
            Reconcile(id);
            throw;
        }
    }

    public Change Reconcile(string id)
    {
        lock (gate)
        {
            var item = Current(id);
            if (!interrupted.Contains(id)) return item;
            try
            {
                var state = store.Get<Progress>("progress", id);
                if (state != null)
                {
                    if (!Names.Equals(root, Snapshot(id).Root) || identity != Snapshot(id).RootIdentity) throw Error("请授权原目录。");
                    // At most one rename can have crossed the last durable boundary.
                    var n = state.Completed;
                    var index = state.RollingBack ? n - 1 : n;
                    if (index >= 0 && index < state.Transfers.Length)
                    {
                        var next = state.Transfers[index];
                        var from = Scan(next.From);
                        var to = Scan(next.To);
                        if (to == next.Expected && from == null) n = index + 1;
                        else if (from == next.Expected && to == null) n = index;
                        else throw Error("对象已被外部修改，需人工核对。");
                    }
                    state = state with { Completed = n, RollingBack = true };
                    store.Put("progress", id, state);
                    while (state.Completed > 0)
                    {
                        var step = state.Transfers[state.Completed - 1];
                        MoveChecked(step.To, step.From, step.Expected);
                        state = state with { Completed = state.Completed - 1 };
                        store.Put("progress", id, state);
                    }
                }
                var change = Save(item, "rolledBack");
                interrupted.Remove(id);
                return change;
            }
            catch { return Save(item, "uncertain"); }
        }
    }
}
