#nullable enable
// 归序 2.0 · P5 桌面原生入口：公开契约、共享状态与释放。
// 悬浮球、快捷面板、托盘、主题、目标刷新与 Win32 定位分别位于 entry/ 下的 partial Workbench 文件。
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;
using Application = System.Windows.Application;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;
using ContextMenu = System.Windows.Controls.ContextMenu;
using FontFamily = System.Windows.Media.FontFamily;
using Point = System.Windows.Point;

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
    /// 注入或清除唯一的业务快捷入口。page 为传给 EntryNavigate 的页面标识，label 为面板与托盘中的显示文案。
    /// page 或 label 任一无有效文本（null、空串或仅空白）即视为没有业务入口；对应菜单项隐藏并停用，快捷键不再触发导航。
    /// 切换只刷新入口文案、可见性与键盘顺序，不改变入口开关、主题或主窗口状态；退出开始后忽略调用。
    /// </summary>
    public void SetEntryTarget(string? page, string? label)
    {
        if (!Dispatcher.CheckAccess())
        {
            EntryOnUi(() => SetEntryTarget(page, label));
            return;
        }
        if (entryDisposed || entryExiting || Dispatcher.HasShutdownStarted) return;
        var normalized = EntryNormalizeTarget(page, label);
        if (string.Equals(entryTargetPage, normalized.page, StringComparison.Ordinal) &&
            string.Equals(entryTargetLabel, normalized.label, StringComparison.Ordinal)) return;
        entryTargetPage = normalized.page;
        entryTargetLabel = normalized.label;
        EntryRefreshTargetControls();
    }

    /// <summary>
    /// 主窗口恢复前由宿主调用：收起快捷面板、停止悬浮球滑动并释放临时鼠标捕获和打开的菜单，
    /// 避免入口的临时界面遮挡恢复后的工作台。不更改入口设置，也不操作主 WebView。
    /// </summary>
    public void PrepareEntryRestore()
    {
        if (entryDisposed) return;
        if (!Dispatcher.CheckAccess())
        {
            EntryOnUi(PrepareEntryRestore);
            return;
        }
        if (entryDisposed) return;
        EntryStopBallSlide();
        CloseEntryPanel(false);
        entryBallPressing = false;
        entryBallDragged = false;
        if (entryBallMenu != null) entryBallMenu.IsOpen = false;
        if (entryBallRoot != null && entryBallRoot.IsMouseCaptured)
        {
            try { entryBallRoot.ReleaseMouseCapture(); } catch (InvalidOperationException) { }
        }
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
        entryTargetPage = null;
        entryTargetLabel = null;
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
        entryTrayTargetItem = null;
        try { menu?.Dispose(); } catch (Exception) { }
        try { entryTrayIcon?.Dispose(); } catch (Exception) { }
        entryTrayIcon = null;
        try { entryTrayBoldFont?.Dispose(); } catch (Exception) { }
        entryTrayBoldFont = null;
    }

    // ───────────── 状态与常量 ─────────────

    // 框架自带的固定入口；业务快捷入口只由 SetEntryTarget 注入，不在此处持有任何业务页面名。
    const string EntryHomePage = "home";
    const string EntryAssistantPage = "assistant";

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

    // 宿主注入的单个业务快捷入口；page 与 label 同时有效才显示。
    string? entryTargetPage, entryTargetLabel;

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
    Button? entryHomeButton, entryAssistantButton, entryHideButton, entryExitButton;
    Button? entryTargetButton;
    TextBlock? entryTargetButtonLabel;
    readonly List<Button> entryPanelOrder = new();
    bool entryPanelHiding;

    // 托盘
    Forms.NotifyIcon? entryTray;
    Forms.ContextMenuStrip? entryTrayMenu;
    Forms.ToolStripMenuItem? entryTrayTargetItem;
    Drawing.Icon? entryTrayIcon;
    Drawing.Font? entryTrayBoldFont;
}
