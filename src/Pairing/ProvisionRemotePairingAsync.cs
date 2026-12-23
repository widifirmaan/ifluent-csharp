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
    private async Task ProvisionRemotePairingAsync(UsbDevice device, CancellationToken ct)
    {
        Trace.Step("src/ProvisionRemotePairingAsync.cs:14", "enter method");
        // Proses ini membuka service RemotePairing lewat USB, lalu menukar identitas Ed25519 + AltIrk baru.
        // Karena onboarding selalu mereset vault, Pair-Setup baru dijalankan.
        // Jika service tidak memberi port atau setup gagal, user diminta unlock iPhone lalu Retry.
        Report(PairingStep.RemotePairing, 35, "Provisioning wireless RemotePairing keys...");
        try
        {
            Trace.Step("src/ProvisionRemotePairingAsync.cs:20", "enter try");
            LockdownServiceEndpoint rpEp = await device.Lockdown
                .StartServiceAsync(RemotePairingLockdownServiceName, device.Record.EscrowBag, ct).ConfigureAwait(false);
            if (rpEp is not { Port: > 0 })
            {
                throw new ActionRequiredException(
                    "Wireless Pairing Unavailable",
                    $"RemotePairing service did not expose a port on \"{device.Info.Name}\". Unlock your iPhone on USB and click Retry.");
            }

            var stored = _vault.LoadDevice(device.Udid);
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(30));

            await using Stream setupStream = await OpenLockdownServiceStreamAsync(
                device.UsbDeviceId, rpEp, device.Record, timeoutCts.Token).ConfigureAwait(false);
            using var setupClient = new RemotePairingClient(setupStream, _hostName);
            var (identity, peer) = await setupClient.PairOrVerifyAsync(null, null, timeoutCts.Token).ConfigureAwait(false);

            var updated = (stored ?? new StoredDeviceRecord { Udid = device.Udid }) with
            {
                DeviceName = peer?.Name ?? device.Info.Name,
                DeviceModel = peer?.Model ?? device.Info.ProductType,
                RemotePairingIdentity = identity,
                LockdownPairRecordXml = device.Record.ToXmlBytes()
            };
            _vault.SaveDevice(updated);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not ActionRequiredException)
        {
            Trace.Step("src/ProvisionRemotePairingAsync.cs:74", "enter catch");
            throw new ActionRequiredException(
                "Wireless Pairing Setup Failed",
                $"Could not provision wireless pairing keys on \"{device.Info.Name}\". Keep your iPhone unlocked on USB and click Retry.",
                ex);
        }
    }
}
