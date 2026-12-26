using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Orderly.Runtime;

namespace Orderly.Desktop;

sealed partial class Workbench
{
    ReadOnlyExport? export;
    readonly Dictionary<int, CancellationTokenSource> calls = new();
    bool changing;

    static string SafeMessage(Exception error) => error switch
    {
        OperationCanceledException => "操作已取消或超时。",
        InvalidDataException or UnauthorizedAccessException => error.Message,
        InvalidOperationException => "操作不可用，工具或版本可能已变化，请刷新。",
        _ => "请求失败，请核对地址、服务状态、授权和参数。"
    };

    object Dashboard() => new
    {
        samples = extras.Concat(definition == null ? [] : new[] { definition })
            .ToDictionary(d => d.Id + "/" + d.Tool, d => d.Probe),
        routes = hub.Routes().Where(r => !hub.Workspace!.Owns(r.Source)).ToArray(), services = hub.Services, history = hub.History,
        modules = extras.Select(d => new { d.Id, d.Title, d.Description, d.Editions,
            current = hub.Module(d.Id).Current }).ToArray(),
        sharing = export == null ? null : new { export.Source, export.Name, export.State }
    };

    bool Approve(string message) => !closing && MessageBox.Show(this, message, "归序 · 本机授权",
        MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;

    string? Authorize(ServiceConfig config)
    {
        Online();
        config.Check();
        if (config.Kind == "stdio")
        {
            if (!Approve($"启动外部程序 {config.Id}？\n\n{config.Target}\n参数 {JsonSerializer.Serialize(config.Arguments)}\n\n程序以你的当前账户权限运行，可以直接访问文件和网络。仅运行你信任的程序。"))
                throw new OperationCanceledException();
            return null;
        }
        string address = new Uri(config.Target).AbsoluteUri;
        if (!Approve($"连接 {config.Id} 并获取工具目录？\n\n{address}\n\n该服务的工具需要另外审核。"))
            throw new OperationCanceledException();
        if (!address.StartsWith("https://", StringComparison.Ordinal)) return null;
        var dialog = new Window { Owner = this, Title = "归序 · HTTPS 连接", Width = 500,
            SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var panel = new StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(new TextBlock { Text = $"仅向此服务发送临时 Bearer 令牌，匿名访问请留空。\n{address}",
            TextWrapping = TextWrapping.Wrap });
        var password = new PasswordBox { Margin = new Thickness(0, 12, 0, 12), MaxLength = 4096 };
        panel.Children.Add(password);
        var button = new Button { Content = "连接", IsDefault = true, Padding = new Thickness(8) };
        button.Click += (_, _) => dialog.DialogResult = true;
        panel.Children.Add(button);
        dialog.Content = panel;
        if (dialog.ShowDialog() != true) throw new OperationCanceledException();
        return password.Password.Length == 0 ? null : password.Password;
    }

    async Task RevokeAsync()
    {
        var previous = export;
        export = null;
        if (previous != null) await previous.DisposeAsync();
    }

    void ShowPairing(string pairing)
    {
        var command = Path.Combine(AppContext.BaseDirectory, "Orderly.McpBridge.exe");
        var snippet = JsonSerializer.Serialize(new { mcpServers = new { orderly = new {
            command, env = new { ORDERLY_PAIR = pairing }
        } } }, new JsonSerializerOptions { WriteIndented = true });
        var dialog = new Window { Owner = this, Title = "归序 · 一次性连接配置", Width = 660,
            SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var panel = new StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(new TextBlock { Text = "复制到可信客户端后关闭本窗口。配对码两分钟内仅可用一次。\n连接时仍需确认。勿公开配置，断开后请删除配对码。", TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(new TextBox { Text = snippet, IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 12, 0, 0), Padding = new Thickness(10) });
        dialog.Content = panel;
        dialog.ShowDialog();
    }

    async Task<object> ManageAsync(string? op, JsonElement message)
    {
        string Field(string name) => message.GetProperty(name).GetString() ?? throw new InvalidDataException("缺少参数。");
        Route Selected() => hub.Resolve(Field("source"), Field("tool"), Field("version"));
        if (op == "dashboard") return Dashboard();
        if (op == "cancel")
        {
            if (calls.TryGetValue(message.GetProperty("requestId").GetInt32(), out var cts)) cts.Cancel();
            return new { };
        }
        if (op is "invoke" or "simulate")
        {
            var id = message.GetProperty("id").GetInt32();
            using var cancel = new CancellationTokenSource();
            calls.Add(id, cancel);
            try
            {
                var selected = Selected();
                if (!selected.Builtin) Online();
                var args = message.GetProperty("args");
                if (op == "invoke")
                    return (await hub.ExecuteAsync(selected.Source, selected.Tool.Name, selected.Version, args, cancel.Token)).Result;
                var format = Field("format");
                var session = hub.Model();
                var request = format == "function"
                    ? JsonSerializer.SerializeToElement(new { id = $"test-{id}", type = "function",
                        function = new { name = selected.Alias, arguments = args.GetRawText() } })
                    : JsonSerializer.SerializeToElement(new { id = $"test-{id}", name = selected.Alias, arguments = args });
                return await session.RespondAsync(format, request, cancel.Token);
            }
            finally { calls.Remove(id); }
        }
        if (op == "desk") return await DeskAsync(message);
        if (changing) throw new InvalidOperationException();
        changing = true;
        try
        {
            switch (op)
            {
                case "module":
                    var module = extras.Single(d => d.Id == Field("source"));
                    var version = Field("version");
                    await hub.Module(module.Id).SwitchAsync(version == "" ? null : new Package(version));
                    if (export?.Source == module.Id) await RevokeAsync();
                    break;
                case "connect":
                    var config = message.GetProperty("config").Deserialize<ServiceConfig>(JsonSerializerOptions.Web)!;
                    await hub.ConnectAsync(config, Authorize(config));
                    break;
                case "reconnect":
                    var stored = hub.Config(Field("source"));
                    await hub.ReconnectAsync(stored.Id, Authorize(stored));
                    break;
                case "disable": case "remove":
                    await hub.DisconnectAsync(Field("source"), op == "remove");
                    break;
                case "grant":
                    var tool = Selected();
                    var allow = message.GetProperty("enable").GetBoolean();
                    if (allow && !Approve($"允许界面、规则及模型使用此工具？\n\n{tool.Source} / {tool.Tool.Name}\n{hub.Config(tool.Source).Target}\n\n仅当你已确认工具确实只读时授权。服务自述无法保证安全。"))
                        throw new OperationCanceledException();
                    hub.Grant(tool, allow);
                    break;
                case "export":
                    var route = Selected();
                    if (!route.Builtin || !Approve($"创建一次性配对？\n\n{route.Source} / {route.Tool.Name}\n客户端可在连接期间读取该工具返回的全部示例字段。旧连接将关闭。"))
                        throw new OperationCanceledException();
                    await RevokeAsync();
                    export = new(hub, route, AppContext.BaseDirectory, pid => Dispatcher.InvokeAsync(() =>
                        Approve($"允许本机桥接进程 {pid} 读取 {route.Source} / {route.Tool.Name}？\n\n无法验证上游应用身份。仅在你刚主动连接时允许。")).Task);
                    ShowPairing(export.Pairing);
                    break;
                case "revoke": await RevokeAsync(); break;
                default: throw new InvalidDataException("未知操作。");
            }
            return Dashboard();
        }
        finally { changing = false; }
    }
}
