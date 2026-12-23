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
    private async Task<bool> TryReconnectDisplayStreamAsync(DisplayMediaStreamSession? faulted = null)
    {
        if (_app.IsShuttingDown)
        {
            return false;
        }
        var session = _session;
        if (session is null || !session.IsAlive)
        {
            _app.Log($"[Display] Reconnect stream dilewati: session={(session is null ? "null" : "ada")}, tunnelAlive={session?.IsAlive.ToString() ?? "false"}.");
            return false;
        }
        if (!await _transitionLock.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false))
        {
            _app.Log("[Display] Reconnect stream dilewati: _transitionLock masih dipegang operasi lain (timeout 2s).");
            return false;
        }

        try
        {
            if (_app.IsShuttingDown || !ReferenceEquals(_session, session))
            {
                _app.Log("[Display] Reconnect stream dibatalkan: aplikasi shutdown atau sesi sudah diganti.");
                return false;
            }

            if (faulted is not null)
            {
                var current = Volatile.Read(ref _displaySession);
                if (current is not null && !ReferenceEquals(current, faulted))
                {
                    _app.Log("[Display] Reconnect stream dibatalkan: sudah ada stream baru yang aktif.");
                    return false;
                }
            }
            var expected = Interlocked.Exchange(ref _displaySession, null);
            if (expected is not null)
            {
                expected.AccessUnitReceived -= OnVideoAccessUnitReceived;
                expected.AudioAccessUnitReceived -= OnAudioAccessUnitReceived;
                try { await expected.DisposeAsync().ConfigureAwait(false); } catch { }
            }

            _hasFirstVideoFrame = false;
            _presenter.ResetStream(preservePrivacyBlur: true);
            RaiseStateChanged();

            using var restartCts = CancellationTokenSource.CreateLinkedTokenSource(_lifetimeCts.Token);
            restartCts.CancelAfter(TimeSpan.FromSeconds(6));
            _app.Log("[Display] Memulai ulang stream layar+suara pada tunnel yang masih hidup (timeout 6s).");
            var fresh = await DisplayMediaStreamSession.StartAsync(session, enableAudio: true, restartCts.Token).ConfigureAwait(false);
            if (_app.IsShuttingDown || !ReferenceEquals(_session, session))
            {
                _app.Log("[Display] Stream baru dibuang: sesi berubah selama restart.");
                try { await fresh.DisposeAsync().ConfigureAwait(false); } catch { }
                return false;
            }

            Volatile.Write(ref _displaySession, fresh);
            if (ReferenceEquals(Volatile.Read(ref _latestFaultedDisplay), faulted))
            {
                Volatile.Write(ref _latestFaultedDisplay, null);
            }
            _audioPresenter.ResetStreamBuffer();
            AttachDisplaySessionEvents(fresh);
            if (fresh.AudioStartupError is { } audioErr)
            {
                _app.Log($"[Audio] Stream audio CoreDevice tidak tersedia: {audioErr}");
            }
            _ = Task.Run(() => RunDisplayLockMonitorLoopAsync(fresh, _lifetimeCts.Token));
            RaiseStateChanged();
            await fresh.RequestKeyframeAsync().ConfigureAwait(false);
            _app.Log("[Display] Stream layar berhasil dimulai ulang; keyframe diminta.");
            return true;
        }
        catch (Exception ex)
        {
            _app.Log($"[Display] Restart stream gagal: {ex.Message}");
            return false;
        }
        finally
        {
            _transitionLock.Release();
        }
    }
}
