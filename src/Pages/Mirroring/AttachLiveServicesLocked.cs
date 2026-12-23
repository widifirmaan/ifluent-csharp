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
    // Proses ini menyalakan semua layanan setelah tunnel + RSD siap: HID, orientation, display stream,
    // auto-unlock PIN, clipboard server, keyboard presence, audio forwarding, auto-dim.
    // Jika layanan opsional gagal (HID, orientation, display, clipboard), kegagalannya dicatat dan sesi tetap jalan.
    private async Task AttachLiveServicesLocked(IphoneSession session, bool isWifiAutoUnlock, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        // USB onboarding just started: never attach a Wi-Fi session (would show the Unlocking modal) mid-setup.
        if (_app.Onboarding.IsFlowActive)
        {
            throw new OperationCanceledException("USB onboarding is active.");
        }
        _hasFirstVideoFrame = false;
        _lockState.Reset();
        Volatile.Write(ref _session, session);
        _presenter.ResetStream(preservePrivacyBlur: true);
        _presenter.SuppressExternalLockTransitions(suppressDetectMs: isWifiAutoUnlock ? 6500 : 1200);

        try
        {
            var hid = await HidController.ConnectAsync(session, ct).ConfigureAwait(false);
            Volatile.Write(ref _hid, hid);
            _app.Log($"[HID] HID tersambung untuk {session.Device.Name} (indigo + universal).");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _app.Log($"[HID] Gagal menyambung HID ({ex.Message}); sesi lanjut tanpa input sentuh/keyboard.");
        }

        try
        {
            if (session.Rsd.TryGetService(OrientationServiceClient.RsdServiceName, out _))
            {
                _orientation = await OrientationServiceClient.CreateAsync(session, ct).ConfigureAwait(false);
                _app.Log("[Orientation] Service orientasi siap.");
            }
            else
            {
                _app.Log("[Orientation] Service orientasi tidak ada di daftar RSD; rotasi otomatis nonaktif.");
            }
        }
        catch (Exception ex)
        {
            _app.Log($"[Orientation] Service orientasi gagal dibuat ({ex.Message}); rotasi otomatis nonaktif.");
        }

        StoredDeviceRecord? pinRecord = isWifiAutoUnlock && Volatile.Read(ref _hid) is not null
            ? _vault.LoadDevice(session.Device.Udid)
            : null;
        bool willAutoUnlock = pinRecord is not null && !pinRecord.NoPin && !string.IsNullOrWhiteSpace(pinRecord.Pin);

        _lockState.BeginAutoUnlock(willAutoUnlock);
        _app.Log($"[Session] Attach layanan dimulai: autoUnlock={willAutoUnlock} (PIN={(willAutoUnlock ? "ada" : "tidak")}), status stream diset '{(willAutoUnlock ? "Unlocking iPhone..." : "Starting screen stream...")}'.");
        Interlocked.Exchange(ref _lastDisplayRecoveryRestartTickMs, 0);
        SetStatus(_phase, willAutoUnlock ? "Unlocking iPhone..." : "Starting screen stream...", 90);
        try
        {
            var display = await DisplayMediaStreamSession.StartAsync(session, enableAudio: true, ct).ConfigureAwait(false);
            Volatile.Write(ref _latestFaultedDisplay, null);
            Volatile.Write(ref _displaySession, display);
            AttachDisplaySessionEvents(display);
            _ = Task.Run(() => RunDisplayLockMonitorLoopAsync(display, _lifetimeCts.Token));
            // Ask for a keyframe immediately: the stream opens with P-frames the fresh decoder
            // must drop, and waiting for the stall watchdog left the mirror black for seconds.
            _ = display.RequestKeyframeAsync();
            _app.Log($"[Display] Stream layar+suara dimulai (audioAktif={display.IsAudioStreamActive}); keyframe diminta setelah peer SSRC diketahui.");
            if (display.AudioStartupError is { } audioErr)
            {
                _app.Log($"[Audio] Stream audio CoreDevice tidak tersedia: {audioErr}");
            }
        }
        catch (Exception ex)
        {
            _hasFirstVideoFrame = true;
            _lockState.BeginAutoUnlock(false);
            _presenter.SetPrivacyBlur(false);
            _app.Log($"[Display] Stream layar gagal dimulai: {ex.Message}. Mirror tidak tersedia untuk sesi ini; banner peringatan ditampilkan.");
            _app.RaiseBanner($"Screen stream unavailable (Developer Mode or DDI required): {ex.Message}", BannerKind.Warning);
        }

        if (willAutoUnlock && Volatile.Read(ref _hid) is not null && pinRecord is not null)
        {
            _app.Log("[AutoUnlock] PIN tersimpan dan HID siap; menjalankan unlock otomatis setelah stream dimulai.");
            await _lockState.RunAutoUnlockIfNeededAsync(Volatile.Read(ref _hid), pinRecord, ct).ConfigureAwait(false);
        }
        else if (Volatile.Read(ref _displaySession) is not null)
        {
            // Keep the privacy blur until the first frame is actually presented; the UI clears it
            // on the state change raised from OnVideoAccessUnitReceived.
            _app.Log("[Display] Tidak ada auto-unlock; blur privasi dipertahankan sampai frame pertama tampil.");
            RaiseStateChanged();
        }

        await AttachClipboardLocked(session, ct).ConfigureAwait(false);

        if (Volatile.Read(ref _hid) is { } liveHid)
        {
            _app.Log("[HID] Menyiapkan keyboard surface dan loop presence keyboard di background.");
            _ = Task.Run(() => liveHid.PrewarmKeyboardSurfaceAsync(_lifetimeCts.Token));
            _ = Task.Run(() => RunKeyboardPresenceLoopAsync(liveHid, session, _lifetimeCts.Token));
        }

        var prefs = _app.Preferences.Current;
        if (prefs.AutoForwardAudioOnConnect && Volatile.Read(ref _displaySession) is not null)
        {
            StartAudioForwarding(prefs);
        }
        else if (prefs.AutoForwardAudioOnConnect)
        {
            _app.Log("[Audio] Forward otomatis aktif di preferensi tetapi stream display tidak ada; audio tidak diteruskan.");
        }

        // Mute (10s hold) and dim (10s hold) must not block the attach path: this method runs while
        // the controller holds _transitionLock, so awaiting them here froze disconnect, tray pause
        // and reconnect for 20 seconds. Run them in the background and stop them when the session
        // ends (session end cancels a per-session token, not the lifetime token).
        var previousPost = Interlocked.Exchange(ref _postConnectCts, null);
        if (previousPost is not null)
        {
            try { previousPost.Cancel(); } catch (ObjectDisposedException) { }
            previousPost.Dispose();
        }
        var postCts = new CancellationTokenSource();
        Volatile.Write(ref _postConnectCts, postCts);
        var postToken = postCts.Token;
        if (Volatile.Read(ref _hid) is { } hidForPostConnect)
        {
            _app.Log($"[HID] Mute/dim pasca-connect dijadwalkan di background: autoMute={prefs.AutoMuteOnConnect && _isAudioForwardedToPc && !_isIphoneSilent}, autoDim={prefs.AutoDimScreenOnConnect}.");
            _ = Task.Run(async () =>
            {
                try
                {
                    if (prefs.AutoMuteOnConnect && _isAudioForwardedToPc && !_isIphoneSilent)
                    {
                        _app.Log("[HID] Auto-mute: menahan VolumeDown 10 detik.");
                        await MuteIphoneAsync(hidForPostConnect, postToken).ConfigureAwait(false);
                        if (ReferenceEquals(Volatile.Read(ref _hid), hidForPostConnect))
                        {
                            _isIphoneSilent = true;
                            _app.Log("[HID] Auto-mute selesai; volume iPhone di minimum.");
                        }
                    }

                    if (prefs.AutoDimScreenOnConnect)
                    {
                        try { await Task.Delay(150, postToken).ConfigureAwait(false); } catch (OperationCanceledException) { return; }
                        _app.Log("[HID] Auto-dim: menahan BrightnessDown 10 detik.");
                        if (await hidForPostConnect.DimScreenAsync(ct: postToken).ConfigureAwait(false))
                        {
                            _app.Log("[HID] Auto-dim selesai; kecerahan iPhone di minimum.");
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    _app.Log("[HID] Mute/dim pasca-connect dibatalkan karena sesi berakhir atau user memutus.");
                }
                catch (Exception ex)
                {
                    _app.Log($"[HID] Mute/dim pasca-connect gagal: {ex.Message}");
                }
            });
        }

        RaiseStateChanged();
    }
}
