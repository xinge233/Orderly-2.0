using System.Text.Json;

namespace Orderly.Runtime;

public sealed class ModuleRuntime(string root, ModuleDefinition definition) : IAsyncDisposable
{
    sealed class Slot(ToolWorker worker)
    {
        public ToolWorker Worker { get; } = worker;
        public int Readers;
        public bool Retired;
        public TaskCompletionSource Drained { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    readonly Lock gate = new();
    readonly SemaphoreSlim changes = new(1, 1);
    Slot? active;
    bool closed;
    long generation;

    public ActiveModule? Current { get { lock (gate) return active?.Worker.Info; } }

    internal (ActiveModule? Info, ToolContract[] Tools) Snapshot()
    {
        lock (gate) return (active?.Worker.Info, active?.Worker.Tools ?? []);
    }

    public Task<Response> ReadAsync(JsonElement args, CancellationToken ct = default, long? generation = null)
        => InvokeAsync(definition.Tool, args, ct, generation);

    internal async Task<Response> InvokeAsync(string name, JsonElement args, CancellationToken ct, long? generation)
    {
        Slot slot;
        lock (gate)
        {
            slot = active ?? throw new InvalidOperationException("请先加载模块。");
            if (generation.HasValue && generation != slot.Worker.Info.Generation)
                throw new InvalidOperationException("模块已切换，请刷新。");
            slot.Readers++;
        }
        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(8));
            var data = await slot.Worker.ReadAsync(name, args, deadline.Token);
            return new(slot.Worker.Info, data);
        }
        finally
        {
            lock (gate)
                if (--slot.Readers == 0 && slot.Retired) slot.Drained.TrySetResult();
        }
    }

    public Task SwitchAsync(Package? package, CancellationToken ct = default) => ChangeAsync(package, false, ct);

    async Task ChangeAsync(Package? package, bool closing, CancellationToken ct)
    {
        await changes.WaitAsync(ct);
        try
        {
            if (closed && closing) return;
            ObjectDisposedException.ThrowIf(closed, this);
            closed = closing;
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(12));
            var next = package != null ? await ToolWorker.StartAsync(root, definition, package, deadline.Token) : null;
            Slot? previous;
            lock (gate)
            {
                previous = active;
                if (next != null) next.Info = next.Info with { Generation = ++generation };
                active = next == null ? null : new(next);
                if (previous != null)
                {
                    previous.Retired = true;
                    if (previous.Readers == 0) previous.Drained.TrySetResult();
                }
            }
            // New requests can enter the new slot while older reads finish.
            if (previous != null)
            {
                await previous.Drained.Task;
                await previous.Worker.DisposeAsync();
            }
        }
        finally { changes.Release(); }
    }

    public async ValueTask DisposeAsync() => await ChangeAsync(null, true, default);
}
