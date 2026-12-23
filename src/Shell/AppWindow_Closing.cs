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

// Application shell: window closing and tray behavior.
//
// Rules:
// - X hides the window to the tray (does not close the app).
// - Exit from the tray is the only path that actually closes the app.
// - Windows shutdown (WM_ENDSESSION) closes the app immediately.
public partial class MainWindow
{
    private void AppWindow_Closing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_allowImmediateClose || _exitRequested)
        {
            return;
        }

        // Close button hides to tray instead of closing the app.
        args.Cancel = true;
        if (_hideToTrayInProgress)
        {
            return;
        }
        _ = HideToTrayAsync();
    }
}
