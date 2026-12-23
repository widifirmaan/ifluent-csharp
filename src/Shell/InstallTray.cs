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

// Application shell: navigation between Mirroring / Notifications / Settings pages, window sizing to the
// video aspect, the window-scoped alert modal + InfoBar, tray icon integration, dialog serialization and
// onboarding prompt wiring. Page-specific behavior lives in each page's folder.
public partial class MainWindow
{
    private void InstallTray()
    {
        try
        {
            _hwnd = WindowNative.GetWindowHandle(this);
            if (_hwnd == 0) return;

            Controller.Mirror.AttachClipboardWindowHandle(_hwnd);
            _tray = new TrayIcon(_hwnd, Path.Combine(AppContext.BaseDirectory, "app.ico"));
            _tray.ShowRequested += () => _ = ShowFromTrayAsync();
            _tray.ExitRequested += ExitFromTray;
            _tray.ClipboardUpdated += () => Controller.Mirror.NotifyClipboardUpdatedFromWindowHook();
            _tray.SessionEnding += () => { };
            _tray.EndSessionConfirmed += confirmed =>
            {
                if (confirmed)
                {
                    _exitRequested = true;
                    Controller.ShutdownSynchronouslyOnExit(2200);
                }
                else
                {
                    _exitRequested = false;
                }
            };
        }
        catch
        {
        }
    }
}
