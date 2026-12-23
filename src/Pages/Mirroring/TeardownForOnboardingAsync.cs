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
    // Proses ini memutus sesi wireless yang sedang aktif sebelum setup USB dimulai (tanpa auto-lock).
    public async Task TeardownForOnboardingAsync(CancellationToken ct)
    {
        // Abort any in-flight Wi-Fi (re)connect started before USB was plugged, otherwise it can finish
        // after teardown and re-attach live services (briefly showing the auto-unlock modal).
        CancelInFlightConnect();
        await _transitionLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await TeardownLocked(allowAutoLock: false).ConfigureAwait(false);
        }
        finally
        {
            _transitionLock.Release();
        }
    }
}
