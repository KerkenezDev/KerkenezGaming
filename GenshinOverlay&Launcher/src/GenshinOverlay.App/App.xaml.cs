using System.Windows;

namespace GenshinOverlay.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // Phase 2 will initialize the system tray host, flyout window, and Genshin process monitor here.
    }
}
