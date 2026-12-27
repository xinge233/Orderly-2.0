using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Orderly.Runtime;

namespace Orderly.Desktop;

sealed partial class Workbench
{
    bool Review(string title, string detail, CancellationToken cancellation = default)
    {
        if (closing) return false;
        var window = new Window { Title = "归序 · " + title, Owner = this, Width = 610, Height = 470,
            WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var panel = new DockPanel { Margin = new Thickness(20) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        DockPanel.SetDock(buttons, Dock.Bottom);
        var yes = new Button { Content = "确认" + title, Padding = new Thickness(16,8,16,8), Margin = new Thickness(10,14,0,0) };
        yes.Click += (_,_) => window.DialogResult = true;
        buttons.Children.Add(new Button { Content = "取消", IsCancel = true, Padding = yes.Padding, Margin = yes.Margin });
        buttons.Children.Add(yes);
        panel.Children.Add(buttons);
        panel.Children.Add(new TextBox { Text = detail, IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(14), FontSize = 15 });
        window.Content = panel;
        if (cancellation.IsCancellationRequested) return false;
        using var registration = cancellation.Register(()=>Dispatcher.BeginInvoke(new Action(()=>{if(window.IsVisible)window.Close();})));
        return window.ShowDialog() == true && !cancellation.IsCancellationRequested;
    }

    async Task<object> DeskAsync(JsonElement message)
    {
        string Field(string name) => message.GetProperty(name).GetString() ?? throw new InvalidDataException("缺少参数。");
        var ws = hub.Workspace!;
        var action = Field("action");
        object State() => new {
            settings.Offline, ws.Root, ws.Packages, ws.Backends, ws.History, cloud.Configured, model = DeepSeek.Model,
            tools = ws.Tools.Select(c => new { c.Source, c.Tool.Name, c.Tool.Description, c.Risk, c.Access }).ToArray()
        };
        if (action == "appearance") return ws.Appearance(safeMode);
        if (action == "preferences")
        {
            if (!safeMode) ws.Preferences(message.GetProperty("value"));
            return new { };
        }
        if (action == "state") return State();
        if (action == "system") return SystemState();
        if (action == "entryStyle")
        {
            if (System.Text.RegularExpressions.Regex.IsMatch(Field("accent"), @"\A#[a-fA-F0-9]{6}\z")) accent=Field("accent");
            reduceEntry=message.GetProperty("reduce").GetBoolean();
            RefreshEntry();
            return new {};
        }
        if (action is "call" or "rule")
        {
            var request = message.GetProperty("id").GetInt32();
            using var operation = new CancellationTokenSource();
            calls.Add(request, operation);
            try
            {
                var tool = ws.Tools.Single(c => c.Source == Field("source") && c.Op == Field("operation"));
                if (action=="rule")
                {
                    if (tool.Risk>1 || tool.Risk==1 && tool.Tool.Name!=ws.LocalCreate) throw new UnauthorizedAccessException("此操作不支持本地指令。");
                    return (await hub.RuleAsync(tool.Source,tool.Tool.Name,tool.Version,message.GetProperty("args"),operation.Token)).Result;
                }
                return (await hub.ExecuteAsync(tool.Source, tool.Tool.Name, tool.Version, message.GetProperty("args"), operation.Token)).Result;
            }
            finally { calls.Remove(request); }
        }
        if (changing) throw new InvalidOperationException();
        changing = true;
        var id = message.GetProperty("id").GetInt32();
        using var cancel = new CancellationTokenSource();
        calls.Add(id, cancel);
        try
        {
            await System.Windows.Threading.Dispatcher.Yield();
            switch (action)
            {
                case "option": await SetOption(Field("key"),message.GetProperty("enable").GetBoolean()); return SystemState();
                case "report": return SystemState(SaveReport());
                case "github": case "localPackage":
                    return SystemState(await UpdateAsync(action=="localPackage",action=="localPackage" ? Field("digest") : "",cancel.Token));
                case "shareCreate": await ShareCreateAsync(); return SystemState();
                case "stopCreate": if (export?.IsWrite==true) await RevokeAsync(); return SystemState();
                case "root":
                    var folder = new OpenFolderDialog { Title = "选择本地工作目录" };
                    if (folder.ShowDialog(this) != true ||
                        !Review("授权目录", $"允许文件工具读取此目录及其子目录。写入根据工具策略另行确认。\n\n{folder.FolderName}"))
                        throw new OperationCanceledException();
                    ws.AuthorizeRoot(folder.FolderName);
                    break;
                case "clearRoot": ws.AuthorizeRoot(null); break;
                case "access":
                    var cap = ws.Tools.Single(c => c.Tool.Name == Field("tool"));
                    var access = message.GetProperty("access").Deserialize<Access>(JsonSerializerOptions.Web)!;
                    if (!Review("修改权限", $"{cap.Tool.Name} · R{cap.Risk} · {cap.Tool.Description}\n\n" +
                        $"工具启用  {access.Enabled}\n允许模型调用  {access.Model}\n界面新增免确认  {access.Automatic}\n模型写入仍需确认。"))
                        throw new OperationCanceledException();
                    ws.SetAccess(cap.Tool.Name, access);
                    if (!access.Enabled && export?.Name==cap.Tool.Name) await RevokeAsync();
                    break;
                case "confirm":
                    var change = Field("change");
                    return await Task.Run(() => ws.Confirm(change, c => Dispatcher.Invoke(() =>
                        Review("执行", $"{c.Tool} · 来源 {c.Caller}\n{c.Id}\n\n{c.Detail}\n\n执行后可从操作与恢复中撤销，后续修改可能阻止恢复。")), cancel.Token));
                case "discard": return ws.Cancel(Field("change"));
                case "undo": return ws.Undo(Field("change"));
                case "recover": return await Task.Run(() => ws.Reconcile(Field("change")));
                case "ask": Online(); return await cloud.AskAsync(Field("prompt"), s => Review("发送",s), cancel.Token);
                case "installTheme":
                    if (safeMode) throw new InvalidDataException("安全模式已禁用外部主题。");
                    var theme = new OpenFileDialog { Filter = "归序主题|*.orderly-theme", CheckFileExists = true };
                    if (theme.ShowDialog(this) != true) throw new OperationCanceledException();
                    ws.InstallTheme(theme.FileName, s => Review("安装主题",s));
                    return ws.Appearance();
                case "disableTheme": case "enableTheme": case "removeTheme":
                    if (safeMode) throw new InvalidDataException("安全模式已禁用外部主题。");
                    ws.ChangeTheme(Field("theme"), action, s => Review(action=="removeTheme"?"卸载主题":"启用主题",s));
                    return ws.Appearance();
                case "backup":
                    return SystemState("已创建工作区备份 " + await Task.Run(ws.Backup));
                case "restore":
                    if (TestRun || calls.Count != 1 || export != null) throw new InvalidOperationException("请先结束进行中的请求和配对。");
                    var restore = new OpenFileDialog { Filter="工作区备份|*.orderly-backup", CheckFileExists=true };
                    if (restore.ShowDialog(this) != true || !Review("还原并退出",
                        "将关闭归序，未保存的草稿会丢失。程序会先保留当前数据库，再还原同一资料目录的备份。\n" +
                        "不会恢复实际文件或执行授权。文件与旧记录可能不一致，请核对后再操作。\n" + restore.FileName))
                        throw new OperationCanceledException();
                    restoreFile = restore.FileName;
                    quitting = true;
                    _ = Dispatcher.BeginInvoke(new Action(Close));
                    return SystemState("正在关闭工作区");
                case "replaceBackend": case "resetBackend":
                    if (safeMode) throw new InvalidDataException("安全模式不允许替换后端。");
                    var backend = Field("source");
                    string? path = null;
                    if (action == "replaceBackend")
                    {
                        var picker = new OpenFileDialog { Filter = "可信本机后端|*.orderly-backend", CheckFileExists = true };
                        if (picker.ShowDialog(this) != true) throw new OperationCanceledException();
                        path = picker.FileName;
                    }
                    await ws.ReplaceBackendAsync(backend, path, s => Review("替换后端", s), cancel.Token);
                    if (export?.Source == backend) await RevokeAsync();
                    break;
                case "install":
                    Online();
                    var file = new OpenFileDialog { Filter = "归序模块|*.orderly", CheckFileExists = true };
                    if (file.ShowDialog(this) != true) throw new OperationCanceledException();
                    await ws.InstallAsync(file.FileName, s => Review("安装",s));
                    break;
                case "enable": Online(); await ws.EnableAsync(Field("source"), s => Review("启用",s)); break;
                case "stop": case "uninstall":
                    var source = Field("source");
                    if (action == "uninstall" && !Approve($"卸载 {source}？将保留版本文件与恢复记录。"))
                        throw new OperationCanceledException();
                    await ws.DisableAsync(source, action == "uninstall");
                    break;
                default: throw new InvalidDataException("未知操作。");
            }
            return State();
        }
        finally { calls.Remove(id); changing = false; }
    }
}
