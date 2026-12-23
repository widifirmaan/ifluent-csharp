using IphoneFluent.AppleProtocol.Lockdown;
using IphoneFluent.AppleProtocol.Plist;
using IphoneFluent.AppleProtocol.RemotePairing;
using IphoneFluent.AppleProtocol.RemoteXpc;
using IphoneFluent.AppleProtocol.Security;
using IphoneFluent.AppleProtocol.Tunnel;
using IphoneFluent.AppleProtocol.Usbmux;

namespace iFluent;

public sealed partial class PairingFlow
{
    // The single place that knows a Lockdown service may require TLS (EnableServiceSsl).
    private static async Task<Stream> OpenLockdownServiceStreamAsync(
        uint deviceId, LockdownServiceEndpoint ep, PairingRecord pairRecord, CancellationToken ct)
    {
        Stream stream = await OpenUsbPortAsync(deviceId, ep.Port, ct).ConfigureAwait(false);
        if (!ep.EnableServiceSsl)
        {
            return stream;
        }

        try
        {
            return await LockdownClient.UpgradeToTlsAsync(stream, pairRecord, ct).ConfigureAwait(false);
        }
        catch
        {
            await stream.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }
}
