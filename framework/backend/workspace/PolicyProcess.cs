using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Orderly.Contracts;
using System.Diagnostics;
using System.Text.Json;

namespace Orderly.Runtime;

// Each slot serializes its own calls. Only the publishing step takes the store lock.
sealed class PolicyProcess(Process process, McpClient client) : IDisposable
{
    public int? Pid => process.HasExited ? null : process.Id;
    static readonly JsonSerializerOptions Json = JsonSerializerOptions.Web;

    public static PolicyProcess Start(string root, Feature feature, string path, string digest, CancellationToken ct)
    {
        var directory = Path.Combine(root, "workers");
        var info = new ProcessStartInfo(Path.Combine(directory, "Orderly.Worker.exe")) {
            WorkingDirectory = directory, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            ArgumentList = { path, digest }
        };
        info.Environment.Clear();
        foreach (var key in new[] { "SystemRoot", "TEMP", "TMP", "DOTNET_ROOT" })
            if (Environment.GetEnvironmentVariable(key) is string value) info.Environment[key] = value;
        if (Directory.Exists(Path.Combine(root, "runtime"))) info.Environment["DOTNET_ROOT"] = Path.Combine(root, "runtime");
        var proc = Process.Start(info) ?? throw new IOException("无法启动执行器。");
        PolicyProcess? instance = null;
        try
        {
            _ = proc.StandardError.BaseStream.CopyToAsync(Stream.Null);
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(10));
            var transport = new StreamClientTransport(proc.StandardInput.BaseStream, proc.StandardOutput.BaseStream);
            var connection = McpClient.CreateAsync(transport, cancellationToken: deadline.Token).GetAwaiter().GetResult();
            instance = new(proc, connection);
            var tools = connection.ListToolsAsync(new ListToolsRequestParams(), deadline.Token).GetAwaiter().GetResult();
            if (connection.ServerInfo?.Name != feature.Id ||
                connection.ServerInfo.Version != $"1.{feature.Kind}.{digest}" || tools.NextCursor != null ||
                !tools.Tools.Select(t => t.Name).Order().SequenceEqual(feature.Actions.Select(a => a.Op).Order()))
                throw new InvalidDataException("候选身份或动作目录不匹配。");
            if (feature.Kind == "interval")
            {
                var rows = instance.Call("list", new { args = new {}, rows = Array.Empty<Row>(), fields = feature.Fields }, deadline.Token);
                if (rows.GetArrayLength() != 0) throw new InvalidDataException("读取探针失败。");
            }
            else if (instance.Filter("list", new {}, [], _ => throw new InvalidDataException(), deadline.Token).Count != 0)
                throw new InvalidDataException("列表探针失败。");
            return instance;
        }
        catch { if (instance == null) Stop(proc); else instance.Dispose(); throw; }
    }

    public JsonElement Call(string name, object payload, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(20));
        var request = new CallToolRequestParams { Name = name, Arguments =
            JsonSerializer.SerializeToElement(payload, Json).EnumerateObject().ToDictionary(p => p.Name, p => p.Value) };
        var reply = client.CallToolAsync(request, deadline.Token).GetAwaiter().GetResult();
        if (reply.IsError == true)
            throw new InvalidDataException(reply.Content.OfType<TextContentBlock>().FirstOrDefault()?.Text ?? "执行器拒绝请求。");
        return reply.StructuredContent!.Value.GetProperty("result").Clone();
    }

    public List<FileItem> Filter(string op, object args, List<FileItem> rows, Func<string,string?> digest, CancellationToken ct)
    {
        Dictionary<string,string?> hashes = [];
        JsonElement Run() => Call(op, new { args, rows, hashes }, ct);
        var reply = Run();
        var need = reply.GetProperty("need").Deserialize<string[]>()!;
        if (need.Length != 0)
        {
            var allowed = rows.Where(r => !r.Folder).Select(r => r.Path).ToHashSet();
            foreach (var path in need)
            {
                ct.ThrowIfCancellationRequested();
                if (op != "duplicates" || !allowed.Contains(path)) throw new InvalidDataException("摘要超出读取范围。");
                hashes.Add(path, digest(path));
            }
            reply = Run();
            if (reply.GetProperty("need").GetArrayLength() != 0) throw new InvalidDataException("重复请求摘要。");
        }
        return reply.GetProperty("rows").Deserialize<List<FileItem>>(Json)!;
    }

    static void Stop(Process proc)
    {
        using (proc)
        {
            proc.StandardInput.Close();
            if (!proc.WaitForExit(700)) { proc.Kill(true); proc.WaitForExit(); }
        }
    }

    public void Dispose()
    {
        try { Stop(process); }
        finally { client.DisposeAsync().AsTask().GetAwaiter().GetResult(); }
    }
}
