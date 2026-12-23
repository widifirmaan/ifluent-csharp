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
    // Proses ini memutus sesi dan membersihkan semua sumber daya hardware: stream, audio, clipboard,
    // HID (opsional auto-lock / undim), orientation, lalu tunnel.
    private async Task TeardownLocked(bool allowAutoLock, bool fastShutdown = false)
    {
        _hasFirstVideoFrame = false;
        _lockState.Reset();
        _resumeAudioAfterTray = false;
        Volatile.Write(ref _latestFaultedDisplay, null);
        // Stop a still-running post-connect mute/dim hold so it cannot keep pressing keys after teardown.
        var postConnect = Interlocked.Exchange(ref _postConnectCts, null);
        if (postConnect is not null)
        {
            try { postConnect.Cancel(); } catch (ObjectDisposedException) { }
            postConnect.Dispose();
        }

        var displaySession = Interlocked.Exchange(ref _displaySession, null);
        var orientation = Interlocked.Exchange(ref _orientation, null);
        var hid = Interlocked.Exchange(ref _hid, null);
        var session = Interlocked.Exchange(ref _session, null);
        var clipboard = Interlocked.Exchange(ref _clipboard, null);

        if (displaySession is null && hid is null && orientation is null && session is null && clipboard is null && !_isAudioForwardedToPc)
        {
            return;
        }

        // Blur immediately so no sharp freeze frame lingers behind the disconnected overlay.
        _presenter.SetPrivacyBlur(true);
        UnforwardAudio();

        if (displaySession is not null)
        {
            displaySession.AccessUnitReceived -= OnVideoAccessUnitReceived;
            displaySession.AudioAccessUnitReceived -= OnAudioAccessUnitReceived;
            try { await displaySession.DisposeAsync().ConfigureAwait(false); } catch { }
        }

        if (hid is not null)
        {
            // Undim and unmute hold their keys for 5s each, so the budget must cover both.
            using var restoreCts = new CancellationTokenSource(TimeSpan.FromMilliseconds(12000));
            await RestoreIphoneForStopAsync(hid, restoreCts.Token).ConfigureAwait(false);
            bool shouldAutoLock = allowAutoLock && _app.Preferences.Current.AutoLockScreenOnStop;
            if (shouldAutoLock)
            {
                try
                {
                    bool needsLockTap = !hid.IsLockedByController || hid.IsScreenDimmed;
                    bool locked = false;
                    if (needsLockTap)
                    {
                        locked = await hid.LockScreenAsync(
                            respectDebounce: false,
                            force: true,
                            postLockSettleMs: 140,
                            ct: restoreCts.Token).ConfigureAwait(false);
                    }
                    else
                    {
                        _app.Log("[HID] iPhone already locked by controller; skipping duplicate PowerLock toggle.");
                    }

                    if (locked)
                    {
                        _app.Log("[HID] Locked iPhone screen on stop mirror.");
                    }
                }
                catch (Exception ex)
                {
                    _app.Log($"[HID] Could not lock iPhone screen: {ex.Message}");
                }
            }
        }

        if (clipboard is not null)
        {
            try { await clipboard.DisposeAsync().ConfigureAwait(false); } catch { }
        }

        if (orientation is not null)
        {
            try { await orientation.DisposeAsync().ConfigureAwait(false); } catch { }
        }
        if (hid is not null)
        {
            try { await hid.DisposeAsync().ConfigureAwait(false); } catch { }
        }
        if (session is not null)
        {
            try { await session.DisposeAsync().ConfigureAwait(false); } catch { }
        }

        _currentRotationDegrees = 0;
        _presenter.ResetStream(preservePrivacyBlur: true);
        _app.Log("[Session] Clean disconnect complete.");
        RaiseStateChanged();
    }
}
