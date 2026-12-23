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
    // Returns the USB trust record: usbmuxd cache first, then the Windows Lockdown folder, otherwise
    // it triggers the on-device Trust prompt via Pair and saves the new record into usbmuxd.
    private async Task<(string Buid, PairingRecord Record, bool FromCache)> AcquirePairingRecordAsync(
        uint usbDeviceId, string udid, CancellationToken ct)
    {
        Report(PairingStep.PairingRecord, 5, "Connecting to Apple usbmuxd...");
        try
        {
            await using var mux = await UsbmuxClient.ConnectAsync(ct: ct).ConfigureAwait(false);
            string buid = await mux.ReadBuidAsync(ct).ConfigureAwait(false);

            byte[]? cached = await mux.TryReadPairRecordAsync(udid, ct).ConfigureAwait(false);
            if (cached is not null)
            {
                _log("[Pairing] Pairing record ditemukan di cache usbmuxd; dipakai tanpa dialog Trust baru.");
                return (buid, PairingRecord.Parse(cached), true);
            }

            if (PairingRecord.TryLoadFromSystemLockdownDir(udid) is { } sysRecord)
            {
                _log("[Pairing] Pairing record ditemukan di folder Lockdown Windows; dipakai tanpa dialog Trust baru.");
                return (buid, sysRecord, true);
            }

            _log("[Pairing] Belum ada pairing record; menjalankan Pair sehingga iPhone menampilkan dialog Trust.");
            PairingRecord fresh = await PairViaUsbLockdownAsync(usbDeviceId, udid, buid, ct).ConfigureAwait(false);
            await mux.SavePairRecordAsync(udid, usbDeviceId, fresh.ToXmlBytes(), ct).ConfigureAwait(false);
            _log("[Pairing] Pairing record baru disimpan ke usbmuxd.");
            return (buid, fresh, false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not ActionRequiredException)
        {
            _log($"[Pairing] Gagal mendapatkan pairing record: {ex.Message}");
            throw new ActionRequiredException(
                "Authorize PC on iPhone",
                "Keep the USB cable connected. If your iPhone shows a pairing code, tap Pair to confirm, then click Retry.",
                ex);
        }
    }

    // Opens USB port 62078 and runs Pair repeatedly until the user taps Trust on the iPhone.
    private async Task<PairingRecord> PairViaUsbLockdownAsync(uint usbDeviceId, string udid, string systemBuid, CancellationToken ct)
    {
        Report(PairingStep.PairingRecord, 10, "Look at your iPhone: if a pairing code is shown, tap Pair to confirm.");
        await using var stream = await OpenUsbPortAsync(usbDeviceId, LockdownClient.LockdownPort, ct).ConfigureAwait(false);
        using var lockdown = new LockdownClient(stream);
        string hostId = AppleCrypto.CreateUuidV3DnsUpper(_hostName);

        while (true)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                return await lockdown.PairOnceAsync(hostId, systemBuid, udid, ct).ConfigureAwait(false);
            }
            catch (LockdownException ex) when (ex.IsPairingDialogPending || ex.IsPasswordProtected)
            {
                string text = ex.IsPasswordProtected
                    ? "Unlock your iPhone with your passcode. If a pairing code is shown, tap Pair to confirm."
                    : "If your iPhone shows a pairing code, tap Pair to confirm the pairing.";
                Report(PairingStep.PairingRecord, 12, text);
                await Task.Delay(TimeSpan.FromSeconds(1.2), ct).ConfigureAwait(false);
            }
        }
    }

    // Waits until the iPhone trusts this PC: existing record or the on-device Trust prompt.
    public async Task<bool> EnsureUsbTrustAsync(uint usbDeviceId, string udid, CancellationToken ct)
    {
        try
        {
            await AcquirePairingRecordAsync(usbDeviceId, udid, ct).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch
        {
            return false;
        }
    }
}
