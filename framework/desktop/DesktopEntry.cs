#nullable enable
// 归序 2.0 · P4 桌面原生入口：悬浮球、快捷面板、托盘菜单、关闭驻留与退出协调。
// 只使用自己的类型名（统一 Entry 前缀）；需要 WinForms 的地方全部显式走 Forms./Drawing. 别名。
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;
using Application = System.Windows.Application;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Button = System.Windows.Controls.Button;
using ButtonBase = System.Windows.Controls.Primitives.ButtonBase;
using Color = System.Windows.Media.Color;
using ContextMenu = System.Windows.Controls.ContextMenu;
using Control = System.Windows.Controls.Control;
using Cursors = System.Windows.Input.Cursors;
using FontFamily = System.Windows.Media.FontFamily;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Key = System.Windows.Input.Key;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using MenuItem = System.Windows.Controls.MenuItem;
using MouseButtonEventArgs = System.Windows.Input.MouseButtonEventArgs;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using Orientation = System.Windows.Controls.Orientation;
using Point = System.Windows.Point;
using ToolTip = System.Windows.Controls.ToolTip;
using VerticalAlignment = System.Windows.VerticalAlignment;

namespace Orderly.Desktop;

sealed partial class Workbench
{
    // ───────────── 对外契约（由宿主调用，全部在 UI 线程生效；跨线程调用会自动投递） ─────────────

    /// <summary>
    /// 应用入口设置：是否显示悬浮球、是否启用托盘与关闭驻留、主题强调色（#RGB/#RRGGBB，非法值回退内置青色）、是否减少动效。
    /// 可重复调用以刷新主题；默认全关，未开启时不创建任何窗口、图标或事件订阅。退出请求发出后忽略设置。
    /// </summary>
    public void ConfigureEntry(bool floating, bool resident, string accent, bool reduce)
    {
        if (!Dispatcher.CheckAccess())
        {
            EntryOnUi(() => ConfigureEntry(floating, resident, accent, reduce));
            return;
        }
        if (entryDisposed || entryExiting || Dispatcher.HasShutdownStarted) return;
        var color = EntryParseAccent(accent);
        bool accentChanged = color != entryAccent;
        if (!floating || !entryFloating) entryDismissed = false; // “隐藏悬浮球”是本地临时隐藏，设置关→开可恢复
        entryFloating = floating;
        entryResident = resident;
        entryReduce = reduce;
        entryAccent = color;
        EnsureEntryEvents();
        ApplyEntryTheme(refreshTrayIcon: accentChanged);
        UpdateEntryVisibility();
    }

    /// <summary>
    /// 供主窗口 Closing 调用：驻留开启且未请求退出时隐藏主窗口并返回 true（调用方应设置 e.Cancel = true）。
    /// 其余情况返回 false，让关闭继续。会话注销/关机以及托盘“退出归序”之后恒为 false。
    /// </summary>
    public bool HideToTray()
    {
        if (entryDisposed || entryExiting || !entryResident || !Dispatcher.CheckAccess()) return false;
        EntryStopBallSlide();
        CloseEntryPanel(false);
        if (IsVisible) Hide();
        return true;
    }

    /// <summary>完全退出前调用：隐藏并释放托盘图标、菜单、悬浮球、快捷面板、动画与所有系统事件订阅。可重复调用。</summary>
    public void DisposeEntry()
    {
        if (entryDisposed) return;
        if (!Dispatcher.CheckAccess())
        {
            EntryOnUi(DisposeEntry);
            return;
        }
        if (entryDisposed) return;
        entryDisposed = true;
        entryExiting = true;
        entryLocked = false;
        EntryStopBallSlide();
        UnhookEntryEvents();

        var panel = entryPanel;
        NullEntryPanel();
        if (panel != null) { try { panel.Close(); } catch (Exception) { } }
        var ball = entryBall;
        NullEntryBall();
        if (ball != null) { try { ball.Close(); } catch (Exception) { } }

        var tray = entryTray;
        entryTray = null;
        if (tray != null)
        {
            try { tray.Visible = false; } catch (Exception) { }
            try { tray.ContextMenuStrip = null; } catch (Exception) { }
            try { tray.Dispose(); } catch (Exception) { }
        }
        var menu = entryTrayMenu;
        entryTrayMenu = null;
        try { menu?.Dispose(); } catch (Exception) { }
        try { entryTrayIcon?.Dispose(); } catch (Exception) { }
        entryTrayIcon = null;
        try { entryTrayBoldFont?.Dispose(); } catch (Exception) { }
        entryTrayBoldFont = null;
    }

    // ───────────── 状态与常量 ─────────────

    const double EntryBallSize = 48;        // 可见球直径（DIP）
    const double EntryBallMargin = 10;      // 阴影留白（DIP），窗口边长 = 球 + 2×留白
    const double EntryBallWindow = EntryBallSize + EntryBallMargin * 2;
    const double EntryPanelWidth = 236;     // 面板可见宽度（DIP）
    const double EntryPanelShadow = 12;     // 面板阴影留白（DIP）
    const double EntryPanelGap = 8;         // 面板与球的间隙（DIP）
    const int SWP_NOSIZE = 0x0001, SWP_NOZORDER = 0x0004, SWP_NOACTIVATE = 0x0010;
    const uint MONITOR_DEFAULTTONEAREST = 2;

    static readonly Color EntryDefaultAccent = Color.FromRgb(0x11, 0x68, 0x5E);
    static readonly Color EntrySurfaceColor = Color.FromRgb(0xFB, 0xFD, 0xFC);
    static readonly Color EntryLineColor = Color.FromRgb(0xDB, 0xE7, 0xE3);
    static readonly Color EntryInkColor = Color.FromRgb(0x12, 0x28, 0x24);
    static readonly Color EntryMutedColor = Color.FromRgb(0x5F, 0x76, 0x71);
    static readonly Color EntryDarkInkColor = Color.FromRgb(0x0C, 0x1F, 0x1C);
    static readonly FontFamily EntryFont = new("Microsoft YaHei UI, Microsoft YaHei, Segoe UI");

    // 设置
    bool entryFloating, entryResident, entryReduce, entryDismissed, entryLocked, entryExiting, entryDisposed, entryEventsHooked;
    Color entryAccent = EntryDefaultAccent, entryOnAccent = Colors.White;
    Application? entryApp;

