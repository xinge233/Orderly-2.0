// Test DTOs mirroring real PascalCase record JSON written by Store<T> with default JSON options.
public sealed class Doc
{
    public string? Title { get; set; }
    public string? Note { get; set; }
    public string? State { get; set; }
    public int Version { get; set; }
    public int Revision { get; set; }
    public DocData? Data { get; set; }
}
public sealed class DocData { public string? Title { get; set; } }
