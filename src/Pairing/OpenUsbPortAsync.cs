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
    private static async Task<Stream> OpenUsbPortAsync(uint deviceId, ushort port, CancellationToken ct)
    {
        var mux = await UsbmuxClient.ConnectAsync(ct: ct).ConfigureAwait(false);
        try
        {
            return await mux.ConnectToPortAsync(deviceId, port, ct).ConfigureAwait(false);
        }
        catch
        {
            mux.Dispose();
            throw;
        }
    }
}
