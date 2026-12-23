using System.Collections.ObjectModel;
using System.Net.NetworkInformation;
using IphoneFluent.AppleProtocol.Security;
using IphoneFluent.AppleProtocol.Usbmux;
using Microsoft.UI.Dispatching;

namespace iFluent.Services;

// Application-level state shared by every page: vault, preferences, Tailscale, log.
// Owns the USB watcher loop and exposes settings actions to the Settings page.
public partial class AppController
{
    public async Task<TailscaleStatusSnapshot> RefreshTailscaleAsync()
    {
        var snap = await _tailscale.RefreshStatusAsync(_lifetimeCts.Token).ConfigureAwait(false);
        ApplyTailscaleSnapshot(snap);
        return snap;
    }
}
