using IphoneFluent.AppleProtocol.RemoteXpc;
using IphoneFluent.AppleProtocol.Tunnel;

namespace IphoneFluent.AppleProtocol;

// Live tunnel + RSD session to an iPhone over either USB CoreDeviceProxy or Wi-Fi RemotePairing TLS-PSK.
public sealed partial class IphoneSession
{
    public async Task RefreshRsdAsync(CancellationToken ct = default)
    {
        if (Tunnel.Info.ServerRsdPort == 0)
        {
            return;
        }

        await _rsdRefreshLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            long now = Environment.TickCount64;
            if (_lastRsdRefreshTickMs > 0 && now - _lastRsdRefreshTickMs < 800)
            {
                return;
            }

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(5));
            await using var rsdStream = await Tunnel.OpenTcpStreamAsync(Tunnel.Info.ServerRsdPort, timeoutCts.Token)
                .ConfigureAwait(false);
            Rsd = await RsdHandshake.PerformAsync(rsdStream, timeoutCts.Token).ConfigureAwait(false);
            _lastRsdRefreshTickMs = Environment.TickCount64;
        }
        finally
        {
            try { _rsdRefreshLock.Release(); } catch (ObjectDisposedException) { }
        }
    }
}
