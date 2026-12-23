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
    // Proses ini mencoba membangun ulang stream video setelah fault (single-flight, retry 5x dengan jeda 5 detik).
    // Jika berhasil, stream baru dipasang dan keyframe diminta; jika tidak, sesi dianggap hilang.
    private async Task HandleDisplayStreamLostAsync(DisplayMediaStreamSession faultedSession, string reason)
    {
        Volatile.Write(ref _latestFaultedDisplay, faultedSession);
        if (Interlocked.CompareExchange(ref _displayLossRetryInFlight, 1, 0) != 0)
        {
            return;
        }
        try
        {
            while (!_app.IsShuttingDown)
            {
                bool retryNewerFault = false;
                for (int attempt = 1; attempt <= MaxDisplayRetries && !_app.IsShuttingDown; attempt++)
                {
                    // Retrying the display stream only makes sense while the tunnel is alive. When
                    // the CDTunnel pump has died every service stream fails, so the whole session
                    // must reconnect instead of looping on a dead tunnel.
                    if (_session is not { IsAlive: true })
                    {
                        _app.Log("[Display] Tunnel is dead; skipping stream retry and reconnecting session.");
                        break;
                    }
                    _app.Log($"[Display] Connection lost ({reason}); retrying mirror {attempt}/{MaxDisplayRetries}...");
                    SetStatus(ConnectionPhase.SearchingWifi, $"Retrying mirror {attempt}/{MaxDisplayRetries}...", 0);
                    try
                    {
                        await Task.Delay(TimeSpan.FromSeconds(5), _lifetimeCts.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        return;
                    }

                    var target = Volatile.Read(ref _latestFaultedDisplay) ?? faultedSession;

                    if (Volatile.Read(ref _displaySession) is { } current && !ReferenceEquals(current, target))
                    {
                        _app.Log("[Display] Mirror already recovered by another retry.");
                        return;
                    }

                    if (await TryReconnectDisplayStreamAsync(target).ConfigureAwait(false))
                    {
                        if (!ReferenceEquals(Volatile.Read(ref _latestFaultedDisplay), target) &&
                            Volatile.Read(ref _latestFaultedDisplay) is { } newer)
                        {
                            faultedSession = newer;
                            retryNewerFault = true;
                            break;
                        }
                        _app.Log("[Display] Mirror reconnected after retry.");
                        return;
                    }
                }

                if (retryNewerFault)
                {
                    continue;
                }

                if (ReferenceEquals(Volatile.Read(ref _latestFaultedDisplay), faultedSession))
                {
                    await HandleConnectionLostAsync(
                        reason,
                        "Connection to iPhone lost. Check Wi-Fi and reconnect.",
                        Volatile.Read(ref _latestFaultedDisplay) ?? faultedSession).ConfigureAwait(false);
                    if (!_app.IsShuttingDown)
                    {
                        var saved = _vault.ListDevices().FirstOrDefault(d => d.RemotePairingIdentity is not null);
                        if (saved is not null)
                        {
                            // Release the single-flight guard before reconnecting: the new session
                            // attaches a fresh display stream, and a fault there must be retried.
                            Volatile.Write(ref _displayLossRetryInFlight, 0);
                            _app.Log("[Display] Reconnecting the whole session after mirror retries failed.");
                            await ConnectWifiRecordAsync(saved, maxAttempts: 2).ConfigureAwait(false);
                        }
                    }
                    return;
                }
            }
        }
        finally
        {
            Volatile.Write(ref _displayLossRetryInFlight, 0);
        }
    }
}
