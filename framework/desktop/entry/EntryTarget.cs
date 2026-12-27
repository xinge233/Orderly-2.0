#nullable enable
// 归序 2.0 · 由宿主注入的单个业务快捷入口：规范化、动态刷新与允许导航集合。
using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;

namespace Orderly.Desktop;

sealed partial class Workbench
{
    bool EntryTargetAvailable => entryTargetPage != null;

    static (string? page, string? label) EntryNormalizeTarget(string? page, string? label)
    {
        page = page?.Trim();
        label = label?.Trim();
        return page is { Length: > 0 } && label is { Length: > 0 } ? (page, label) : (null, null);
    }

    bool EntryIsAllowedPage(string page)
    {
        if (page is EntryHomePage or EntryAssistantPage) return true;
        return entryTargetPage != null && string.Equals(entryTargetPage, page, StringComparison.Ordinal);
    }

    // 只有一份目标控件与一个托盘项；切换目标只改文案、可见性、启用状态与面板键盘顺序，不重建窗口或重复订阅。
    void EntryRefreshTargetControls()
    {
        bool hasTarget = EntryTargetAvailable;
        var targetButton = entryTargetButton;
        bool restoreFocus = false;
        if (targetButton != null)
        {
            restoreFocus = !hasTarget && entryPanel?.IsVisible == true &&
                (ReferenceEquals(Keyboard.FocusedElement, targetButton) || targetButton.IsKeyboardFocused);
            targetButton.IsEnabled = hasTarget;
            targetButton.Visibility = hasTarget ? Visibility.Visible : Visibility.Collapsed;
            if (entryTargetButtonLabel != null) entryTargetButtonLabel.Text = hasTarget ? entryTargetLabel ?? "" : "";
            AutomationProperties.SetName(targetButton, hasTarget ? entryTargetLabel ?? "" : "");

            entryPanelOrder.Remove(targetButton);
            if (hasTarget)
            {
                int afterHome = entryHomeButton == null ? -1 : entryPanelOrder.IndexOf(entryHomeButton);
                entryPanelOrder.Insert(Math.Clamp(afterHome + 1, 0, entryPanelOrder.Count), targetButton);
            }
        }
        var trayItem = entryTrayTargetItem;
        if (trayItem != null)
        {
            trayItem.Text = hasTarget ? entryTargetLabel ?? "" : "";
            trayItem.Visible = hasTarget;
            trayItem.Enabled = hasTarget;
        }
        if (restoreFocus && entryHomeButton != null)
        {
            entryHomeButton.Focus();
            Keyboard.Focus(entryHomeButton);
        }
    }
}
