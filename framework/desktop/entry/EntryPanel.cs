#nullable enable
// 归序 2.0 · 桌面入口快捷面板：控件、主题样式、键盘导航与定位。
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using Brushes = System.Windows.Media.Brushes;
using Button = System.Windows.Controls.Button;
using Control = System.Windows.Controls.Control;
using Cursors = System.Windows.Input.Cursors;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Key = System.Windows.Input.Key;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using Orientation = System.Windows.Controls.Orientation;
using VerticalAlignment = System.Windows.VerticalAlignment;

namespace Orderly.Desktop;

sealed partial class Workbench
{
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
        entryTargetButtonLabel = null;
        entryHomeButton = EntryPanelButton("工作台", "W", () => EntryInvoke(EntryHomePage), EntryButtonStyle(primary: true), primary: true);
        entryTargetButton = EntryPanelButton("", "S", EntryInvokeTarget, EntryButtonStyle(primary: false), primary: false, out entryTargetButtonLabel);
        entryAssistantButton = EntryPanelButton("助手", "A", () => EntryInvoke(EntryAssistantPage), EntryButtonStyle(primary: false), primary: false);
        entryHideButton = EntryPanelButton("隐藏悬浮球", "H", EntryHideBallByUser, EntryButtonStyle(primary: false), primary: false);
        entryExitButton = EntryPanelButton("退出归序", "E", EntryRequestExit, EntryButtonStyle(primary: false), primary: false);
        stack.Children.Add(entryHomeButton);
        stack.Children.Add(entryTargetButton);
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
        EntryRefreshTargetControls();
    }

    Button EntryPanelButton(string title, string hint, Action activate, Style style, bool primary)
        => EntryPanelButton(title, hint, activate, style, primary, out _);

    Button EntryPanelButton(string title, string hint, Action activate, Style style, bool primary, out TextBlock titleText)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var label = new TextBlock { Text = title, VerticalAlignment = VerticalAlignment.Center };
        titleText = label;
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
            case Key.W: e.Handled = true; EntryInvoke(EntryHomePage); break;
            case Key.S:
                if (EntryTargetAvailable)
                {
                    e.Handled = true;
                    EntryInvokeTarget();
                }
                break;
            case Key.A: e.Handled = true; EntryInvoke(EntryAssistantPage); break;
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

    void NullEntryPanel()
    {
        entryPanel = null;
        entryPanelOrder.Clear();
        entryHomeButton = entryAssistantButton = entryHideButton = entryExitButton = null;
        entryTargetButton = null;
        entryTargetButtonLabel = null;
        entryPanelHiding = false;
    }
}