    // 主题画刷：随强调色就地改色，已构建的控件无需重建
    readonly SolidColorBrush entryBrushAccent = new(EntryDefaultAccent);
    readonly SolidColorBrush entryBrushAccentHover = new(EntryDefaultAccent);
    readonly SolidColorBrush entryBrushAccentPressed = new(EntryDefaultAccent);
    readonly SolidColorBrush entryBrushAccentDeep = new(EntryDefaultAccent);
    readonly SolidColorBrush entryBrushOnAccent = new(Colors.White);
    readonly SolidColorBrush entryBrushAccentSoft = new(EntrySurfaceColor);
    readonly SolidColorBrush entryBrushAccentSoftHover = new(EntrySurfaceColor);
    readonly SolidColorBrush entryBrushInk = new(EntryInkColor);
    readonly SolidColorBrush entryBrushMuted = new(EntryMutedColor);
    readonly SolidColorBrush entryBrushSurface = new(EntrySurfaceColor);
    readonly SolidColorBrush entryBrushLine = new(EntryLineColor);
    readonly SolidColorBrush entryBrushBallOutline = new(Colors.White);
    readonly SolidColorBrush entryBrushBallRim = new(Colors.White);

    // 悬浮球
    Window? entryBall;
    Grid? entryBallRoot, entryBallBody;
    Ellipse? entryBallFocusRing;
    LinearGradientBrush? entryBallGradient;
    ContextMenu? entryBallMenu;
    bool entryBallPressing, entryBallDragged;
    Point entryBallPressAt;
    DispatcherTimer? entryBallSlide;

    // 快捷面板
    Window? entryPanel;
    Button? entryHomeButton, entryScheduleButton, entryAssistantButton, entryHideButton, entryExitButton;
    readonly List<Button> entryPanelOrder = new();
    bool entryPanelHiding;

    // 托盘
    Forms.NotifyIcon? entryTray;
    Forms.ContextMenuStrip? entryTrayMenu;
    Drawing.Icon? entryTrayIcon;
    Drawing.Font? entryTrayBoldFont;

    // ───────────── 生命周期与事件 ─────────────

    void EnsureEntryEvents()
    {
        if (entryEventsHooked) return;
        entryEventsHooked = true;
        Closed += EntryOnMainClosed;
        SystemEvents.SessionSwitch += EntryOnSessionSwitch;
        SystemEvents.DisplaySettingsChanged += EntryOnDisplayChanged;
        SystemParameters.StaticPropertyChanged += EntryOnSystemParametersChanged;
        entryApp = Application.Current;
        if (entryApp != null) entryApp.SessionEnding += EntryOnSessionEnding;
    }

    void UnhookEntryEvents()
    {
        if (!entryEventsHooked) return;
        entryEventsHooked = false;
        try { Closed -= EntryOnMainClosed; } catch (Exception) { }
        try { SystemEvents.SessionSwitch -= EntryOnSessionSwitch; } catch (Exception) { }
        try { SystemEvents.DisplaySettingsChanged -= EntryOnDisplayChanged; } catch (Exception) { }
        try { SystemParameters.StaticPropertyChanged -= EntryOnSystemParametersChanged; } catch (Exception) { }
        try { if (entryApp != null) entryApp.SessionEnding -= EntryOnSessionEnding; } catch (Exception) { }
        entryApp = null;
    }

    void EntryOnUi(Action action)
    {
        if (entryDisposed) return;
        try
        {
            if (Dispatcher.CheckAccess()) action();
            else if (!Dispatcher.HasShutdownStarted && !Dispatcher.HasShutdownFinished) Dispatcher.BeginInvoke(action);
        }
        catch (TaskCanceledException) { }
        catch (InvalidOperationException) { }
    }

    void EntryOnMainClosed(object? sender, EventArgs e) => DisposeEntry();

    void UpdateEntryVisibility()
    {
        if (entryDisposed) return;
        bool wantBall = entryFloating && !entryDismissed && !entryLocked && !entryExiting;
        bool wantTray = entryResident && !entryExiting;
        if (wantTray)
        {
            EnsureEntryTray();
            if (entryTray != null && !entryTray.Visible) entryTray.Visible = true;
        }
        else if (entryTray != null && entryTray.Visible) entryTray.Visible = false;

        if (wantBall)
        {
            EnsureEntryBall();
            if (entryBall != null && !entryBall.IsVisible)
            {
                entryBall.Show();
                EntryKeepBallVisible(snap: true, animate: false);
            }
        }
        else
        {
            CloseEntryPanel(false);
            EntryStopBallSlide();
            if (entryBall != null && entryBall.IsVisible) entryBall.Hide();
        }
    }

    void EntrySuspend()
    {
        if (entryDisposed || entryExiting) return;
        entryLocked = true;
        EntryStopBallSlide();
        CloseEntryPanel(false);
        if (entryBall != null && entryBall.IsVisible) entryBall.Hide();
    }

    void EntryResume()
    {
        if (entryDisposed || entryExiting) return;
        entryLocked = false;
        UpdateEntryVisibility();
        if (entryBall != null && entryBall.IsVisible) EntryKeepBallVisible(snap: false, animate: false);
    }

