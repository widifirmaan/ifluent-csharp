using iFluent.Services;
using IphoneFluent.AppleProtocol;
using IphoneFluent.AppleProtocol.Usbmux;

namespace iFluent.Pages.Onboarding;

// USB onboarding: the modal workflow shown when an iPhone is plugged in via USB.
// Reset confirmation -> USB pairing flow (Trust, Wi-Fi sync, Developer Mode, RemotePairing, DDI, tunnel) ->
// PIN prompt -> optional Tailscale prompt -> "unplug USB" -> automatic Wi-Fi connect after unplug.
public partial class OnboardingController
{
    // Proses ini menghubungkan ke Wi-Fi setelah kabel USB dicabut.
    // Jika record belum punya RemotePairing, proses berhenti; jika ada, tunggu 1.3 detik lalu coba 2x.
    private async Task<bool> HandleUsbDetachedAsync(string? udid)
    {
        if (_app.IsShuttingDown || _app.LifetimeToken.IsCancellationRequested)
        {
            return false;
        }
        _app.Log($"[USB] Handoff Wi-Fi dimulai setelah kabel dicabut (udid={AppController.ShortUdid(udid ?? "")}).");

        await _app.Mirror.TeardownForOnboardingAsync(_app.LifetimeToken).ConfigureAwait(false);
        _app.Mirror.SetExternalStatus(ConnectionPhase.SearchingWifi, "USB unplugged. Activating wireless control...", 10);

        if (string.IsNullOrWhiteSpace(udid))
        {
            _app.Log("[USB] Handoff Wi-Fi batal: UDID tidak diketahui.");
            return false;
        }

        var record = _app.Vault.LoadDevice(udid);
        if (record is null || record.RemotePairingIdentity is null)
        {
            _app.Mirror.SetExternalStatus(ConnectionPhase.Idle, "USB unplugged before wireless pairing completed.", 0);
            _app.Log("[USB] Handoff Wi-Fi batal: vault tidak punya RemotePairing identity untuk iPhone ini.");
            return false;
        }

        // Allow iOS time to transition coredevice/remotepairingd listener onto Wi-Fi after unplug.
        _app.Log("[USB] Menunggu 1,3 detik agar listener remotepairingd iPhone pindah ke Wi-Fi.");
        try { await Task.Delay(1300, _app.LifetimeToken).ConfigureAwait(false); }
        catch (OperationCanceledException) { return false; }

        await _app.Mirror.ConnectWifiRecordAsync(record, maxAttempts: 2).ConfigureAwait(false);
        _app.Log($"[USB] Handoff Wi-Fi selesai; connected={_app.Mirror.IsConnected}.");
        return _app.Mirror.IsConnected;
    }
}
