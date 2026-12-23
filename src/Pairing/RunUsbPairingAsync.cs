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
    // Runs every USB provisioning step in order and returns the verified device facts.
    public async Task<PairedUsbDevice> RunUsbPairingAsync(uint usbDeviceId, string udid, CancellationToken ct = default)
    {
        _log($"[Pairing] Mulai provisioning USB untuk {Short(udid)} (DeviceID={usbDeviceId}).");

        var (buid, record, fromCache) = await AcquirePairingRecordAsync(usbDeviceId, udid, ct).ConfigureAwait(false);
        _log($"[Pairing] Pairing record siap (dariCache={fromCache}, BUID={buid}).");

        var (lockStream, lockdown, effectiveRecord) = await OpenAuthenticatedLockdownAsync(usbDeviceId, udid, buid, record, fromCache, ct).ConfigureAwait(false);
        record = effectiveRecord;

        await using (lockStream)
        using (lockdown)
        {
            var info = await ReadDeviceInfoAsync(lockdown, ct).ConfigureAwait(false);
            _log($"[Pairing] Info iPhone: nama={info.Name}, model={info.ProductType}, iOS={info.ProductVersion}, ECID={info.Ecid}.");
            var device = new UsbDevice(usbDeviceId, udid, info, lockdown, record);

            await EnableWifiSyncAsync(device, ct).ConfigureAwait(false);
            await EnsureDeveloperModeAsync(device, ct).ConfigureAwait(false);
            await ProvisionRemotePairingAsync(device, ct).ConfigureAwait(false);
            var (stack, rsd) = await OpenUsbTunnelAsync(device, ct).ConfigureAwait(false);

            _log($"[Pairing] Provisioning USB selesai; tunnel CoreDevice + RSD siap (layanan RSD={rsd.Services.Count}).");
            Report(PairingStep.UsbTunnel, 100, "USB pairing complete. Unplug the cable to go wireless.");
            return new PairedUsbDevice(udid, info.Name, info.ProductType, info.ProductVersion, info.Ecid, stack, rsd);
        }
    }

    private static string Short(string udid) =>
        udid.Length <= 8 ? udid : udid[..4] + "..." + udid[^4..];
}
