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
    // Proses ini dipanggil saat stream video melaporkan koneksi putus (HTTP/2 liveness gagal).
    // Jika faultedSession adalah stream aktif, sesi dianggap hilang dan di-teardown.
    public async Task HandleConnectionLostAsync(string reason, string userMessage, DisplayMediaStreamSession? faultedSession = null)
    {
        if (!await _transitionLock.WaitAsync(TimeSpan.FromMilliseconds(2000)).ConfigureAwait(false))
        {
            return;
        }
        try
        {
            if (_app.IsShuttingDown)
            {
                return;
            }
            if (faultedSession is not null && _displaySession is not null && !ReferenceEquals(_displaySession, faultedSession))
            {
                return;
            }
            var session = _session;
            if (session is null)
            {
                return;
            }

            _hasFirstVideoFrame = false;
            _presenter.SetPrivacyBlur(true);
            SetStatus(ConnectionPhase.Error, userMessage, 0);
            _app.Log($"[Session] Lost connection to iPhone: {reason}");

            await TeardownLocked(allowAutoLock: false, fastShutdown: true).ConfigureAwait(false);
            _app.RefreshSavedDevices();
            RaiseStateChanged();
        }
        finally
        {
            _transitionLock.Release();
        }
    }
}
