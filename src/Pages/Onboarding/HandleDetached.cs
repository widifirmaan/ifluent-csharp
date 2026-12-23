using iFluent.Services;
using IphoneFluent.AppleProtocol;
using IphoneFluent.AppleProtocol.Usbmux;

namespace iFluent.Pages.Onboarding;

// USB onboarding: the modal workflow shown when an iPhone is plugged in via USB.
// Reset confirmation -> USB pairing flow (Trust, Wi-Fi sync, Developer Mode, RemotePairing, DDI, tunnel) ->
// PIN prompt -> optional Tailscale prompt -> "unplug USB" -> automatic Wi-Fi connect after unplug.
public partial class OnboardingController
{
    // Proses ini dipanggil saat iPhone dicabut dari USB.
    // Jika setup sudah selesai (readyForUnplugWifi), sesi Wi-Fi diaktifkan otomatis setelah jeda 1.3 detik.
    // Jika setup belum selesai, flow dibatalkan dan status kembali idle/error.
    public void HandleDetached(uint detachedDeviceId)
    {
        string? unpluggedUdid;
        bool readyForWifi;
        bool declined;
        CancellationTokenSource? ctsToCancel;

        lock (_sync)
        {
            if (_activeUsbDeviceId != detachedDeviceId)
            {
                return;
            }
            unpluggedUdid = _activeUsbUdid;
            readyForWifi = _usbReadyForUnplugWifi;
            declined = _usbDeclinedOnCurrentPlug;
            ctsToCancel = _flowCts;

            _activeUsbDeviceId = null;
            _activeUsbUdid = null;
            _usbReadyForUnplugWifi = false;
            _usbDeclinedOnCurrentPlug = false;
            _flowCts = null;
        }

        if (readyForWifi)
        {
            _app.Log($"[USB] Unplugged DeviceID={detachedDeviceId}. Switching to Wi-Fi...");
            _ = Task.Run(async () =>
            {
                try
                {
                    bool connected = await HandleUsbDetachedAsync(unpluggedUdid).ConfigureAwait(false);
                    if (!connected && !_app.IsShuttingDown)
                    {
                        _app.Log("[USB] Post-unplug Wi-Fi handoff did not connect; leaving session idle.");
                    }
                }
                catch (OperationCanceledException)
                {
                }
                catch (Exception ex)
                {
                    _app.Log($"[USB] Post-unplug Wi-Fi handoff failed: {ex.Message}");
                    if (!_app.IsShuttingDown)
                    {
                        _app.Mirror.SetExternalStatus(ConnectionPhase.Idle, string.Empty, 0);
                    }
                }
            }, _app.LifetimeToken);
            return;
        }

        if (ctsToCancel is not null)
        {
            try { ctsToCancel.Cancel(); } catch { }
        }

        if (!declined && _app.Mirror.IsConnected == false && !_app.IsShuttingDown)
        {
            const string abortedMsg = "USB disconnected during pairing setup. Plug your iPhone back into USB to restart from the beginning.";
            _app.Mirror.SetExternalStatus(ConnectionPhase.Error, abortedMsg, 0);
            _app.RaiseBanner(abortedMsg, BannerKind.Warning);
        }
        _app.Log($"[USB] Unplugged DeviceID={detachedDeviceId} before setup completed; pairing failed and will restart cleanly when reconnected.");
    }
}
