using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol.Protocol;

namespace Orderly.Runtime;

// One narrowly scoped external write: creating a schedule entry with a local
// per-call approval and an explicit caller-supplied idempotency key. Reachable
// only through the explicit ReadOnlyExport write pilot constructor.
sealed class ScheduleWrite
{
    static readonly string[] Fields = ["title", "start", "end", "place", "category", "notes"];

    readonly ToolHub hub;
    readonly Workspace workspace;
    readonly Route route;
    readonly Func<string, CancellationToken, Task<bool>> approve;
    readonly Func<TimeSpan> timeout;
    readonly Func<bool> available;
    public Tool Tool { get; }

    public ScheduleWrite(ToolHub hub, Workspace workspace, Route route, Func<string, CancellationToken, Task<bool>> approve,
        Func<TimeSpan> timeout, Func<bool> available)
    {
        this.hub = hub;
        this.workspace = workspace;
        this.route = route;
        this.approve = approve;
        this.timeout = timeout;
        this.available = available;
        Tool = BuildTool();
    }

    Tool BuildTool()
    {
        var input = JsonNode.Parse(route.Tool.Input.GetRawText())!.AsObject();
        input["properties"]!["requestId"] = new JsonObject
        {
            ["type"] = "string",
            ["minLength"] = 1,
            ["maxLength"] = 128,
            ["description"] = "调用方生成的一次性请求标识（建议使用 UUID）。相同标识与相同参数重复提交只写入一次。"
        };
        input["required"]!.AsArray().Add("requestId");
        var description = route.Tool.Description +
            "（外部 MCP 试点：仅新建安排；每次实际写入前都需要在本机逐次批准，批准后可在操作记录中撤销。）";
        var inputSchema = JsonSerializer.SerializeToElement(input);
        var outputSchema = JsonSerializer.SerializeToElement(new JsonObject
        {
            ["type"] = "object",
            ["additionalProperties"] = false,
            ["required"] = new JsonArray("requestId", "changeId", "state", "replayed"),
            ["properties"] = new JsonObject
            {
                ["requestId"] = new JsonObject { ["type"] = "string", ["minLength"] = 1, ["maxLength"] = 128 },
                ["changeId"] = new JsonObject { ["type"] = "string", ["minLength"] = 1, ["maxLength"] = 64 },
                ["state"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("done") },
                ["replayed"] = new JsonObject { ["type"] = "boolean" }
            }
        });
        new ToolContract(route.Tool.Name, description, inputSchema, outputSchema, false).Check();
        return new Tool
        {
            Name = route.Tool.Name,
            Description = description,
            InputSchema = inputSchema,
            OutputSchema = outputSchema,
            Annotations = new() { ReadOnlyHint = false, DestructiveHint = false, IdempotentHint = true }
        };
    }

    internal static CallToolResult Error(string text) =>
        new() { IsError = true, Content = [new TextContentBlock { Text = text }] };

    static CallToolResult Reply(JsonObject payload)
    {
        var data = JsonSerializer.SerializeToElement(payload);
        return new() { StructuredContent = data, Content = [new TextContentBlock { Text = data.GetRawText() }] };
    }

