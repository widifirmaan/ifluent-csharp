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
    // Opens an authenticated Lockdown session. A rejected cached record is deleted and paired once more.
    private async Task<(Stream Stream, LockdownClient Lockdown, PairingRecord Record)> OpenAuthenticatedLockdownAsync(
        uint usbDeviceId, string udid, string buid, PairingRecord record, bool fromCache, CancellationToken ct)
    {
        Report(PairingStep.LockdownSession, 15, "Verifying USB Trust & Lockdown session...");
        Stream? stream = null;
        LockdownClient? lockdown = null;
        try
        {
            stream = await OpenUsbPortAsync(usbDeviceId, LockdownClient.LockdownPort, ct).ConfigureAwait(false);
            lockdown = new LockdownClient(stream);
            await lockdown.StartSessionAsync(record, ct).ConfigureAwait(false);
            _log("[Pairing] Sesi Lockdown terautentikasi terbuka.");
            return (stream, lockdown, record);
        }
        catch (Exception ex) when (fromCache && IsStalePairingError(ex))
        {
            _log($"[Pairing] Record cache ditolak iPhone ({ex.Message}); record dihapus lalu Pair ulang.");
            await DisposeQuietlyAsync(lockdown, stream).ConfigureAwait(false);
            return await RepairPairingAsync(usbDeviceId, udid, buid, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not ActionRequiredException)
        {
            _log($"[Pairing] Sesi Lockdown gagal dibuka: {ex.Message}");
            await DisposeQuietlyAsync(lockdown, stream).ConfigureAwait(false);
            throw new ActionRequiredException(
                "Authorize PC on iPhone",
                "Could not open Lockdown session over USB. Keep the USB cable connected, tap Pair on your iPhone if a pairing code is shown, then click Retry.",
                ex);
        }

        static bool IsStalePairingError(Exception ex) =>
            ex is LockdownException lx &&
            !lx.IsPairingDialogPending &&
            lx.ErrorKey is not null &&
            (lx.ErrorKey.Contains("Pair", StringComparison.OrdinalIgnoreCase) ||
             lx.ErrorKey.Contains("HostID", StringComparison.OrdinalIgnoreCase));
    }

    // Deletes the old record, runs Pair again and opens a fresh Lockdown session.
    private async Task<(Stream Stream, LockdownClient Lockdown, PairingRecord Record)> RepairPairingAsync(
        uint usbDeviceId, string udid, string buid, CancellationToken ct)
    {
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
                _log("[Pairing] Repair selesai; sesi Lockdown terbuka dengan record baru.");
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
            _log($"[Pairing] Repair pairing gagal: {ex.Message}");
            throw new ActionRequiredException(
                "Authorize PC on iPhone",
                "Pairing with your iPhone failed or expired. Keep the USB cable connected, tap Pair on your iPhone if a pairing code is shown, then click Retry.",
                ex);
        }
    }

    private static async Task DisposeQuietlyAsync(IDisposable? disposable, Stream? stream)
    {
        try { disposable?.Dispose(); } catch { }
        if (stream is not null)
        {
            try { await stream.DisposeAsync().ConfigureAwait(false); } catch { }
        }
    }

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

    // Opens a Lockdown service and upgrades it to TLS when the device requests it.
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
