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
    public async Task PrepareShutdownAsync(bool fastShutdown = true)
    {
        if (Interlocked.Exchange(ref _shutdownStartedFlag, 1) != 0)
        {
            return;
        }
        _isShuttingDown = true;
        Onboarding.CancelInFlightFlow(resetDeclinedFlag: true);
        try { _lifetimeCts.Cancel(); } catch { }

        try
        {
            await Mirror.ShutdownAsync(fastShutdown).ConfigureAwait(false);
        }
        catch
        {
        }

        try
        {
            using var postCts = new CancellationTokenSource(TimeSpan.FromMilliseconds(900));
            if (_usbWatcherTask is not null)
            {
                await Task.WhenAny(_usbWatcherTask, Task.Delay(200, postCts.Token)).ConfigureAwait(false);
            }
        }
        catch
        {
        }
    }
}
