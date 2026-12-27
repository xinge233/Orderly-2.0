using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Orderly.Desktop;

// Exercise the exact production WPF controls without a live workspace or system settings.
// Every project/page below is fictional test data.
sealed partial class Workbench : Window
{
    string page = "";
    void EntryNavigate(string id) => page=id;

    static void Check(bool ok, string name)
    {
        if(!ok) throw new InvalidOperationException(name);
        Console.WriteLine("PASS "+name);
    }

    bool TargetShown => entryTargetButton != null && entryTargetButton.Visibility==Visibility.Visible && entryTargetButton.IsEnabled;

    void PressPanelKey(Key key)
    {
        var panel = entryPanel ?? throw new InvalidOperationException("panel missing");
        var source = PresentationSource.FromVisual(panel) ?? throw new InvalidOperationException("panel presentation source missing");
        var args = new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, key) { RoutedEvent=Keyboard.PreviewKeyDownEvent };
        panel.RaiseEvent(args);
    }

    [STAThread]
    static int Main()
    {
        var app = new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
        var w = new Workbench { ShowInTaskbar=false, ShowActivated=false, Width=10,Height=10,Left=-5000,Top=-5000 };
        try { w.RunChecks(); return 0; }
        catch(Exception e) { Console.Error.WriteLine(e); return 1; }
        finally { w.DisposeEntry(); app.Shutdown(); }
    }

    void RunChecks()
    {
        const string atlas="fictional-atlas", atlasLabel="虚构项目·星图";
        const string beacon="fictional-beacon", beaconLabel="虚构项目·灯塔";

        Show();
        Check(!HideToTray() && entryTray==null && entryBall==null && !entryEventsHooked, "entry disabled at startup");

        ConfigureEntry(true,false,"#146A60",true);
        Check(entryBall?.IsVisible==true && entryTray==null, "floating only");
        OpenEntryPanel();
        Check(entryPanel?.IsVisible==true && entryAssistantButton!=null && entryTargetButton!=null, "native quick panel");
        Check(!TargetShown && entryTargetButton!.Visibility==Visibility.Collapsed && !entryPanelOrder.Contains(entryTargetButton), "no target hides panel item");
        Check(entryPanelOrder.Count==4 && entryPanelOrder[0]==entryHomeButton && entryPanelOrder[1]==entryAssistantButton, "keyboard order skips missing target");
        page="";
        PressPanelKey(Key.S);
        Check(page=="" && entryPanel!.IsVisible, "S does nothing without target");
        PressPanelKey(Key.W);
        Check(page=="home" && !entryPanel!.IsVisible, "W keeps opening workbench");
        OpenEntryPanel();
        PressPanelKey(Key.A);
        Check(page=="assistant" && !entryPanel!.IsVisible, "A keeps opening assistant");

        OpenEntryPanel();
        SetEntryTarget(atlas,atlasLabel);
        Check(TargetShown && entryTargetButtonLabel!.Text==atlasLabel, "target appears in open panel");
        Check(entryPanelOrder.Count==5 && entryPanelOrder[0]==entryHomeButton && entryPanelOrder[1]==entryTargetButton && entryPanelOrder[2]==entryAssistantButton, "target inserted into keyboard order");
        Check(entryTray==null && entryTrayTargetItem==null, "tray not created in floating mode");
        page="";
        entryTargetButton!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(page==atlas && !entryPanel!.IsVisible, "injected target navigates through EntryNavigate");

        ConfigureEntry(true,true,"#206852",false);
        Check(entryBall!.IsVisible && entryTray?.Visible==true, "both surfaces enabled");
        var trayTarget = entryTrayTargetItem!;
        Check(trayTarget.Available && trayTarget.Enabled && trayTarget.Text==atlasLabel, "tray shows injected target");
        Check(entryTrayMenu!.Items.IndexOf(trayTarget)==1, "tray target occupies its dynamic slot");

        OpenEntryPanel();
        var targetButton = entryTargetButton!;
        SetEntryTarget(beacon,beaconLabel);
        Check(ReferenceEquals(entryTargetButton,targetButton) && TargetShown && entryTargetButtonLabel!.Text==beaconLabel, "switch updates panel label in place");
        Check(ReferenceEquals(entryTrayTargetItem,trayTarget) && trayTarget.Available && trayTarget.Text==beaconLabel, "switch updates tray label in place");
        page="";
        EntryInvoke(atlas);
        Check(page=="", "replaced target is no longer navigable");
        PressPanelKey(Key.S);
        Check(page==beacon && !entryPanel!.IsVisible, "S follows the current injected target");

        OpenEntryPanel();
        page="";
        SetEntryTarget("   ", "ignored label");
        Check(entryTargetPage==null && entryTargetLabel==null, "blank page normalizes to no target");
        Check(!TargetShown && targetButton.Visibility==Visibility.Collapsed && entryTargetButtonLabel!.Text=="", "clearing hides open-panel target");
        Check(!entryPanelOrder.Contains(targetButton) && entryPanelOrder.Count==4 && entryPanelOrder[1]==entryAssistantButton, "clearing removes target from keyboard order");
        Check(!trayTarget.Available && !trayTarget.Enabled && trayTarget.Text=="", "clearing hides tray target");
        page="";
        PressPanelKey(Key.S);
        Check(page=="", "S is ignored after target is cleared");
        EntryInvoke(beacon);
        Check(page=="", "cleared target is no longer navigable");

        SetEntryTarget(beacon,"   ");
        Check(entryTargetPage==null && !TargetShown && !trayTarget.Available, "missing label means no business entry");
        SetEntryTarget(null,beaconLabel);
        Check(entryTargetPage==null && !TargetShown && !trayTarget.Available, "missing page means no business entry");

        SetEntryTarget("  "+beacon+"  ","  "+beaconLabel+"  ");
        Check(entryTargetPage==beacon && entryTargetLabel==beaconLabel && TargetShown && trayTarget.Available && trayTarget.Text==beaconLabel, "target text is normalized");
        int panelOrderCount = entryPanelOrder.Count;
        int trayItemCount = entryTrayMenu.Items.Count;
        for(int i=0;i<12;i++) SetEntryTarget("fictional-project-"+i,"虚构项目 "+i);
        SetEntryTarget(beacon,beaconLabel);
        SetEntryTarget(beacon,beaconLabel);
        Check(entryPanelOrder.Count==panelOrderCount && entryPanelOrder.Count(b=>ReferenceEquals(b,targetButton))==1, "switching never duplicates panel button");
        Check(entryTrayMenu.Items.Count==trayItemCount && ReferenceEquals(entryTrayTargetItem,trayTarget), "switching never duplicates tray item");

        OpenEntryPanel();
        Check(entryPanel!.IsVisible, "panel open before host restore");
        PrepareEntryRestore();
        Check(entryPanel!=null && !entryPanel.IsVisible && entryBall.IsVisible && !entryDisposed, "restore preparation only closes transient panel");
        Check(entryTargetPage==beacon && trayTarget.Available, "restore preparation keeps injected target");
        page="";
        EntryInvoke(beacon);
        Check(page==beacon, "entry remains usable after restore preparation");

        OpenEntryPanel();
        EntrySuspend();
        Check(!entryBall!.IsVisible && !entryPanel!.IsVisible, "lock signal hides surfaces");
        EntryResume();
        Check(entryBall.IsVisible, "unlock signal restores ball");

        ConfigureEntry(false,true,"#8FAFFF",true);
        Check(!entryBall.IsVisible && entryTray?.Visible==true && trayTarget.Available && HideToTray() && !IsVisible, "resident only keeps target and hides window");
        PrepareEntryRestore();
        Check(!entryDisposed && entryTrayTargetItem?.Available==true, "restore preparation is safe while already hidden");

        ConfigureEntry(true,true,"#206852",false);
        Check(entryBall!.IsVisible && entryTray!.Visible && entryTrayTargetItem!.Text==beaconLabel, "reconfiguring surfaces keeps the target");
        EntryRequestExit();
        Check(!HideToTray() && entryDisposed && entryBall==null && entryTray==null && entryPanel==null, "explicit exit releases windows and surfaces");
        Check(!entryEventsHooked && entryTrayMenu==null && entryTrayTargetItem==null && entryTrayIcon==null && entryTrayBoldFont==null, "explicit exit releases tray resources and events");
        Check(entryPanelOrder.Count==0 && entryTargetButton==null && entryTargetButtonLabel==null && entryTargetPage==null && entryTargetLabel==null, "explicit exit releases panel target state");
        Check(entryBallRoot==null && entryBallMenu==null && entryBallSlide==null && entryBallGradient==null, "explicit exit releases ball resources");
        DisposeEntry();
        SetEntryTarget(atlas,atlasLabel);
        ConfigureEntry(true,true,"#206852",false);
        PrepareEntryRestore();
        Check(entryDisposed && entryTargetPage==null && entryTray==null && entryBall==null && entryPanel==null, "post-dispose calls are idempotent no-ops");
    }
}