    public async Task<CallToolResult> ExecuteAsync(JsonElement args, CancellationToken window, CancellationToken cancel)
    {
        string requestId = "";
        string? changeId = null;
        var claimed = false;
        var succeeded = false;
        try
        {
            if (!available()) return Error("未获授权或工具不可用，未写入。");
            Schema.Validate(Tool.InputSchema, args, true);
            requestId = args.GetProperty("requestId").GetString() ?? "";
            if (requestId.Length is 0 or > 128 || requestId.Any(c => char.IsControl(c) || char.IsWhiteSpace(c)))
                return Error("requestId 无效，未写入。");
            var workspaceArgs = WorkspaceArgs(args);
            var fingerprint = Fingerprint(workspaceArgs);
            var claim = workspace.ClaimExternalWrite(requestId, route.Tool.Name, fingerprint);
            if (claim.Status == ExternalWriteClaim.Replay)
                return Reply(new JsonObject
                {
                    ["requestId"] = requestId, ["changeId"] = claim.ChangeId!,
                    ["state"] = claim.State ?? "done", ["replayed"] = true
                });
            if (claim.Status == ExternalWriteClaim.Conflict) return Error("requestId 已用于不同参数，未写入。");
            if (claim.Status == ExternalWriteClaim.Busy) return Error("相同 requestId 的请求正在处理中，未写入。");
            claimed = true;
            cancel.ThrowIfCancellationRequested();
            if (!available()) return Error("未获授权或工具不可用，未写入。");

            Invocation invocation;
            try
            {
                // Caller "本机桥接" never matches the workspace's UI-only Automatic branch,
                // so an Automatic grant can never skip approveWrite.
                invocation = await hub.Execute("本机桥接", route.Source, route.Tool.Name, route.Version, workspaceArgs, window);
            }
            catch (OperationCanceledException)
            {
                return Error(TimedOut(window, cancel) ? "确认超时，未写入。" : "已取消、断开或撤销，未写入。");
            }
            catch (Exception)
            {
                return Error("安排参数无效或工具不可用，未写入。");
            }

            if (invocation.Result.ValueKind != JsonValueKind.Object ||
                !invocation.Result.TryGetProperty("id", out var idValue) ||
                idValue.GetString() is not string pendingId || pendingId.Length == 0 ||
                !invocation.Result.TryGetProperty("state", out var stateValue) ||
                stateValue.GetString() != "pending")
            {
                if (invocation.Result.ValueKind == JsonValueKind.Object &&
                    invocation.Result.TryGetProperty("id", out var other) && other.GetString() is string orphan)
                    Cancel(orphan);
                return Error("工作区未返回待确认操作，未写入。");
            }
            changeId = pendingId;
            var detail = Detail(requestId, workspaceArgs, invocation.Result);
            bool approved;
            try
            {
                approved = await (approve(detail, window) ?? Task.FromResult(false)).WaitAsync(window);
            }
            catch (OperationCanceledException)
            {
                Cancel(changeId);
                return Error(TimedOut(window, cancel) ? "确认超时，已取消，未写入。" : "已取消、断开或撤销，未写入。");
            }
            catch (Exception)
            {
                Cancel(changeId);
                return Error("本机批准过程失败，未写入。");
            }
            if (!approved)
            {
                Cancel(changeId);
                return Error("未获本机批准，未写入。");
            }
            if (window.IsCancellationRequested || cancel.IsCancellationRequested || !available())
            {
                Cancel(changeId);
                return Error(TimedOut(window, cancel) ? "确认超时，已取消，未写入。" : "已取消、断开或撤销，未写入。");
            }

            var receipt = new ExternalWriteReceipt(requestId, route.Tool.Name, fingerprint, changeId, "done");
            try
            {
                var change = workspace.CommitExternalWrite(receipt, window);
                if (change.State != "done") return Error("操作未完成，未写入。");
            }
            catch (OperationCanceledException)
            {
                return Error(TimedOut(window, cancel) ? "确认超时，已取消，未写入。" : "已取消、断开或撤销，未写入。");
            }
            catch (Exception)
            {
                return Error("操作已失效、冲突或未获授权，未写入。");
            }
            succeeded = true;
            return Reply(new JsonObject
            {
                ["requestId"] = requestId, ["changeId"] = changeId, ["state"] = "done", ["replayed"] = false
            });
        }
        catch (InvalidDataException)
        {
            return Error("参数不符合新建安排契约，未写入。");
        }
        catch (OperationCanceledException)
        {
            return Error("已取消、断开或撤销，未写入。");
        }
        catch (Exception)
        {
            return Error("写入未完成，未写入。");
        }
        finally
        {
            if (changeId != null && !succeeded) Cancel(changeId);
            if (claimed) workspace.ReleaseExternalWrite(requestId);
        }
    }

    static bool TimedOut(CancellationToken window, CancellationToken cancel) =>
        window.IsCancellationRequested && !cancel.IsCancellationRequested;

    void Cancel(string id)
    {
        try { workspace.Cancel(id); } catch { }
    }

    static JsonElement WorkspaceArgs(JsonElement args)
    {
        var node = new JsonObject();
        foreach (var name in Fields)
            if (args.TryGetProperty(name, out var value)) node[name] = value.GetString()!;
        return JsonSerializer.SerializeToElement(node);
    }

    static string Fingerprint(JsonElement workspaceArgs) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(workspaceArgs.GetRawText())));

    static string Detail(string requestId, JsonElement workspaceArgs, JsonElement pending)
    {
        string Field(string name) => Clean(workspaceArgs.TryGetProperty(name, out var value) ? value.GetString() ?? "" : "");
        string Show(string value) => value.Length == 0 ? "（未填写）" : value;
        var lines = new List<string>
        {
            "外部 MCP 客户端请求新建一条安排。",
            "仅本次批准有效；批准后才会写入本机工作区，并可在「操作与恢复」中撤销。",
            "提交前拒绝、超时、撤权或检测到连接断开均不会写入。",
            "",
            "标题：" + Show(Field("title")),
            "开始：" + Field("start"),
            "结束：" + Field("end"),
            "地点：" + Show(Field("place")),
            "分类：" + Show(Field("category")),
            "备注：" + Show(Field("notes")),
            "请求标识：" + Clean(requestId),
        };
        if (pending.TryGetProperty("detail", out var preview) && preview.GetString() is string text)
        {
            var first = text.Split('\n')[0].Trim();
            if (first.StartsWith("注意，有", StringComparison.Ordinal) && first.Contains("条时间重叠", StringComparison.Ordinal))
                lines.Add("提示：" + Clean(first));
        }
        lines.Add("");
        lines.Add("来源：本机桥接 · schedule_create");
        return string.Join("\n", lines);
    }

    static string Clean(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (var c in value.Trim())
        {
            var category = CharUnicodeInfo.GetUnicodeCategory(c);
            builder.Append(char.IsControl(c) || category is UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator
                ? ' ' : c);
        }
        return builder.ToString();
    }
}
