using System.Diagnostics;
using System.Globalization;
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
        var main = new Workbench(args.Contains("--smoke"), args.Contains("--measure"), args.Contains("--idle"));
        app.Run(main);
        Environment.ExitCode = main.Result;
    }
}

sealed partial class Workbench : Window
{
    const string Origin = "https://orderly.example/index.html";
    readonly WebView2 view = new();
    readonly CalendarRuntime runtime = new(AppContext.BaseDirectory);
    readonly bool smoke, measure, idle;
    readonly string output = Path.Combine(AppContext.BaseDirectory, "diagnostics");
    bool done, closing, sampled;
    Task? warmup;
    public int Result { get; private set; }

    public Workbench(bool smoke, bool measure, bool idle)
    {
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
            ev.Cancel = true;
            if (closing) return;
            closing = true;
            try { await runtime.DisposeAsync(); }
            catch (Exception ex) { Fail(ex); }
            finally
            {
                view.Dispose();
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
        else MessageBox.Show(this, e.Message, "归序", MessageBoxButton.OK, MessageBoxImage.Error);
        if (!closing) Close();
    }

    async Task StartAsync()
    {
        // Both startup paths are independent until the first agenda read.
        warmup = Task.Run(() => runtime.SwitchAsync(Package.One));
        var profile = Path.Combine(AppContext.BaseDirectory, "profile");
        if (measure && Environment.GetEnvironmentVariable("ORDERLY_FRESH_PROFILE") == "1")
            profile = Path.Combine(AppContext.BaseDirectory, "diagnostics", "profiles", Guid.NewGuid().ToString("N"));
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
        if (closing || e.Source != Origin || e.WebMessageAsJson.Length > 1024) return;
        int id = -1;
        string? op = null;
        try
        {
            using var doc = JsonDocument.Parse(e.WebMessageAsJson);
            var message = doc.RootElement;
            id = message.GetProperty("id").GetInt32();
            op = message.GetProperty("op").GetString();
            var date = DateOnly.ParseExact(message.GetProperty("date").GetString()!, "yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (op == "ready")
            {
                if ((smoke || measure || idle) && !sampled)
                {
                    sampled = true;
                    await DiagnosticsAsync();
                }
                return;
            }
            switch (op)
            {
                case "start": await warmup!; break;
                case "v1": await runtime.SwitchAsync(Package.One); break;
                case "v2": await runtime.SwitchAsync(Package.Two); break;
                case "fault": await runtime.SwitchAsync(Package.Incompatible); break;
                case "unload": await runtime.SwitchAsync(null); break;
                case "read": break;
                default: throw new InvalidOperationException("不支持的操作。");
            }
            var data = runtime.Current == null ? null : await runtime.ReadAsync(date);
            Send(new { id, data, current = runtime.Current });
        }
        catch (Exception ex)
        {
            if (op == "ready") { Fail(ex); return; }
            Send(new { id, error = ex.Message, current = runtime.Current });
        }
    }

    void Send(object value)
    {
        if (!closing && view.CoreWebView2.Source == Origin)
            view.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(value, JsonSerializerOptions.Web));
    }
}
