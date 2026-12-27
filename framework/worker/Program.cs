using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Orderly.Contracts;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text.Json;

// Trusted native code only. No writable store, handles or absolute workspace paths
// are part of the policy protocol. The process boundary is not a sandbox.
var binary = File.ReadAllBytes(args[0]);
var hash = Convert.ToHexString(SHA256.HashData(binary));
if (hash != args[1]) throw new InvalidDataException("执行器摘要已变化。");
using var input = new MemoryStream(binary);
var type = AssemblyLoadContext.Default.LoadFromStream(input).GetTypes()
    .Single(t => !t.IsAbstract && typeof(IPolicy).IsAssignableFrom(t));
var policy = (IPolicy)Activator.CreateInstance(type)!;
var kind = policy is IRecords ? "interval" : policy is IFiles ? "filesystem" : throw new InvalidDataException();
var options = new McpServerOptions {
    ServerInfo = new() { Name = policy.Id, Version = $"{policy.ApiVersion}.{kind}.{hash}" }
};
var schema = JsonSerializer.SerializeToElement(new {
    type = "object", required = new[] { "args" },
    properties = new { args = new { type = "object" }, rows = new { type = "array" },
        fields = new { type = "object" }, hashes = new { type = "object" } }
});
options.Handlers.ListToolsHandler = (_, _) => ValueTask.FromResult(new ListToolsResult {
    Tools = policy.Operations.Select(op => new Tool {
        Name = op, Description = $"Evaluate {op}", InputSchema = schema,
        Annotations = new() { ReadOnlyHint = true }
    }).ToList()
});
options.Handlers.CallToolHandler = (request, ct) =>
{
    try
    {
        ct.ThrowIfCancellationRequested();
        var call = request.Params!;
        if (!policy.Operations.Contains(call.Name)) throw new InvalidDataException("未知动作。");
        var data = call.Arguments!;
        var parameters = data["args"];
        T Read<T>(string key) => data[key].Deserialize<T>(JsonSerializerOptions.Web)!;
        object result;
        if (policy is IRecords records)
            result = records.Evaluate(call.Name, parameters, Read<Row[]>("rows"), Read<Dictionary<string,string>>("fields"));
        else if (data.ContainsKey("rows"))
        {
            var hashes = Read<Dictionary<string,string?>>("hashes");
            HashSet<string> need = [];
            var rows = ((IFiles)policy).Filter(call.Name, parameters, Read<List<FileItem>>("rows"), path => {
                if (hashes.TryGetValue(path, out var value)) return value;
                need.Add(path);
                return null;
            });
            result = new { need, rows };
        }
        else result = ((IFiles)policy).Propose(call.Name, parameters);
        return ValueTask.FromResult(new CallToolResult {
            StructuredContent = JsonSerializer.SerializeToElement(new { result }, JsonSerializerOptions.Web),
            Content = [new TextContentBlock { Text = "OK" }]
        });
    }
    catch (Exception e)
    {
        return ValueTask.FromResult(new CallToolResult {
            IsError = true, Content = [new TextContentBlock { Text = e is InvalidDataException ? e.Message : "执行器拒绝请求。" }]
        });
    }
};
await using var server = McpServer.Create(new StdioServerTransport(options), options);
await server.RunAsync();
