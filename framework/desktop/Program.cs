using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Orderly.Runtime;

namespace Orderly.Desktop;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        var app = new Application();
        var main = new Workbench(args.Contains("--smoke"), args.Contains("--measure"), args.Contains("--idle"), args.Contains("--safe-mode"));
        app.Run(main);
        Environment.ExitCode = main.Result;
    }
}

sealed partial class Workbench : Window
{
    const string Origin = "https://orderly.example/index.html";
    WebView2 view = new();
    ToolHub hub = new();
    DeepSeek cloud = null!;
    readonly List<ModuleDefinition> extras = [];
    ModuleDefinition? definition;
    ModuleRuntime? runtime;
    object? Descriptor => definition is null ? null : new { definition.Id, definition.Title,
        definition.ViewLabel, definition.Description, definition.Editions, definition.Tool, definition.AdditionalTools };
    readonly bool smoke, measure, idle;
    bool safeMode;
    readonly string output = Environment.GetEnvironmentVariable("ORDERLY_DIAGNOSTICS") ??
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Orderly2", "diagnostics");
    bool done, closing, sampled;
    Task? warmup;
    public int Result { get; private set; }

    public Workbench(bool smoke, bool measure, bool idle, bool safeMode)
    {
        this.safeMode = safeMode;
        PreviewKeyDown += (_, e) => {
            if (e.Key == System.Windows.Input.Key.F12 && System.Windows.Input.Keyboard.Modifiers ==
                (System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Shift))
            {
                e.Handled = true;
                if (!released && view.CoreWebView2 != null && !changing && Approve("以安全模式重新加载内置外观？未保存的表单会丢失。已安装的外观将暂停。"))
                {
                    this.safeMode = true;
                    hub.Workspace!.Preferences(null);
                    view.Reload();
                }
            }
        };
        StateChanged += (_,_) =>
        {
            if (!closing && !released && view.CoreWebView2?.Source == Origin)
                _ = view.CoreWebView2.ExecuteScriptAsync(WindowState == WindowState.Minimized
                    ? "document.body.classList.add('minimized')" : "document.body.classList.remove('minimized')");
        };
        this.smoke = smoke;
        this.measure = measure;
        this.idle = idle;
        Width = 1160; Height = 800; MinHeight = 640; MinWidth = 920;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        if (smoke || measure || idle)
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = SystemParameters.VirtualScreenLeft - Width - 100;
            ShowInTaskbar = false;
            ShowActivated = false;
        }
        Title = "归序   ·   Orderly 2.0";
        Content = view;
        Loaded += async (_, _) =>
        {
            try { await StartAsync(); }
            catch (Exception e) { Fail(e); }
        };
        Closing += async (_, ev) =>
        {
            if (done) return;
            if (!quitting && !closing && Result==0 && !TestRun && !safeMode && HideToTray()) { ev.Cancel=true; ArmRelease(); return; }
            ev.Cancel = true;
            if (closing) return;
            closing = true;
            idleTimer.Stop();
            try
            {
                DisposeEntry();
                await RevokeAsync();
                await hub.DisposeAsync();
                if (restoreFile != null)
                {
                    var preserved = await Task.Run(() => Workspace.RestoreBackup(profileHome, restoreFile));
                    MessageBox.Show(this, "已还原数据库。重新启动归序后请重新授权。还原前副本位于\n" + preserved, "归序");
                }
            }
            catch (Exception ex) { Fail(ex); }
            finally
            {
                if (!released) view.Dispose();
                done = true;
                _ = Dispatcher.InvokeAsync(Close);
            }
        };
    }

    void Fail(Exception e)
    {
        Result = 1;
        if (smoke || measure || idle)
        {
            Directory.CreateDirectory(output);
            File.AppendAllText(Path.Combine(output, "error.log"), e + Environment.NewLine);
        }
        else MessageBox.Show(this, e.Message + "\n\n" +
            "诊断代码  " + e.GetType().Name + " · " + build +
            "\n请检查是否已有归序实例、程序文件是否完整及 WebView2 运行环境。可尝试以 --safe-mode 启动。请保留原资料目录。",
            "归序 · 启动或运行失败", MessageBoxButton.OK, MessageBoxImage.Error);
        if (!closing) Close();
    }

    async Task StartAsync()
    {
        var home = smoke || measure || idle ? output : Environment.GetEnvironmentVariable("ORDERLY_HOME") ??
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Orderly2");
        hub = new() { Workspace = new(home, AppContext.BaseDirectory, safeMode) };
        var target = hub.Workspace.EntryTarget;
        SetEntryTarget(target?.Id, target?.Label);
        LoadSystem(home);
        cloud = new(hub);
        Environment.SetEnvironmentVariable("DEEPSEEK_API_KEY", null, EnvironmentVariableTarget.Process);
        var manifest = Path.Combine(AppContext.BaseDirectory, "builtin.json");
        try
        {
            if (File.Exists(manifest))
            {
                definition = ModuleDefinition.Load(manifest);
                runtime = new ModuleRuntime(AppContext.BaseDirectory, definition);
                hub.Register(definition.Id, runtime);
                warmup = Task.Run(() => runtime.SwitchAsync(new(definition.Editions[0])));
            }
        }
        catch (Exception ex) { warmup = Task.FromException(ex); }
        var extraPath = Path.Combine(AppContext.BaseDirectory, "builtins");
        if (Directory.Exists(extraPath))
        {
            foreach (var path in Directory.GetFiles(extraPath, "*.json"))
            {
                var builtIn = ModuleDefinition.Load(path);
                hub.Register(builtIn.Id, new ModuleRuntime(AppContext.BaseDirectory, builtIn));
                extras.Add(builtIn);
            }
        }
        profileHome = home;
        idleTimer.Tick += CheckIdle;
        idleTimer.Start();
        await OpenWebAsync();
    }

    async Task OpenWebAsync()
    {
        var profile = Path.Combine(profileHome, "webview");
        if (measure && Environment.GetEnvironmentVariable("ORDERLY_FRESH_PROFILE") == "1")
            profile = Path.Combine(output, "profiles", Guid.NewGuid().ToString("N"));
        var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: profile);
        if (closing) return;
        await view.EnsureCoreWebView2Async(environment);
        if (closing) return;
        var web = view.CoreWebView2;
        web.Settings.AreHostObjectsAllowed = false;
        web.Settings.AreDefaultContextMenusEnabled = false;
        web.Settings.IsStatusBarEnabled = false;
        web.Settings.AreDevToolsEnabled = false;
        web.SetVirtualHostNameToFolderMapping("orderly.example", Path.Combine(AppContext.BaseDirectory, "ui"),
            CoreWebView2HostResourceAccessKind.Deny);
        web.NavigationStarting += (_, e) => e.Cancel = e.Uri != Origin;
        web.NewWindowRequested += (_, e) => e.Handled = true;
        web.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
        web.DownloadStarting += (_, e) => e.Cancel = true;
        web.WebMessageReceived += OnMessage;
        web.Navigate(Origin);
        if (smoke || measure || idle)
        {
            await Task.Delay(20000);
            if (!closing && !sampled) Fail(new TimeoutException("未收到首屏就绪事件。"));
        }
    }

    async void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (closing || released || e.Source != Origin || e.WebMessageAsJson.Length > 65536) return;
        int id = -1;
        string? op = null;
        try
        {
            using var doc = JsonDocument.Parse(e.WebMessageAsJson);
            var message = doc.RootElement;
            id = message.GetProperty("id").GetInt32();
            op = message.GetProperty("op").GetString();
            lastUse = DateTime.UtcNow;
            if (op == "ready")
            {
                RefreshEntry();
                if (wakePage is string page)
                {
                    wakePage = null;
                    Send(new { navigate=page });
                }
                if ((smoke || measure || idle) && !sampled)
                {
                    sampled = true;
                    await DiagnosticsAsync();
                }
                return;
            }
            object? data = null;
            if (op == "start")
            {
                if (warmup != null) await warmup;
            }
            else if (op is "switch" or "fault" or "unload" or "read")
            {
                if (runtime == null || definition == null) throw new InvalidOperationException("没有可用的内置模块。");
                switch (op)
                {
                    case "switch": await runtime.SwitchAsync(new(message.GetProperty("version").GetString()!)); break;
                    case "fault": await runtime.SwitchAsync(new(definition.Editions[0], DiagnosticMode.Incompatible)); break;
                    case "unload": await runtime.SwitchAsync(null); break;
                    case "read":
                        var name = message.GetProperty("tool").GetString()!;
                        if (name != definition.Tool && definition.AdditionalTools?.Contains(name) != true)
                            throw new InvalidOperationException("工具未开放。");
                        data = await hub.ExecuteAsync(definition.Id, name,
                            message.GetProperty("generation").GetInt64().ToString(), message.GetProperty("args"));
                        break;
                }
                if (op != "read" && export?.Source == definition.Id) await RevokeAsync();
            }
            else data = await ManageAsync(op, message);
            Send(new { id, data, features = op == "start" ? hub.Workspace?.Features : null, current = runtime?.Current, definition = Descriptor });
        }
        catch (Exception ex)
        {
            if (op == "ready") { Fail(ex); return; }
            Send(new { id, error = SafeMessage(ex), current = runtime?.Current, definition = Descriptor });
        }
    }

    void Send(object value)
    {
        if (!closing && !released && view.CoreWebView2?.Source == Origin)
            view.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(value, JsonSerializerOptions.Web));
    }
}
