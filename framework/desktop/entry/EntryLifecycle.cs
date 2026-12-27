#nullable enable
// 归序 2.0 · 桌面入口生命周期、系统事件与对外动作。
using System;
using System.ComponentModel;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Win32;
using Application = System.Windows.Application;

namespace Orderly.Desktop;

sealed partial class Workbench
{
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

    // ───────────── 对外动作 ─────────────

    // 固定入口与宿主注入的目标都从这里导航；未注入或已清除的业务页面不在允许集合内。
    void EntryInvoke(string page)
    {
        if (entryDisposed || entryExiting || !EntryIsAllowedPage(page)) return;
        CloseEntryPanel(false);
        try { EntryNavigate(page); } catch (Exception) { /* 主窗正在关闭或已释放，入口保持静默 */ }
    }

    void EntryInvokeTarget()
    {
        if (EntryTargetAvailable && entryTargetPage != null) EntryInvoke(entryTargetPage);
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
}
