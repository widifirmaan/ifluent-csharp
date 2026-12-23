using System.Diagnostics;
using System.Runtime.InteropServices;
using iFluent.Pages.Mirroring;
using iFluent.Pages.Onboarding;
using iFluent.Services;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.UI;
using WinRT.Interop;

namespace iFluent;

public partial class MainWindow
{
    // Runs after the window has closed (Exit from tray or Windows shutdown).
    private void MainWindow_Closed(object sender, WindowEventArgs args)
    {
        _closingStarted = true;
        Controller.StateChanged -= RefreshShellUi;
        Controller.BannerNotification -= ShowBanner;
        SettingsPage.OnHidden();
        try { _tray?.Dispose(); } catch { }
        Controller.Mirror.DetachClipboardWindowHandle();
        Controller.ShutdownSynchronouslyOnExit(_allowImmediateClose ? 800 : 2200);
        _ = Controller.DisposeAsync();
    }
}
