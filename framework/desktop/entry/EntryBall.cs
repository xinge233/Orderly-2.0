#nullable enable
// 归序 2.0 · 桌面入口悬浮球：创建、交互、动效与贴边定位。
using System;
using System.Diagnostics;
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
using Brushes = System.Windows.Media.Brushes;
using ContextMenu = System.Windows.Controls.ContextMenu;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Key = System.Windows.Input.Key;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using MenuItem = System.Windows.Controls.MenuItem;
using MouseButtonEventArgs = System.Windows.Input.MouseButtonEventArgs;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using Point = System.Windows.Point;
using ToolTip = System.Windows.Controls.ToolTip;
using VerticalAlignment = System.Windows.VerticalAlignment;

namespace Orderly.Desktop;

sealed partial class Workbench
{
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
}
