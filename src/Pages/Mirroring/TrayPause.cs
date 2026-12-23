using iFluent.Services;
using IphoneFluent.AppleProtocol;
using IphoneFluent.AppleProtocol.Services;
using IphoneFluent.AppleProtocol.Services.DisplayStream;

namespace iFluent.Pages.Mirroring;

// Window <-> tray lifecycle.
//
// Rules:
// - Closing the window (X) hides it to the tray. Mirroring stops (stream + PC audio), the iPhone is
//   restored (undim + unmute), but the session, HID, and clipboard stay alive so clipboard keeps working.
// - Showing the window again restarts only the display stream (and PC audio if it was on).
// - If the tunnel died while hidden, the session is torn down and the status returns to Idle so the
//   user can reconnect.
public sealed partial class MirroringController
{
    public async Task MinimizeToTrayAsync()
    {
        if (_app.IsShuttingDown)
        {
            _app.Log("[Tray] Sembunyikan ke tray dilewati: aplikasi sedang shutdown.");
            return;
        }
        if (!await _transitionLock.WaitAsync(TimeSpan.FromMilliseconds(2500)).ConfigureAwait(false))
        {
            _app.Log("[Tray] Sembunyikan ke tray dilewati: transisi lain masih berjalan (timeout 2,5 detik).");
            return;
        }
        try
        {
            _app.Log("[Tray] Sembunyikan ke tray: menghentikan stream layar+suara, mengembalikan kecerahan dan volume iPhone; sesi dan clipboard tetap hidup.");
            _hasFirstVideoFrame = false;
            CancelPostConnectTask();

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
                using var restoreCts = new CancellationTokenSource(TimeSpan.FromMilliseconds(12000));
                await RestoreIphoneForStopAsync(hid, restoreCts.Token).ConfigureAwait(false);
            }

            _presenter.ResetStream(preservePrivacyBlur: true);
            _app.Log("[Tray] Mirror dijeda; status Idle tidak diubah karena sesi masih tersambung.");
            RaiseStateChanged();
        }
        finally
        {
            try { _transitionLock.Release(); } catch { }
        }
    }

    public async Task ResumeMirrorFromTrayAsync()
    {
        if (_app.IsShuttingDown)
        {
            _app.Log("[Tray] Tampilkan dari tray dilewati: aplikasi sedang shutdown.");
            return;
        }
        if (!await _transitionLock.WaitAsync(TimeSpan.FromMilliseconds(1500)).ConfigureAwait(false))
        {
            _app.Log("[Tray] Tampilkan dari tray dilewati: transisi lain masih berjalan (timeout 1,5 detik).");
            return;
        }
        try
        {
            var session = _session;
            if (session is null)
            {
                _resumeAudioAfterTray = false;
                _app.Log("[Tray] Tampilkan dari tray: tidak ada sesi aktif; ResumeMirrorAsync akan mencoba reconnect.");
                return;
            }
            if (_displaySession is not null)
            {
                _app.Log("[Tray] Tampilkan dari tray: stream sudah aktif; tidak perlu restart.");
                return;
            }

            try
            {
                _app.Log("[Tray] Tampilkan dari tray: memulai ulang stream layar+suara (timeout 6 detik).");
                using var restartCts = CancellationTokenSource.CreateLinkedTokenSource(_lifetimeCts.Token);
                restartCts.CancelAfter(TimeSpan.FromSeconds(6));
                var fresh = await DisplayMediaStreamSession.StartAsync(session, enableAudio: true, restartCts.Token).ConfigureAwait(false);
                if (_app.IsShuttingDown || !ReferenceEquals(_session, session))
                {
                    _app.Log("[Tray] Stream baru dibuang: sesi berubah atau aplikasi shutdown.");
                    try { await fresh.DisposeAsync().ConfigureAwait(false); } catch { }
                    return;
                }

                Volatile.Write(ref _displaySession, fresh);
                _presenter.SuppressExternalLockTransitions(suppressDetectMs: 1200);
                _audioPresenter.ResetStreamBuffer();
                AttachDisplaySessionEvents(fresh);
                if (fresh.AudioStartupError is { } audioErr)
                {
                    _app.Log($"[Audio] Stream audio CoreDevice tidak tersedia: {audioErr}");
                }
                _ = Task.Run(() => RunDisplayLockMonitorLoopAsync(fresh, _lifetimeCts.Token));
                _ = fresh.RequestKeyframeAsync();
                if (_resumeAudioAfterTray)
                {
                    _resumeAudioAfterTray = false;
                    StartAudioForwarding(_app.Preferences.Current);
                }
                SchedulePostConnectMuteAndDim();
                _app.Log("[Tray] Mirror dilanjutkan; keyframe diminta dan mute/dim dijadwalkan ulang.");
                RaiseStateChanged();
            }
            catch (Exception ex)
            {
                _app.Log($"[Tray] Gagal melanjutkan mirror: {ex.Message}; sesi di-teardown dan status kembali Idle.");
                _resumeAudioAfterTray = false;
                try
                {
                    await TeardownLocked(allowAutoLock: false).ConfigureAwait(false);
                }
                catch (Exception tearEx)
                {
                    _app.Log($"[Tray] Teardown setelah resume gagal juga gagal: {tearEx.Message}");
                }
                SetStatus(ConnectionPhase.Idle, string.Empty, 0);
            }
        }
        finally
        {
            _transitionLock.Release();
        }
    }
}
