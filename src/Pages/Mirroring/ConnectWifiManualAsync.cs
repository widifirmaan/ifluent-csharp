using iFluent.Services;
using System.Collections.ObjectModel;
using IphoneFluent.AppleProtocol;
using IphoneFluent.AppleProtocol.Plist;
using IphoneFluent.AppleProtocol.Security;
using IphoneFluent.AppleProtocol.Services;
using IphoneFluent.AppleProtocol.Services.DisplayStream;
using IphoneFluent.AppleProtocol.Tunnel;
using IphoneFluent.Clipboard;
using IphoneFluent.Media;
using Microsoft.UI.Dispatching;

namespace iFluent.Pages.Mirroring;

// The mirroring page logic: owns the live IphoneSession, display/audio stream, HID, orientation, clipboard server.
// It connects over Wi-Fi/Tailscale (ConnectionWireless), starts mirroring, forwards input (InputForwarder),
// handles lock state (LockState) and keeps the stream alive with retries.
public sealed partial class MirroringController : IAsyncDisposable
{
    public async Task ConnectWifiManualAsync(string udid, bool forceTailscaleOverride = false)
    {
        var rec = _vault.LoadDevice(udid);
        if (rec is null)
        {
            _app.RaiseBanner("Device record not found. Connect via USB first.", BannerKind.Warning);
            return;
        }
        await ConnectWifiRecordAsync(rec, maxAttempts: 1, forceTailscaleOverride).ConfigureAwait(false);
    }
}
