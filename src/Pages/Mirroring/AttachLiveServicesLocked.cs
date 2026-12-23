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
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _app.Log($"[HID] Could not connect HID channels: {ex.Message}");
        }

        try
        {
            if (session.Rsd.TryGetService(OrientationServiceClient.RsdServiceName, out _))
            {
                _orientation = await OrientationServiceClient.CreateAsync(session, ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            _app.Log($"[Orientation] Service unavailable: {ex.Message}");
        }

        StoredDeviceRecord? pinRecord = isWifiAutoUnlock && Volatile.Read(ref _hid) is not null
            ? _vault.LoadDevice(session.Device.Udid)
            : null;
        bool willAutoUnlock = pinRecord is not null && !pinRecord.NoPin && !string.IsNullOrWhiteSpace(pinRecord.Pin);

        _lockState.BeginAutoUnlock(willAutoUnlock);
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
            if (display.AudioStartupError is { } audioErr)
            {
                _app.Log($"[Audio] CoreDevice audio stream unavailable: {audioErr}");
            }
        }
        catch (Exception ex)
        {
            _hasFirstVideoFrame = true;
            _lockState.BeginAutoUnlock(false);
            _presenter.SetPrivacyBlur(false);
            _app.Log($"[Display] Screen stream failed: {ex.Message}");
            _app.RaiseBanner($"Screen stream unavailable (Developer Mode or DDI required): {ex.Message}", BannerKind.Warning);
        }

        if (willAutoUnlock && Volatile.Read(ref _hid) is not null && pinRecord is not null)
        {
            await _lockState.RunAutoUnlockIfNeededAsync(Volatile.Read(ref _hid), pinRecord, ct).ConfigureAwait(false);
        }
        else if (Volatile.Read(ref _displaySession) is not null)
        {
            // Keep the privacy blur until the first frame is actually presented; the UI clears it
            // on the state change raised from OnVideoAccessUnitReceived.
            RaiseStateChanged();
        }

        await AttachClipboardLocked(session, ct).ConfigureAwait(false);

        if (Volatile.Read(ref _hid) is { } liveHid)
        {
            _ = Task.Run(() => liveHid.PrewarmKeyboardSurfaceAsync(_lifetimeCts.Token));
            _ = Task.Run(() => RunKeyboardPresenceLoopAsync(liveHid, session, _lifetimeCts.Token));
        }

        var prefs = _app.Preferences.Current;
        if (prefs.AutoForwardAudioOnConnect && Volatile.Read(ref _displaySession) is not null)
        {
            StartAudioForwarding(prefs);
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
            _ = Task.Run(async () =>
            {
                try
                {
                    if (prefs.AutoMuteOnConnect && _isAudioForwardedToPc && !_isIphoneSilent)
                    {
                        await MuteIphoneAsync(hidForPostConnect, postToken).ConfigureAwait(false);
                        if (ReferenceEquals(Volatile.Read(ref _hid), hidForPostConnect))
                        {
                            _isIphoneSilent = true;
                            _app.Log("[HID] Auto-muted iPhone after audio forwarding started.");
                        }
                    }

                    if (prefs.AutoDimScreenOnConnect)
                    {
                        try { await Task.Delay(150, postToken).ConfigureAwait(false); } catch (OperationCanceledException) { return; }
                        if (await hidForPostConnect.DimScreenAsync(ct: postToken).ConfigureAwait(false))
                        {
                            _app.Log("[HID] Auto-dimmed iPhone screen on connect.");
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                }
                catch (Exception ex)
                {
                    _app.Log($"[HID] Post-connect mute/dim failed: {ex.Message}");
                }
            });
        }

        RaiseStateChanged();
    }
}
