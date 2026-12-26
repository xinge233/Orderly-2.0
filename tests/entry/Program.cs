using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Orderly.Desktop;

// Exercise the exact production WPF controls without a live workspace or system settings.
sealed partial class Workbench : Window
{
    string page = "";
    void EntryNavigate(string id) => page=id;
    static void Check(bool ok, string name)
    {
        if(!ok) throw new InvalidOperationException(name);
        Console.WriteLine("PASS "+name);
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
        Show();
        Check(!HideToTray() && entryTray==null && entryBall==null, "entry disabled at startup");
        ConfigureEntry(true,false,"#146A60",true);
        Check(entryBall?.IsVisible==true && entryTray==null,"floating only");
        OpenEntryPanel();
        Check(entryPanel?.IsVisible==true && entryAssistantButton!=null,"native quick panel");
        var panel = entryPanel!;
        var bitmap=new RenderTargetBitmap((int)panel.ActualWidth,(int)panel.ActualHeight,96,96,PixelFormats.Pbgra32);
        bitmap.Render(panel);
        var encoder=new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        Directory.CreateDirectory(".dev/tests");
        using(var output=File.Create(".dev/tests/entry-preview.png")) encoder.Save(output);
        entryAssistantButton!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(page=="assistant","assistant navigation");
        EntrySuspend();
        Check(!entryBall!.IsVisible && !panel.IsVisible,"lock signal hides surfaces");
        EntryResume();
        Check(entryBall.IsVisible,"unlock signal restores ball");
        ConfigureEntry(false,true,"#8FAFFF",true);
        Check(!entryBall.IsVisible && entryTray?.Visible==true && HideToTray() && !IsVisible,"resident only");
        ConfigureEntry(true,true,"#206852",false);
        Check(entryBall.IsVisible && entryTray!.Visible,"both surfaces enabled");
        EntryRequestExit();
        Check(!HideToTray() && entryDisposed && entryBall==null && entryTray==null && entryPanel==null,"explicit exit releases surfaces");
    }
}
