using IphoneFluent.AppleProtocol.Ddi;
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
    private async Task<(UserspaceIpv6TunnelStack Stack, RsdHandshake Rsd)> OpenUsbTunnelAsync(UsbDevice device, CancellationToken ct)
    {
        // Proses ini memasang Personalized DDI (jika versi iOS memerlukannya), lalu membuka CoreDeviceProxy
        // lewat USB, melakukan handshake CDTunnel, dan memverifikasi RSD.
        // Jika salah satu tahap gagal, stack tunnel dibersihkan dan user diminta memeriksa internet / unlock iPhone.
        var ddiKind = DdiManager.SelectKindForIosVersion(device.Info.ProductVersion);
        UserspaceIpv6TunnelStack? stack = null;
        try
        {
            if (ddiKind == DdiKind.Personalized)
            {
                await MountPersonalizedDdiAsync(device, ct).ConfigureAwait(false);
            }

            Report(PairingStep.UsbTunnel, 82, "Opening CoreDevice USB tunnel...");
            var cdpEp = await device.Lockdown
                .StartServiceAsync(CoreDeviceProxyServiceName, device.Record.EscrowBag, ct).ConfigureAwait(false);
            Stream cdpStream = await OpenLockdownServiceStreamAsync(device.UsbDeviceId, cdpEp, device.Record, ct).ConfigureAwait(false);

            CdTunnel cdTunnel;
            try
            {
                cdTunnel = await CdTunnel.HandshakeAsync(cdpStream, ct).ConfigureAwait(false);
            }
            catch
            {
                await cdpStream.DisposeAsync().ConfigureAwait(false);
                throw;
            }

            stack = new UserspaceIpv6TunnelStack(cdTunnel);

            Report(PairingStep.UsbTunnel, 88, "Performing RemoteXPC RSD handshake...");
            await using var rsdStream = await stack.OpenTcpStreamAsync(cdTunnel.Info.ServerRsdPort, ct).ConfigureAwait(false);
            var rsd = await RsdHandshake.PerformAsync(rsdStream, ct).ConfigureAwait(false);

            if (ddiKind == DdiKind.Cryptex)
            {
                await EnsureCryptexDdiInstalledAsync(stack, rsd, ct).ConfigureAwait(false);
            }

            return (stack, rsd);
        }
        catch (Exception ex)
        {
            if (stack is not null)
            {
                await stack.DisposeAsync().ConfigureAwait(false);
            }
            if (ex is OperationCanceledException or ActionRequiredException)
            {
                throw;
            }
            throw new ActionRequiredException(
                "Developer Image / CoreDevice Setup Failed",
                $"Failed to mount Developer Disk Image or open CoreDevice tunnel for \"{device.Info.Name}\". Unlock your iPhone, verify Windows has internet access for DDI download, and click Retry.",
                ex);
        }
    }
}
