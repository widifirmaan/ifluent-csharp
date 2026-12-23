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
        Trace.Step("src/Pages/Mirroring/AttachLiveServicesLocked.cs:24", "enter method");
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
            Trace.Step("src/Pages/Mirroring/AttachLiveServicesLocked.cs:33", "enter try");
            var hid = await HidController.ConnectAsync(session, ct).ConfigureAwait(false);
            Volatile.Write(ref _hid, hid);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            Trace.Step("src/Pages/Mirroring/AttachLiveServicesLocked.cs:38", "enter catch");
            throw;
        }
        catch (Exception ex)
        {
            Trace.Step("src/Pages/Mirroring/AttachLiveServicesLocked.cs:42", "enter catch");
            _app.Log($"[HID] Could not connect HID channels: {ex.Message}");
        }

        try
        {
            Trace.Step("src/Pages/Mirroring/AttachLiveServicesLocked.cs:47", "enter try");
            if (session.Rsd.TryGetService(OrientationServiceClient.RsdServiceName, out _))
            {
                Trace.Step("src/Pages/Mirroring/AttachLiveServicesLocked.cs:49", "enter if");
                _orientation = await OrientationServiceClient.CreateAsync(session, ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            Trace.Step("src/Pages/Mirroring/AttachLiveServicesLocked.cs:54", "enter catch");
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
            Trace.Step("src/Pages/Mirroring/AttachLiveServicesLocked.cs:67", "enter try");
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
            Trace.Step("src/Pages/Mirroring/AttachLiveServicesLocked.cs:79", "enter catch");
            _hasFirstVideoFrame = true;
            _lockState.BeginAutoUnlock(false);
            _presenter.SetPrivacyBlur(false);
            _app.Log($"[Display] Screen stream failed: {ex.Message}");
            _app.RaiseBanner($"Screen stream unavailable (Developer Mode or DDI required): {ex.Message}", BannerKind.Warning);
        }

        if (willAutoUnlock && Volatile.Read(ref _hid) is not null && pinRecord is not null)
        {
            Trace.Step("src/Pages/Mirroring/AttachLiveServicesLocked.cs:88", "enter if");
            Trace.Step("src/Pages/Mirroring/AttachLiveServicesLocked.cs:89", "before await");
            await _lockState.RunAutoUnlockIfNeededAsync(Volatile.Read(ref _hid), pinRecord, ct).ConfigureAwait(false);
        }
        else if (Volatile.Read(ref _displaySession) is not null)
        {
            Trace.Step("src/Pages/Mirroring/AttachLiveServicesLocked.cs:92", "enter else if");
            // Keep the privacy blur until the first frame is actually presented; the UI clears it
            // on the state change raised from OnVideoAccessUnitReceived.
            RaiseStateChanged();
        }

        Trace.Step("src/Pages/Mirroring/AttachLiveServicesLocked.cs:100", "before await");
        await AttachClipboardLocked(session, ct).ConfigureAwait(false);

        if (Volatile.Read(ref _hid) is { } liveHid)
        {
            _ = Task.Run(() => liveHid.PrewarmKeyboardSurfaceAsync(_lifetimeCts.Token));
            _ = Task.Run(() => RunKeyboardPresenceLoopAsync(liveHid, session, _lifetimeCts.Token));
        }

        var prefs = _app.Preferences.Current;
        if (prefs.AutoForwardAudioOnConnect && Volatile.Read(ref _displaySession) is not null)
        {
            Trace.Step("src/Pages/Mirroring/AttachLiveServicesLocked.cs:162", "enter if");
            StartAudioForwarding(prefs);
        }

        // Auto-mute only after PC audio forwarding is actually running.
        if (prefs.AutoMuteOnConnect && _isAudioForwardedToPc && Volatile.Read(ref _hid) is { } muteHid && !_isIphoneSilent)
        {
            try
            {
                await MuteIphoneAsync(muteHid, ct).ConfigureAwait(false);
                _isIphoneSilent = true;
                _app.Log("[HID] Auto-muted iPhone after audio forwarding started.");
            }
            catch (Exception ex)
            {
                _app.Log($"[HID] Auto-mute failed: {ex.Message}");
            }
        }

        if (prefs.AutoDimScreenOnConnect && Volatile.Read(ref _hid) is { } dimHid)
        {
            try { await Task.Delay(150, ct).ConfigureAwait(false); } catch (OperationCanceledException) { }
            try
            {
                Trace.Step("src/Pages/Mirroring/AttachLiveServicesLocked.cs:170", "enter try");
                if (await dimHid.DimScreenAsync(ct: ct).ConfigureAwait(false))
                {
                    Trace.Step("src/Pages/Mirroring/AttachLiveServicesLocked.cs:172", "enter if");
                    _app.Log("[HID] Auto-dimmed iPhone screen on connect.");
                }
            }
            catch (Exception ex)
            {
                Trace.Step("src/Pages/Mirroring/AttachLiveServicesLocked.cs:177", "enter catch");
                _app.Log($"[HID] {ex.Message}");
            }
        }

        RaiseStateChanged();
    }
}
