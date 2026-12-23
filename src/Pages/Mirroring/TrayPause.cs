using iFluent.Services;
using IphoneFluent.AppleProtocol;
using IphoneFluent.AppleProtocol.Services;
using IphoneFluent.AppleProtocol.Services.DisplayStream;

namespace iFluent.Pages.Mirroring;

// Tray behavior for the window close (X) button: undim + unmute the iPhone, stop PC audio forwarding and
// the mirror stream, then keep the clipboard server running in the tray.
public sealed partial class MirroringController
{
    // Called when the window is hidden to tray. Unlike a full disconnect, the tunnel/HID/session stay
    // attached because the clipboard server keeps using them; only the mirror stream and PC audio stop.
    public async Task MinimizeToTrayAsync()
    {
        if (_app.IsShuttingDown)
        {
            return;
        }
        if (!await _transitionLock.WaitAsync(TimeSpan.FromMilliseconds(2500)).ConfigureAwait(false))
        {
            return;
        }
        try
        {
            _hasFirstVideoFrame = false;
            var postConnect = Interlocked.Exchange(ref _postConnectCts, null);
            if (postConnect is not null)
            {
                try { postConnect.Cancel(); } catch (ObjectDisposedException) { }
                postConnect.Dispose();
            }

            var displaySession = Interlocked.Exchange(ref _displaySession, null);
            if (displaySession is not null)
            {
                displaySession.AccessUnitReceived -= OnVideoAccessUnitReceived;
                displaySession.AudioAccessUnitReceived -= OnAudioAccessUnitReceived;
                try { await displaySession.DisposeAsync().ConfigureAwait(false); } catch { }
            }

            _resumeAudioAfterTray = _isAudioForwardedToPc;
            UnforwardAudio();

            if (Volatile.Read(ref _hid) is { } hid)
            {
                // Undim holds BrightnessUp 5s and unmute holds VolumeUp 5s.
                using var restoreCts = new CancellationTokenSource(TimeSpan.FromMilliseconds(12000));
                await RestoreIphoneForStopAsync(hid, restoreCts.Token).ConfigureAwait(false);
            }

            _presenter.ResetStream(preservePrivacyBlur: true);
            _app.Log("[Session] Hidden to tray: mirror paused, clipboard kept running.");
            RaiseStateChanged();
        }
        finally
        {
            try { _transitionLock.Release(); } catch { }
        }
    }

    // Called when the window is shown again from the tray: restart only the mirror stream (and audio if it was on).
    public async Task ResumeMirrorFromTrayAsync()
    {
        if (_app.IsShuttingDown)
        {
            return;
        }
        if (!await _transitionLock.WaitAsync(TimeSpan.FromMilliseconds(1500)).ConfigureAwait(false))
        {
            return;
        }
        try
        {
            var session = _session;
            if (session is null)
            {
                _resumeAudioAfterTray = false;
                return;
            }
            if (_displaySession is not null)
            {
                return;
            }

            try
            {
                using var restartCts = CancellationTokenSource.CreateLinkedTokenSource(_lifetimeCts.Token);
                restartCts.CancelAfter(TimeSpan.FromSeconds(6));
                var fresh = await DisplayMediaStreamSession.StartAsync(session, enableAudio: true, restartCts.Token).ConfigureAwait(false);
                if (_app.IsShuttingDown || !ReferenceEquals(_session, session))
                {
                    try { await fresh.DisposeAsync().ConfigureAwait(false); } catch { }
                    return;
                }
                Volatile.Write(ref _displaySession, fresh);
                _presenter.SuppressExternalLockTransitions(suppressDetectMs: 1200);
                _audioPresenter.ResetStreamBuffer();
                AttachDisplaySessionEvents(fresh);
                if (fresh.AudioStartupError is { } audioErr)
                {
                    _app.Log($"[Audio] CoreDevice audio stream unavailable: {audioErr}");
                }
                _ = Task.Run(() => RunDisplayLockMonitorLoopAsync(fresh, _lifetimeCts.Token));
                _ = fresh.RequestKeyframeAsync();
                if (_resumeAudioAfterTray)
                {
                    _resumeAudioAfterTray = false;
                    StartAudioForwarding(_app.Preferences.Current);
                }
                _app.Log("[Session] Window restored from tray: resumed mirror.");
                RaiseStateChanged();
                await fresh.RequestKeyframeAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _app.Log($"[Session] Resume mirror from tray failed: {ex.Message}");
                // Tunnel/session died while in the tray: tear the dead session down cleanly so the
                // status returns to Idle (Reconnect) instead of sticking on "Unlocking iPhone...".
                _resumeAudioAfterTray = false;
                try
                {
                    await TeardownLocked(allowAutoLock: false).ConfigureAwait(false);
                }
                catch (Exception tearEx)
                {
                    _app.Log($"[Session] Tray teardown after failed resume failed: {tearEx.Message}");
                }
                SetStatus(ConnectionPhase.Idle, string.Empty, 0);
                return;
            }
        }
        finally
        {
            _transitionLock.Release();
        }
    }
}
