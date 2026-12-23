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
    private async Task<(Stream Stream, LockdownClient Lockdown, PairingRecord Record)> RepairPairingAsync(
        uint usbDeviceId, string udid, string buid, CancellationToken ct)
    {
        // Proses ini menghapus pairing record lama dari usbmuxd, menjalankan Pair ulang (dialog Trust),
        // menyimpan record baru, lalu membuka sesi Lockdown dengan record baru tersebut.
        // Jika repair pun gagal, user diminta unlock iPhone, tap Trust, dan klik Retry.
        try
        {
            await using var mux = await UsbmuxClient.ConnectAsync(ct: ct).ConfigureAwait(false);
            try { await mux.DeletePairRecordAsync(udid, ct).ConfigureAwait(false); } catch { }

            PairingRecord fresh = await PairViaUsbLockdownAsync(usbDeviceId, udid, buid, ct).ConfigureAwait(false);
            await mux.SavePairRecordAsync(udid, usbDeviceId, fresh.ToXmlBytes(), ct).ConfigureAwait(false);

            Stream stream = await OpenUsbPortAsync(usbDeviceId, LockdownClient.LockdownPort, ct).ConfigureAwait(false);
            var lockdown = new LockdownClient(stream);
            try
            {
                await lockdown.StartSessionAsync(fresh, ct).ConfigureAwait(false);
                return (stream, lockdown, fresh);
            }
            catch
            {
                await DisposeQuietlyAsync(lockdown, stream).ConfigureAwait(false);
                throw;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not ActionRequiredException)
        {
            throw new ActionRequiredException(
                "Authorize PC on iPhone",
                "Pairing with your iPhone failed or expired. Keep the USB cable connected, tap Pair on your iPhone if a pairing code is shown, then click Retry.",
                ex);
        }
    }
}
