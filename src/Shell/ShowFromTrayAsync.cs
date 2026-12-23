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
    // Shows the window again from the tray and resumes mirroring.
    public async Task ShowFromTrayAsync()
    {
        if (_closingStarted) return;
        try
        {
            if (_hwnd != 0)
            {
                ShowWindow(_hwnd, SwRestore);
                SetForegroundWindow(_hwnd);
            }
            Activate();
            ShowMirrorPage();
            // Resume the paused stream if the session is still alive; otherwise reconnect fresh.
            await Controller.Mirror.ResumeMirrorFromTrayAsync();
            await Controller.Mirror.ResumeMirrorAsync();
        }
        catch
        {
        }
    }
}
