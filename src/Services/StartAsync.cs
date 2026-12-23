using System.Collections.ObjectModel;
using System.Net.NetworkInformation;
using IphoneFluent.AppleProtocol.Security;
using IphoneFluent.AppleProtocol.Usbmux;
using Microsoft.UI.Dispatching;

namespace iFluent.Services;

// Application-level state shared by every page: vault, preferences, Tailscale, log, mirroring, onboarding.
// Owns the USB watcher loop and exposes settings actions to the Settings page.
public partial class AppController
{
    public Task StartAsync()
    {
        _log.StartSession();
        _usbWatcherTask = Task.Run(() => RunUsbLoopAsync(_lifetimeCts.Token));
        RefreshSavedDevices();
        _ = RefreshTailscaleSafeAsync();
        return Task.CompletedTask;
    }
}
