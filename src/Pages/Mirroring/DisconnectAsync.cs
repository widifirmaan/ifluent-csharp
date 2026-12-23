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
    public async Task DisconnectAsync(bool cancelOnboarding = true)
    {
        CancelInFlightConnect();
        if (cancelOnboarding)
        {
            _app.Onboarding.CancelInFlightFlow(resetDeclinedFlag: true);
        }
        else
        {
        }

        bool acquired = await _transitionLock.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        try
        {
            if (acquired)
            {
                await TeardownLocked(allowAutoLock: true).ConfigureAwait(false);
                if (!_app.IsShuttingDown)
                {
                    _app.RefreshSavedDevices();
                    SetStatus(ConnectionPhase.Idle, string.Empty, 0);
                }
            }
            else
            {
                _app.Log("[Session] Disconnect skipped hardware teardown: another transition is still running.");
            }
        }
        finally
        {
            if (acquired)
            {
                _transitionLock.Release();
            }
        }
    }
}
