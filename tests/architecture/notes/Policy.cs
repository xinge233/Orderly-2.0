using System.Text.Json;
using Orderly.Contracts;

public sealed class Notes : IRecords
{
    public string Id => "notes";
    public string[] Operations => ["list"];
    public int ApiVersion => 1;
    public object Evaluate(string op, JsonElement args, IReadOnlyList<Row> records, IReadOnlyDictionary<string,string> fields)
        => op=="list" ? records : throw new InvalidDataException();
}
