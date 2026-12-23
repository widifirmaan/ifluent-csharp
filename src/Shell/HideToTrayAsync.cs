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
    // Hides the window to the tray: stops the mirror and restores the iPhone, then hides the window.
    private async Task HideToTrayAsync()
    {
        if (_hideToTrayInProgress) return;
        _hideToTrayInProgress = true;
        try
        {
            // Closing to tray must not abort an in-progress USB pairing flow: pairing continues in
            // the tray. Only the mirror is paused; clipboard stays active.
            await Controller.Mirror.MinimizeToTrayAsync();
        }
        catch
        {
        }
        try
        {
            if (_hwnd != 0)
            {
                ShowWindow(_hwnd, SwHide);
            }
        }
        finally
        {
            _hideToTrayInProgress = false;
        }
    }
}
