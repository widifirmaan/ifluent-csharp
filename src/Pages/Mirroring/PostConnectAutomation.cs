using iFluent.Services;
using IphoneFluent.AppleProtocol.Services;

namespace iFluent.Pages.Mirroring;

// Automation applied whenever mirroring starts (fresh connect or resume from tray).
//
// Rules:
// - Mute iPhone (hold VolumeDown 10s) only after PC audio forwarding is actually running.
// - Dim iPhone (hold BrightnessDown 10s) whenever auto-dim is enabled.
// - Both run in the background so the 10s holds never block the transition lock; they are cancelled
//   when the session ends or the window is hidden to tray.
public sealed partial class MirroringController
{
    private void SchedulePostConnectMuteAndDim()
    {
        var prefs = _app.Preferences.Current;
        CancelPostConnectTask();
        var postCts = new CancellationTokenSource();
        Volatile.Write(ref _postConnectCts, postCts);
        var token = postCts.Token;

        if (Volatile.Read(ref _hid) is not { } hid)
        {
            return;
        }

        _app.Log($"[HID] Mute/dim pasca-connect dijadwalkan: autoMute={prefs.AutoMuteOnConnect && _isAudioForwardedToPc && !_isIphoneSilent}, autoDim={prefs.AutoDimScreenOnConnect}.");
        _ = Task.Run(async () =>
        {
            try
            {
                if (prefs.AutoMuteOnConnect && _isAudioForwardedToPc && !_isIphoneSilent)
                {
                    _app.Log("[HID] Auto-mute: menahan VolumeDown 10 detik.");
                    await MuteIphoneAsync(hid, token).ConfigureAwait(false);
                    if (ReferenceEquals(Volatile.Read(ref _hid), hid))
                    {
                        _isIphoneSilent = true;
                        _app.Log("[HID] Auto-mute selesai; volume iPhone di minimum.");
                    }
                }

                if (prefs.AutoDimScreenOnConnect)
                {
                    try { await Task.Delay(150, token).ConfigureAwait(false); } catch (OperationCanceledException) { return; }
                    _app.Log("[HID] Auto-dim: menahan BrightnessDown 10 detik.");
                    if (await hid.DimScreenAsync(ct: token).ConfigureAwait(false))
                    {
                        _app.Log("[HID] Auto-dim selesai; kecerahan iPhone di minimum.");
                    }
                }
            }
            catch (OperationCanceledException)
            {
                _app.Log("[HID] Mute/dim pasca-connect dibatalkan karena mirror berhenti.");
            }
            catch (Exception ex)
            {
                _app.Log($"[HID] Mute/dim pasca-connect gagal: {ex.Message}");
            }
        });
    }
}
