using System.Text.Json;
using Orderly.Calendar;
using Orderly.Runtime;

static class TestPackages
{
    public static readonly Package One = new("1.0"), Two = new("2.0"),
        Incompatible = new("1.0", DiagnosticMode.Incompatible), SlowOne = new("1.0", DiagnosticMode.Slow);
}

sealed class CalendarFixture(string root, string manifest) : IAsyncDisposable
{
    readonly ModuleRuntime runtime = new(root, ModuleDefinition.Load(manifest));
    public ActiveModule? Current => runtime.Current;
    public Task SwitchAsync(Package? package) => runtime.SwitchAsync(package);
    public ValueTask DisposeAsync() => runtime.DisposeAsync();

    public async Task<(ActiveModule Module, Agenda Agenda)> ReadAsync(DateOnly day, CancellationToken ct = default)
    {
        var date = day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var response = await runtime.ReadAsync(JsonSerializer.SerializeToElement(new { date }), ct);
        return (response.Module, response.Result.Deserialize<Agenda>(JsonSerializerOptions.Web)!);
    }
}
