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
    // Exit from the tray is the only path that actually closes the app:
    // restore brightness/volume, lock the iPhone, then let the window close.
    private async void ExitFromTray()
    {
        _exitRequested = true;
        _tray?.RemoveTrayIcon();
        try
        {
            await Controller.Mirror.LockBeforeExitAsync();
        }
        catch
        {
        }
        _allowImmediateClose = true;
        Close();
    }
}