    void EntryOnSessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        switch (e.Reason)
        {
            case SessionSwitchReason.SessionLock:
            case SessionSwitchReason.SessionLogoff:
            case SessionSwitchReason.ConsoleDisconnect:
            case SessionSwitchReason.RemoteDisconnect:
                EntryOnUi(EntrySuspend);
                break;
            case SessionSwitchReason.SessionUnlock:
            case SessionSwitchReason.SessionLogon:
            case SessionSwitchReason.ConsoleConnect:
            case SessionSwitchReason.RemoteConnect:
                EntryOnUi(EntryResume);
                break;
        }
    }

    void EntryOnSessionEnding(object sender, SessionEndingCancelEventArgs e)
    {
        EntryOnUi(() =>
        {
            if (entryDisposed) return;
            entryExiting = true; // 关机/注销不得被驻留拦截
            EntryStopBallSlide();
            CloseEntryPanel(false);
            if (entryBall != null && entryBall.IsVisible) entryBall.Hide();
            if (entryTray != null) entryTray.Visible = false;
        });
    }

    void EntryOnDisplayChanged(object? sender, EventArgs e) => EntryOnEnvironmentChanged();

    void EntryOnSystemParametersChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SystemParameters.WorkArea))
            EntryOnEnvironmentChanged();
    }

    // 分辨率、缩放、任务栏位置或显示器增减：收拢球到可见工作区，收起可能悬空的面板。
    void EntryOnEnvironmentChanged()
    {
        if (entryDisposed || !Dispatcher.CheckAccess()) { EntryOnUi(EntryOnEnvironmentChanged); return; }
        if (entryDisposed) return;
        EntryStopBallSlide();
        CloseEntryPanel(false);
        if (entryBall != null && entryBall.IsVisible) EntryKeepBallVisible(snap: true, animate: false);
    }

    // ───────────── 托盘 ─────────────

    void EnsureEntryTray()
    {
        if (entryTray != null) return;
        var menu = new Forms.ContextMenuStrip
        {
            ShowImageMargin = false, ShowCheckMargin = false,
            Font = new Drawing.Font("Microsoft YaHei UI", 9F),
            Padding = new Forms.Padding(2, 3, 2, 3),
        };
        entryTrayMenu = menu;
        menu.Items.Add(EntryTrayItem("显示工作台", "home", bold: true));
        menu.Items.Add(EntryTrayItem("安排", "schedule", bold: false));
        menu.Items.Add(EntryTrayItem("助手", "assistant", bold: false));
        menu.Items.Add(new Forms.ToolStripSeparator());
        var exit = new Forms.ToolStripMenuItem("退出归序") { Padding = new Forms.Padding(4, 4, 4, 4) };
        exit.Click += (_, _) => EntryRequestExit();
        menu.Items.Add(exit);
        entryTrayIcon = EntryCreateTrayIcon(entryAccent, entryOnAccent);
        entryTray = new Forms.NotifyIcon
        {
            Text = "归序", Icon = entryTrayIcon, ContextMenuStrip = menu, Visible = false,
        };
        entryTray.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) EntryInvoke("home"); };
        EntryRefreshTray(regenerateIcon: false);
    }

    Forms.ToolStripMenuItem EntryTrayItem(string text, string page, bool bold)
    {
        var item = new Forms.ToolStripMenuItem(text) { Padding = new Forms.Padding(4, 4, 4, 4) };
        if (bold)
        {
            entryTrayBoldFont = entryTrayMenu?.Font is { } font ? new Drawing.Font(font, Drawing.FontStyle.Bold) : null;
            if (entryTrayBoldFont != null) item.Font = entryTrayBoldFont;
        }
        item.Click += (_, _) => EntryInvoke(page);
        return item;
    }

    void EntryRefreshTray(bool regenerateIcon)
    {
        if (entryTrayMenu != null)
        {
            var table = new EntryTrayColors(entryAccent, EntryMix(EntrySurfaceColor, entryAccent, 0.16), EntrySurfaceColor, EntryLineColor);
            entryTrayMenu.Renderer = new Forms.ToolStripProfessionalRenderer(table) { RoundedEdges = false };
            entryTrayMenu.BackColor = EntryDi(EntrySurfaceColor);
            entryTrayMenu.ForeColor = EntryDi(EntryInkColor);
            foreach (Forms.ToolStripItem item in entryTrayMenu.Items) item.ForeColor = EntryDi(EntryInkColor);
        }
        if (regenerateIcon && entryTray != null)
        {
            var old = entryTrayIcon;
            entryTrayIcon = EntryCreateTrayIcon(entryAccent, entryOnAccent);
            entryTray.Icon = entryTrayIcon;
            old?.Dispose();
        }
    }

    static Drawing.Color EntryDi(Color c) => Drawing.Color.FromArgb(c.R, c.G, c.B);

    // 托盘图标在代码中绘制，不依赖外部资源；强调色/前景对比变化时重建。
    static Drawing.Icon EntryCreateTrayIcon(Color accent, Color on)
    {
        int size = Math.Clamp(Forms.SystemInformation.SmallIconSize.Width, 16, 64);
        using var bitmap = new Drawing.Bitmap(size, size, Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var g = Drawing.Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(Drawing.Color.Transparent);
            float s = size, pad = s * 0.04f;
            using (var fill = new Drawing.SolidBrush(EntryDi(accent)))
                g.FillEllipse(fill, pad, pad, s - pad * 2, s - pad * 2);
            using (var pen = new Drawing.Pen(EntryDi(on), Math.Max(1.3f, s * 0.085f)))
            {
                float inset = s * 0.30f;
                g.DrawEllipse(pen, inset, inset, s - inset * 2, s - inset * 2);
            }
            using (var dot = new Drawing.SolidBrush(EntryDi(on)))
            {
                float d = s * 0.18f;
                g.FillEllipse(dot, (s - d) / 2, (s - d) / 2, d, d);
            }
        }
        IntPtr handle = bitmap.GetHicon();
        try
        {
            var icon = (Drawing.Icon)Drawing.Icon.FromHandle(handle).Clone();
            return icon;
        }
        finally { DestroyIcon(handle); }
    }

    sealed class EntryTrayColors : Forms.ProfessionalColorTable
    {
        readonly Drawing.Color accent, soft, surface, line;
        public EntryTrayColors(Color a, Color softTint, Color surfaceColor, Color lineColor)
        {
            accent = EntryDi(a); soft = EntryDi(softTint); surface = EntryDi(surfaceColor); line = EntryDi(lineColor);
            UseSystemColors = false;
        }
        public override Drawing.Color MenuBorder => line;
        public override Drawing.Color MenuItemBorder => accent;
        public override Drawing.Color MenuItemSelected => soft;
        public override Drawing.Color MenuItemSelectedGradientBegin => soft;
        public override Drawing.Color MenuItemSelectedGradientEnd => soft;
        public override Drawing.Color MenuItemPressedGradientBegin => soft;
        public override Drawing.Color MenuItemPressedGradientEnd => soft;
        public override Drawing.Color ToolStripDropDownBackground => surface;
        public override Drawing.Color ImageMarginGradientBegin => surface;
        public override Drawing.Color ImageMarginGradientMiddle => surface;
        public override Drawing.Color ImageMarginGradientEnd => surface;
        public override Drawing.Color SeparatorDark => line;
        public override Drawing.Color SeparatorLight => surface;
    }

    // ───────────── 对外动作 ─────────────

    // 唯一允许的导航页；任何菜单/快捷键最终都走这里。
    void EntryInvoke(string page)
    {
        if (entryDisposed || entryExiting) return;
        if (page is not ("home" or "schedule" or "assistant")) return;
        CloseEntryPanel(false);
        try { EntryNavigate(page); } catch (Exception) { /* 主窗正在关闭或已释放，入口保持静默 */ }
    }

    void EntryRequestExit()
    {
        if (entryDisposed || entryExiting) return;
        entryExiting = true; // 必须先置位：随后 Close 触发的 HideToTray 返回 false
        EntryStopBallSlide();
        CloseEntryPanel(false);
        if (entryTray != null) entryTray.Visible = false;
        if (entryBall != null && entryBall.IsVisible) entryBall.Hide();
        try { Close(); } catch (InvalidOperationException) { }
    }

    void EntryHideBallByUser()
    {
        if (entryDisposed || entryExiting) return;
        entryDismissed = true;
        EntryStopBallSlide();
        CloseEntryPanel(false);
        if (entryBall != null && entryBall.IsVisible) entryBall.Hide();
    }

    // ───────────── 悬浮球 ─────────────

    void EnsureEntryBall()
    {
        if (entryBall != null) return;
        var root = new Grid { Focusable = true, FocusVisualStyle = null, AllowDrop = false, UseLayoutRounding = true };
        AutomationProperties.SetName(root, "归序悬浮球。点击或按 Enter 打开快捷入口，拖动可停靠到屏幕边缘。");
        root.ToolTip = new ToolTip { Content = "归序 · 点击打开快捷入口，拖动可停靠边缘" };
        ToolTipService.SetInitialShowDelay(root, 700);

        var body = new Grid { RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform(1, 1) };
        var gradient = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
        // 以当前强调色起笔：球可能在 ApplyEntryTheme 之后才创建（首开悬浮球时）。
        gradient.GradientStops.Add(new GradientStop(EntryMix(entryAccent, Colors.White, 0.24), 0));
        gradient.GradientStops.Add(new GradientStop(entryAccent, 0.55));
        gradient.GradientStops.Add(new GradientStop(EntryMix(entryAccent, EntryDarkInkColor, 0.16), 1));
        var face = new Ellipse
        {
            Margin = new Thickness(EntryBallMargin), Fill = gradient, Stroke = entryBrushBallOutline, StrokeThickness = 1,
            Effect = new DropShadowEffect { BlurRadius = 16, ShadowDepth = 2, Direction = 270, Opacity = 0.38, Color = EntryDarkInkColor },
        };
        var rim = new Ellipse { Margin = new Thickness(EntryBallMargin + 3.5), Stroke = entryBrushBallRim, StrokeThickness = 1, IsHitTestVisible = false };
        var glyph = new TextBlock
        {
            Text = "归", FontFamily = EntryFont, FontSize = 20, FontWeight = FontWeights.SemiBold,
            Foreground = entryBrushOnAccent, HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false,
        };
        TextOptions.SetTextFormattingMode(glyph, TextFormattingMode.Display);
        body.Children.Add(face);
        body.Children.Add(rim);
        body.Children.Add(glyph);
        var focusRing = new Ellipse
        {
            Margin = new Thickness(4.5), Stroke = entryBrushAccent, StrokeThickness = 1.6,
            StrokeDashArray = new DoubleCollection { 1.2, 2.2 }, IsHitTestVisible = false, Visibility = Visibility.Collapsed,
        };
        root.Children.Add(body);
        root.Children.Add(focusRing);
        root.GotKeyboardFocus += (_, _) => { if (entryBallFocusRing != null) entryBallFocusRing.Visibility = Visibility.Visible; };
        root.LostKeyboardFocus += (_, _) => { if (entryBallFocusRing != null) entryBallFocusRing.Visibility = Visibility.Collapsed; };

        var menu = new ContextMenu
        {
            Background = entryBrushSurface, BorderBrush = entryBrushLine, Foreground = entryBrushInk,
            Padding = new Thickness(4), HasDropShadow = true,
        };
        menu.Items.Add(EntryWpfMenuItem("打开快捷面板(_O)", ToggleEntryPanel));
        menu.Items.Add(new Separator());
        menu.Items.Add(EntryWpfMenuItem("隐藏悬浮球(_H)", EntryHideBallByUser));
        menu.Items.Add(EntryWpfMenuItem("退出归序(_X)", EntryRequestExit));
        root.ContextMenu = menu;

        root.MouseLeftButtonDown += EntryOnBallMouseDown;
        root.MouseMove += EntryOnBallMouseMove;
        root.MouseLeftButtonUp += EntryOnBallMouseUp;
        root.LostMouseCapture += EntryOnBallLostCapture;
        root.MouseEnter += (_, _) => EntryAnimateBallScale(1.05);
        root.MouseLeave += (_, _) => EntryAnimateBallScale(1.0);

        var window = new Window
        {
            Title = "归序悬浮球", WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent,
            ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false, Topmost = true,
            SizeToContent = SizeToContent.Manual, Width = EntryBallWindow, Height = EntryBallWindow,
            WindowStartupLocation = WindowStartupLocation.Manual, Focusable = false, Content = root,
            UseLayoutRounding = true, SnapsToDevicePixels = true,
        };
        var area = SystemParameters.WorkArea;
        window.Left = area.Right - EntryBallWindow + EntryBallMargin - 16;
        window.Top = area.Bottom - EntryBallWindow + EntryBallMargin - 16;
        window.PreviewKeyDown += EntryOnBallKeyDown;
        window.SizeChanged += (_, _) =>
        {
            if (entryDisposed || entryBall == null || !entryBall.IsVisible || entryBallPressing) return;
            EntryKeepBallVisible(snap: true, animate: false);
        };
        window.Closed += (_, _) =>
        {
            if (ReferenceEquals(entryBall, window))
            {
                if (!entryDisposed && !entryExiting) entryDismissed = true; // 例如 Alt+F4：等同于本次运行隐藏
                NullEntryBall();
                EntryStopBallSlide();
                if (!entryDisposed) CloseEntryPanel(false);
            }
        };

        entryBall = window;
        entryBallRoot = root;
        entryBallBody = body;
        entryBallFocusRing = focusRing;
        entryBallGradient = gradient;
        entryBallMenu = menu;
    }

    void NullEntryBall()
    {
        entryBall = null;
        entryBallRoot = null;
        entryBallBody = null;
        entryBallFocusRing = null;
        entryBallGradient = null;
        entryBallMenu = null;
        entryBallPressing = false;
        entryBallDragged = false;
    }

    MenuItem EntryWpfMenuItem(string header, Action action)
    {
        var item = new MenuItem { Header = header, Padding = new Thickness(8, 5, 8, 5) };
        item.Click += (_, _) => action();
        return item;
    }

    void EntryOnBallMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (entryDisposed || entryExiting || entryBall == null || entryBallRoot == null) return;
        if (e.ButtonState != MouseButtonState.Pressed) return;
        EntryKeepBallVisible(snap: true, animate: false); // 滑动途中点击：先落位再响应
        entryBallPressing = true;
        entryBallDragged = false;
        entryBallPressAt = e.GetPosition(entryBallRoot);
        entryBall.Activate();
        entryBallRoot.Focus();
        entryBallRoot.CaptureMouse();
        e.Handled = true;
    }

    void EntryOnBallMouseMove(object sender, MouseEventArgs e)
    {
        if (!entryBallPressing || entryBallDragged || entryDisposed || entryBall == null || entryBallRoot == null) return;
        if (e.LeftButton != MouseButtonState.Pressed) { entryBallPressing = false; return; }
        var p = e.GetPosition(entryBallRoot);
        if (Math.Abs(p.X - entryBallPressAt.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(p.Y - entryBallPressAt.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        entryBallDragged = true;
        entryBallPressing = false;
        CloseEntryPanel(false);
        EntryStopBallSlide();
        if (entryBallRoot.IsMouseCaptured) entryBallRoot.ReleaseMouseCapture();
        try { entryBall.DragMove(); } catch (InvalidOperationException) { }
        entryBallDragged = false;
        if (!entryDisposed && entryBall != null && entryBall.IsVisible) EntryKeepBallVisible(snap: true, animate: true);
        e.Handled = true;
    }

    void EntryOnBallMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!entryBallPressing) return;
        entryBallPressing = false;
        if (entryBallRoot != null && entryBallRoot.IsMouseCaptured) entryBallRoot.ReleaseMouseCapture();
        if (entryBallDragged) { entryBallDragged = false; return; }
        e.Handled = true;
        ToggleEntryPanel();
    }

    void EntryOnBallLostCapture(object sender, MouseEventArgs e)
    {
        if (entryBallPressing && !entryBallDragged) entryBallPressing = false;
    }

    void EntryOnBallKeyDown(object sender, KeyEventArgs e)
    {
        if (entryDisposed || entryExiting) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key;
        if (key is Key.Enter or Key.Space) { e.Handled = true; ToggleEntryPanel(); }
        else if (key == Key.Escape) { if (entryPanel != null && entryPanel.IsVisible) { e.Handled = true; CloseEntryPanel(true); } }
        else if (key == Key.Apps || (key == Key.F10 && (Keyboard.Modifiers & ModifierKeys.Shift) != 0))
        {
            e.Handled = true;
            if (entryBallMenu != null && entryBallRoot != null)
            {
                entryBallMenu.PlacementTarget = entryBallRoot;
                entryBallMenu.Placement = PlacementMode.Bottom;
                entryBallMenu.IsOpen = true;
            }
        }
    }

    void EntryAnimateBallScale(double to)
    {
        if (entryBallBody?.RenderTransform is not ScaleTransform scale) return;
        if (entryReduce || entryDisposed)
        {
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            scale.ScaleX = scale.ScaleY = to;
            return;
        }
        var animation = new DoubleAnimation(to, TimeSpan.FromMilliseconds(110))
        { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, animation);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, animation);
    }

    // 将窗口（物理像素）收进所在/最近的显示器工作区；snap=true 时贴靠到较近的左右边缘。
    void EntryKeepBallVisible(bool snap, bool animate)
    {
        if (entryBall == null || entryDisposed) return;
        var hwnd = new WindowInteropHelper(entryBall).Handle;
        if (hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out var rect)) return;
        if (rect.Width <= 0 || rect.Height <= 0) return;
        EntryStopBallSlide();
        var work = EntryMonitorWork(rect);
        int margin = (int)Math.Round(EntryBallMargin * (rect.Width / EntryBallWindow));
        int visibleW = rect.Width - margin * 2, visibleH = rect.Height - margin * 2;
        int maxLeft = Math.Max(work.Left, work.Right - visibleW);
        int maxTop = Math.Max(work.Top, work.Bottom - visibleH);
        int left = rect.Left + margin;
        int top = Math.Clamp(rect.Top + margin, work.Top, maxTop);
        if (snap)
        {
            // 球心在工作区中线左侧则贴左，否则（含正中）贴右；放不下时取仍能完整看到的位置。
            left = (long)left * 2 + visibleW < (long)work.Left + work.Right ? work.Left : maxLeft;
        }
        else left = Math.Clamp(left, work.Left, maxLeft);
        int targetX = left - margin, targetY = top - margin;
        if (targetX == rect.Left && targetY == rect.Top) return;
        if (animate && !entryReduce) EntrySlideBall(hwnd, rect.Left, rect.Top, targetX, targetY);
        else SetWindowPos(hwnd, IntPtr.Zero, targetX, targetY, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
    }

    void EntrySlideBall(IntPtr hwnd, int fromX, int fromY, int toX, int toY)
    {
        const double durationMs = 160;
        var clock = Stopwatch.StartNew();
        var timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(15) };
        entryBallSlide = timer;
        timer.Tick += (_, _) =>
        {
            if (!ReferenceEquals(entryBallSlide, timer)) return;
            if (entryDisposed || entryBall == null) { EntryStopBallSlide(); return; }
            double t = Math.Min(1, clock.Elapsed.TotalMilliseconds / durationMs);
            double eased = 1 - Math.Pow(1 - t, 3);
            int x = (int)Math.Round(fromX + (toX - fromX) * eased);
            int y = (int)Math.Round(fromY + (toY - fromY) * eased);
            SetWindowPos(hwnd, IntPtr.Zero, x, y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
            if (t >= 1) EntryStopBallSlide();
        };
        timer.Start();
    }

    void EntryStopBallSlide()
    {
        var timer = entryBallSlide;
        entryBallSlide = null;
        if (timer != null) { timer.Stop(); }
    }

    // ───────────── 快捷面板 ─────────────

    void EnsureEntryPanel()
    {
        if (entryPanel != null) return;
        var stack = new StackPanel();
        var titleRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 2, 8, 9) };
        titleRow.Children.Add(new Ellipse { Width = 6, Height = 6, Fill = entryBrushAccent, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 7, 0) });
        titleRow.Children.Add(new TextBlock { Text = "归序 · 快捷入口", FontSize = 11.5, Foreground = entryBrushMuted, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        stack.Children.Add(titleRow);

        entryPanelOrder.Clear();
        entryHomeButton = EntryPanelButton("工作台", "W", () => EntryInvoke("home"), EntryButtonStyle(primary: true), primary: true);
        entryScheduleButton = EntryPanelButton("安排", "S", () => EntryInvoke("schedule"), EntryButtonStyle(primary: false), primary: false);
        entryAssistantButton = EntryPanelButton("助手", "A", () => EntryInvoke("assistant"), EntryButtonStyle(primary: false), primary: false);
        entryHideButton = EntryPanelButton("隐藏悬浮球", "H", EntryHideBallByUser, EntryButtonStyle(primary: false), primary: false);
        entryExitButton = EntryPanelButton("退出归序", "E", EntryRequestExit, EntryButtonStyle(primary: false), primary: false);
        stack.Children.Add(entryHomeButton);
        stack.Children.Add(entryScheduleButton);
        stack.Children.Add(entryAssistantButton);
        stack.Children.Add(new Border { Height = 1, Background = entryBrushLine, Margin = new Thickness(8, 5, 8, 7) });
        stack.Children.Add(entryHideButton);
        stack.Children.Add(entryExitButton);

        var host = new Border
        {
            Background = entryBrushSurface, BorderBrush = entryBrushLine, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(16), Padding = new Thickness(12), Margin = new Thickness(EntryPanelShadow),
            Child = stack, SnapsToDevicePixels = true,
            Effect = new DropShadowEffect { BlurRadius = 24, ShadowDepth = 4, Direction = 270, Opacity = 0.22, Color = EntryDarkInkColor },
        };
        var panel = new Window
        {
            Title = "归序快捷面板", WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent,
            ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = true, Topmost = true,
            WindowStartupLocation = WindowStartupLocation.Manual, Width = EntryPanelWidth + EntryPanelShadow * 2,
            SizeToContent = SizeToContent.Height, Content = host, Focusable = false,
            UseLayoutRounding = true, SnapsToDevicePixels = true,
        };
        panel.PreviewKeyDown += EntryOnPanelKeyDown;
        panel.Deactivated += EntryOnPanelDeactivated;
        // SizeToContent 在首次 Show 后还会按最终模板再量一次；尺寸一变就重新贴回球底，避免向下“长腿”。
        panel.SizeChanged += (_, _) =>
        {
            if (entryDisposed || entryPanel == null || !entryPanel.IsVisible || entryPanelHiding) return;
            EntryPositionPanel();
        };
        panel.Closed += (_, _) =>
        {
            if (ReferenceEquals(entryPanel, panel))
            {
                NullEntryPanel();
                if (entryBall != null && entryBall.IsActive) { entryBallRoot?.Focus(); }
            }
        };
        entryPanel = panel;
    }

    Button EntryPanelButton(string title, string hint, Action activate, Style style, bool primary)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var label = new TextBlock { Text = title, VerticalAlignment = VerticalAlignment.Center };
        var key = new TextBlock
        {
            Text = hint, VerticalAlignment = VerticalAlignment.Center, FontSize = 10.5, Opacity = 0.62,
            FontFamily = new FontFamily("Segoe UI"), Margin = new Thickness(8, 0, 0, 0),
        };
        Grid.SetColumn(key, 1);
        grid.Children.Add(label);
        grid.Children.Add(key);
        var button = new Button
        {
            Content = grid, Style = style, HorizontalAlignment = HorizontalAlignment.Stretch, IsTabStop = true,
            FocusVisualStyle = null,
        };
        AutomationProperties.SetName(button, title);
        AutomationProperties.SetHelpText(button, "快捷键 " + hint);
        button.Click += (_, _) => activate();

        // 交互配色直接写成按钮本地值：画刷放进 Style Setter / Trigger 会被 WPF 冻结成只读，
        // 之后换主题就地改色会抛 InvalidOperationException。本地值只持有引用，共享画刷随时可改。
        bool over = false, pressed = false;
        void Paint()
        {
            if (primary)
            {
                button.Foreground = entryBrushOnAccent;
                button.Background = pressed ? entryBrushAccentPressed : over ? entryBrushAccentHover : entryBrushAccent;
                button.BorderBrush = button.IsKeyboardFocused ? entryBrushOnAccent : entryBrushAccent;
            }
            else
            {
                button.Foreground = entryBrushInk;
                button.Background = pressed ? entryBrushAccentSoftHover : over || button.IsKeyboardFocused ? entryBrushAccentSoft : Brushes.Transparent;
                button.BorderBrush = button.IsKeyboardFocused ? entryBrushAccent : Brushes.Transparent;
            }
        }
        button.MouseEnter += (_, _) => { over = true; Paint(); };
        button.MouseLeave += (_, _) => { over = false; pressed = false; Paint(); };
        button.PreviewMouseLeftButtonDown += (_, _) => { pressed = true; Paint(); };
        button.PreviewMouseLeftButtonUp += (_, _) => { pressed = false; Paint(); };
        button.LostMouseCapture += (_, _) => { if (pressed) { pressed = false; Paint(); } };
        button.GotKeyboardFocus += (_, _) => Paint();
        button.LostKeyboardFocus += (_, _) => Paint();
        Paint();
        entryPanelOrder.Add(button);
        return button;
    }

    // 面板按钮样式：只放与主题无关的度量；颜色由 EntryPanelButton 的本地画刷引用维护。
    Style EntryButtonStyle(bool primary)
    {
        var style = new Style(typeof(Button));
        style.Setters.Add(new Setter(Control.TemplateProperty, EntryButtonTemplate()));
        style.Setters.Add(new Setter(FrameworkElement.CursorProperty, Cursors.Hand));
        style.Setters.Add(new Setter(FrameworkElement.FocusVisualStyleProperty, null));
        style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(2)));
        style.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
        style.Setters.Add(new Setter(Control.FontFamilyProperty, EntryFont));
        style.Setters.Add(new Setter(Control.FontSizeProperty, 13.5));
        if (primary)
        {
            style.Setters.Add(new Setter(Control.FontWeightProperty, FontWeights.SemiBold));
            style.Setters.Add(new Setter(FrameworkElement.HeightProperty, 40.0));
            style.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(0, 0, 0, 6)));
        }
        else
        {
            style.Setters.Add(new Setter(Control.FontWeightProperty, FontWeights.Normal));
            style.Setters.Add(new Setter(FrameworkElement.HeightProperty, 36.0));
            style.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(0, 0, 0, 3)));
        }
        return style;
    }

    static ControlTemplate EntryButtonTemplate()
    {
        var chrome = new FrameworkElementFactory(typeof(Border));
        chrome.SetValue(Border.CornerRadiusProperty, new CornerRadius(9));
        chrome.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
        chrome.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        chrome.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
        chrome.SetValue(Border.SnapsToDevicePixelsProperty, true);
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(FrameworkElement.MarginProperty, new Thickness(12, 0, 10, 0));
        presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Stretch);
        presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        presenter.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Stretch);
        chrome.AppendChild(presenter);
        return new ControlTemplate(typeof(Button)) { VisualTree = chrome };
    }

    // 主题：改写实例画刷（按钮、球体、图标即时生效），并按需重建托盘图标。
    void ApplyEntryTheme(bool refreshTrayIcon)
    {
        var a = entryAccent;
        var on = EntryContrast(a, Colors.White) >= EntryContrast(a, EntryDarkInkColor) ? Colors.White : EntryDarkInkColor;
        entryOnAccent = on;
        entryBrushAccent.Color = a;
        entryBrushAccentHover.Color = EntryMix(a, on, 0.10);
        entryBrushAccentPressed.Color = EntryMix(a, on, 0.20);
        entryBrushAccentDeep.Color = EntryMix(a, EntryDarkInkColor, 0.30);
        entryBrushOnAccent.Color = on;
        entryBrushAccentSoft.Color = EntryMix(EntrySurfaceColor, a, 0.12);
        entryBrushAccentSoftHover.Color = EntryMix(EntrySurfaceColor, a, 0.20);
        entryBrushBallOutline.Color = Color.FromArgb(64, on.R, on.G, on.B);
        entryBrushBallRim.Color = Color.FromArgb(76, on.R, on.G, on.B);
        if (entryBallGradient != null)
        {
            entryBallGradient.GradientStops[0].Color = EntryMix(a, Colors.White, 0.24);
            entryBallGradient.GradientStops[1].Color = a;
            entryBallGradient.GradientStops[2].Color = EntryMix(a, EntryDarkInkColor, 0.16);
        }
        if (entryReduce)
        {
            if (entryBallBody?.RenderTransform is ScaleTransform scale)
            {
                scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                scale.ScaleX = scale.ScaleY = 1;
            }
            if (entryPanel != null)
            {
                entryPanel.BeginAnimation(Window.OpacityProperty, null);
                entryPanel.Opacity = 1;
            }
        }
        if (refreshTrayIcon && entryTray != null) EntryRefreshTray(regenerateIcon: true);
    }

    // ───────────── 面板开关与键盘 ─────────────

    void ToggleEntryPanel()
    {
        if (entryDisposed || entryExiting || entryLocked) return;
        if (entryPanel != null && entryPanel.IsVisible) CloseEntryPanel(true);
        else OpenEntryPanel();
    }

    void OpenEntryPanel()
    {
        if (entryDisposed || entryExiting || entryLocked || entryBall == null || !entryBall.IsVisible) return;
        EnsureEntryPanel();
        var panel = entryPanel;
        if (panel == null || panel.IsVisible) return;
        panel.Opacity = entryReduce ? 1 : 0;
        panel.Show();
        panel.UpdateLayout();
        EntryPositionPanel();
        panel.Activate();
        entryHomeButton?.Focus();
        if (entryHomeButton != null) Keyboard.Focus(entryHomeButton);
        if (!entryReduce)
        {
            var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(110))
            { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } };
            panel.BeginAnimation(Window.OpacityProperty, fade);
        }
        // DPI 切换后的首次布局可能尚未完成，Loaded 优先级再校一次位置。
        panel.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            if (entryDisposed || entryPanel == null || !ReferenceEquals(entryPanel, panel) || !panel.IsVisible) return;
            EntryPositionPanel();
        }));
    }

    void CloseEntryPanel(bool focusBall)
    {
        var panel = entryPanel;
        if (panel != null)
        {
            entryPanelHiding = true;
            try
            {
                panel.BeginAnimation(Window.OpacityProperty, null);
                panel.Opacity = 1;
                if (panel.IsVisible) panel.Hide();
            }
            finally { entryPanelHiding = false; }
        }
        if (focusBall && !entryDisposed && !entryExiting && !entryLocked && entryBall != null && entryBall.IsVisible)
        {
            entryBall.Activate();
            entryBallRoot?.Focus();
            if (entryBallRoot != null) Keyboard.Focus(entryBallRoot);
        }
    }

    void EntryOnPanelDeactivated(object? sender, EventArgs e)
    {
        if (entryDisposed || entryPanelHiding || entryPanel == null || !entryPanel.IsVisible) return;
        if (entryBall != null && entryBall.IsActive) return; // 点悬浮球折叠时，由球的 MouseUp 负责收尾
        CloseEntryPanel(false);
    }

    void EntryOnPanelKeyDown(object sender, KeyEventArgs e)
    {
        if (entryDisposed || entryExiting) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key;
        if (key == Key.Escape) { e.Handled = true; CloseEntryPanel(true); return; }
        if ((Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) != 0) return;
        int count = entryPanelOrder.Count;
        if (count > 0)
        {
            var focused = Keyboard.FocusedElement;
            int index = entryPanelOrder.FindIndex(b => ReferenceEquals(b, focused) || b.IsKeyboardFocused);
            if (key == Key.Down) { e.Handled = true; EntryFocusPanelItem(index < 0 ? 0 : (index + 1) % count); return; }
            if (key == Key.Up) { e.Handled = true; EntryFocusPanelItem(index <= 0 ? count - 1 : index - 1); return; }
            if (key == Key.Home) { e.Handled = true; EntryFocusPanelItem(0); return; }
            if (key == Key.End) { e.Handled = true; EntryFocusPanelItem(count - 1); return; }
        }
        switch (key)
        {
            case Key.W: e.Handled = true; EntryInvoke("home"); break;
            case Key.S: e.Handled = true; EntryInvoke("schedule"); break;
            case Key.A: e.Handled = true; EntryInvoke("assistant"); break;
            case Key.H: e.Handled = true; EntryHideBallByUser(); break;
            case Key.E: e.Handled = true; EntryRequestExit(); break;
        }
    }

    void EntryFocusPanelItem(int index)
    {
        if (index < 0 || index >= entryPanelOrder.Count) return;
        var button = entryPanelOrder[index];
        button.Focus();
        Keyboard.Focus(button);
    }

    // 面板贴着悬浮球所在侧展开，并与球底对齐；按物理像素定位，避免不同 DPI 的显示器上偏移。
    void EntryPositionPanel()
    {
        if (entryPanel == null || entryBall == null || entryDisposed) return;
        var panelHwnd = new WindowInteropHelper(entryPanel).Handle;
        var ballHwnd = new WindowInteropHelper(entryBall).Handle;
        if (panelHwnd == IntPtr.Zero || ballHwnd == IntPtr.Zero) return;
        if (!GetWindowRect(panelHwnd, out var pr) || !GetWindowRect(ballHwnd, out var br)) return;
        if (pr.Width <= 0 || pr.Height <= 0 || br.Width <= 0) return;
        var work = EntryMonitorWork(br);
        double ratio = br.Width / EntryBallWindow;
        int shadow = (int)Math.Round(EntryPanelShadow * ratio);
        int m = (int)Math.Round(EntryBallMargin * ratio);
        int gap = (int)Math.Round(EntryPanelGap * ratio);
        int visibleW = pr.Width - shadow * 2;
        int visibleH = pr.Height - shadow * 2;
        int ballLeft = br.Left + m, ballTop = br.Top + m, ballRight = br.Right - m, ballBottom = br.Bottom - m;

        // 球靠左则面板放右侧，球靠右则放左侧；都超出时再限幅。
        int x = ballRight + gap - shadow;
        if (x + shadow + visibleW > work.Right) x = ballLeft - gap - shadow - visibleW;
        int minX = work.Left - shadow, maxX = work.Right - shadow - visibleW;
        if (maxX < minX) maxX = minX;
        int y = ballBottom - pr.Height + shadow;
        int minY = work.Top - shadow, maxY = work.Bottom - shadow - visibleH;
        if (maxY < minY) maxY = minY;
        x = Math.Clamp(x, minX, maxX);
        y = Math.Clamp(y, minY, maxY);
        SetWindowPos(panelHwnd, IntPtr.Zero, x, y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
    }

    // ───────────── Win32（仅窗口定位与图标句柄） ─────────────

    [StructLayout(LayoutKind.Sequential)]
    struct RECT
    {
        public int Left, Top, Right, Bottom;
        public int Width => Right - Left;
        public int Height => Bottom - Top;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
    [DllImport("user32.dll", SetLastError = true)]
    static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, int flags);
    [DllImport("user32.dll")]
    static extern IntPtr MonitorFromRect(ref RECT lprc, uint dwFlags);
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW", SetLastError = true)]
    static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);
    [DllImport("user32.dll", SetLastError = true)]
    static extern bool DestroyIcon(IntPtr hIcon);

    static RECT EntryMonitorWork(RECT r)
    {
        var fallback = new RECT { Left = 0, Top = 0, Right = 1024, Bottom = 768 };
        var h = MonitorFromRect(ref r, MONITOR_DEFAULTTONEAREST);
        if (h == IntPtr.Zero) return fallback;
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        return GetMonitorInfo(h, ref info) && info.rcWork.Width > 0 && info.rcWork.Height > 0 ? info.rcWork : fallback;
    }

    // ───────────── 颜色工具 ─────────────

    static Color EntryParseAccent(string? accent)
    {
        if (!string.IsNullOrWhiteSpace(accent))
        {
            var hex = accent.Trim();
            if (hex.StartsWith('#')) hex = hex.Substring(1);
            if (hex.Length == 3) hex = string.Concat(hex[0], hex[0], hex[1], hex[1], hex[2], hex[2]);
            if (hex.Length == 6 && uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value))
                return Color.FromRgb((byte)((value >> 16) & 0xFF), (byte)((value >> 8) & 0xFF), (byte)(value & 0xFF));
        }
        return EntryDefaultAccent;
    }

    static Color EntryMix(Color a, Color b, double t)
    {
        t = Math.Clamp(t, 0, 1);
        return Color.FromArgb(255,
            (byte)Math.Round(a.R + (b.R - a.R) * t),
            (byte)Math.Round(a.G + (b.G - a.G) * t),
            (byte)Math.Round(a.B + (b.B - a.B) * t));
    }

    static double EntryChannel(byte v)
    {
        double s = v / 255.0;
        return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
    }

    static double EntryLuminance(Color c) => 0.2126 * EntryChannel(c.R) + 0.7152 * EntryChannel(c.G) + 0.0722 * EntryChannel(c.B);

    static double EntryContrast(Color a, Color b)
    {
        double la = EntryLuminance(a), lb = EntryLuminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    void NullEntryPanel()
    {
        entryPanel = null;
        entryPanelOrder.Clear();
        entryHomeButton = entryScheduleButton = entryAssistantButton = entryHideButton = entryExitButton = null;
        entryPanelHiding = false;
    }

}
