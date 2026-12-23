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
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        try { await PrepareShutdownAsync(fastShutdown: true).ConfigureAwait(false); } catch { }

        NetworkChange.NetworkAvailabilityChanged -= OnNetworkAvailabilityChanged;
        Mirror.Dispose();
        try { _preferences.Dispose(); } catch { }
        try { await _log.DisposeAsync().ConfigureAwait(false); } catch { }
    }
}
