namespace Orderly.Runtime;

internal enum ExternalWriteClaim { New, Replay, Conflict, Busy }
internal sealed record ExternalWriteLookup(ExternalWriteClaim Status, string? ChangeId = null, string? State = null);
internal sealed record ExternalWriteReceipt(string RequestId, string Tool, string Fingerprint, string ChangeId, string State);

// Idempotency receipts for the external MCP write pilot. A receipt is written
// inside the same workspace transaction as the record itself, so a crash can
// never leave a committed schedule entry without its requestId receipt.
public sealed partial class Workspace
{
    readonly HashSet<string> externalWriting = new(StringComparer.Ordinal);
    readonly Dictionary<string, ExternalWriteReceipt> externalStaged = new(StringComparer.Ordinal);

    internal ExternalWriteLookup ClaimExternalWrite(string requestId, string tool, string fingerprint)
    {
        lock (gate)
        {
            var saved = store.Get<ExternalWriteReceipt>("external-writes", requestId);
            if (saved != null)
                return saved.Tool == tool && saved.Fingerprint == fingerprint
                    ? new(ExternalWriteClaim.Replay, saved.ChangeId, saved.State)
                    : new(ExternalWriteClaim.Conflict);
            if (!externalWriting.Add(requestId)) return new(ExternalWriteClaim.Busy);
            return new(ExternalWriteClaim.New);
        }
    }

    internal void ReleaseExternalWrite(string requestId) { lock (gate) externalWriting.Remove(requestId); }
    internal Change CommitExternalWrite(ExternalWriteReceipt receipt, CancellationToken token)
    {
        lock (gate)
        {
            var item = Pending(receipt.ChangeId);
            if (item.Caller != "本机桥接" || item.Tool != receipt.Tool || !externalWriting.Contains(receipt.RequestId))
                throw Error("外部请求已失效。");
            externalStaged.Add(item.Id, receipt);
            try { return Apply(item.Id,token); }
            finally { externalStaged.Remove(item.Id); }
        }
    }
}
