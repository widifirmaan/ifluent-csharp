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
    // <summary>Runs every USB provisioning step in order and returns the verified device facts.</summary>
    public async Task<PairedUsbDevice> RunUsbPairingAsync(
        uint usbDeviceId,
        string udid,
        CancellationToken ct = default)
    {
        Trace.Step("src/RunUsbPairingAsync.cs:20", "enter method");

        // 1. Pairing record
        // Proses ini mencari identitas pairing (sertifikat + host key) antara PC dan iPhone.
        // Jika record sudah ada di usbmuxd / folder Lockdown Windows, dipakai langsung (fromCache = true).
        // Jika belum ada, iPhone diminta memunculkan dialog "Trust" dan record baru disimpan.
        var (buid, record, fromCache) = await AcquirePairingRecordAsync(usbDeviceId, udid, ct).ConfigureAwait(false);

        // 2. Lockdown session
        // Proses ini membuka sesi terautentikasi ke lockdownd (port 62078) memakai pairing record.
        // Jika record dari cache ditolak iPhone (misal iPhone sudah di-reset / "Forget This Device"),
        // maka record lama dihapus dan pairing ulang lewat dialog Trust dijalankan otomatis.
        var (lockStream, lockdown, effectiveRecord) = await OpenAuthenticatedLockdownAsync(
            usbDeviceId, udid, buid, record, fromCache, ct).ConfigureAwait(false);
        record = effectiveRecord;

        await using (lockStream)
        using (lockdown)
        {
            Trace.Step("src/RunUsbPairingAsync.cs:39", "enter using");
            // 3. Device info
            // Proses ini membaca data dasar iPhone (nama, model, versi iOS, ECID).
            // Jika ada field yang tidak tersedia, dipakai nilai default agar langkah berikutnya tetap jalan.
            var info = await ReadDeviceInfoAsync(lockdown, ct).ConfigureAwait(false);
            var device = new UsbDevice(usbDeviceId, udid, info, lockdown, record);

            // 4. Wi-Fi sync
            // Proses ini menyalakan "Sync with this iPhone over Wi-Fi" di iPhone.
            // Jika gagal, setup dihentikan karena iPhone tidak akan bisa dihubungi setelah kabel dicabut.
            await EnableWifiSyncAsync(device, ct).ConfigureAwait(false);

            // 5. Developer Mode
            // Proses ini memastikan Developer Mode iPhone aktif; jika belum, dicoba diaktifkan lewat AMFI.
            // Jika iPhone tetap menolak / perlu restart manual, user diminta menyalakannya sendiri lalu Retry.
            await EnsureDeveloperModeAsync(device, ct).ConfigureAwait(false);

            // 6. RemotePairing keys
            // Proses ini menukar kunci RemotePairing (identitas Ed25519 + AltIrk) untuk koneksi Wi-Fi nanti.
            await ProvisionRemotePairingAsync(device, ct).ConfigureAwait(false);

            // 7-8. DDI + USB tunnel
            // Proses ini memasang Developer Disk Image bila perlu, lalu membuka tunnel CoreDevice lewat USB
            // dan memverifikasi RSD (Remote Service Discovery).
            // Jika tunnel gagal dibuka, stack dibersihkan dan user diminta memeriksa koneksi internet untuk DDI.
            var (stack, rsd) = await OpenUsbTunnelAsync(device, ct).ConfigureAwait(false);
            try
            {
                Trace.Step("src/RunUsbPairingAsync.cs:67", "enter try");
                Report(PairingStep.UsbTunnel, 100, "USB pairing complete. Unplug the cable to go wireless.");
                return new PairedUsbDevice(
                    udid, info.Name, info.ProductType, info.ProductVersion, info.Ecid,
                    stack, rsd);
            }
            catch
            {
                Trace.Step("src/RunUsbPairingAsync.cs:96", "enter catch");
                Trace.Step("src/RunUsbPairingAsync.cs:97", "before await");
                await stack.DisposeAsync().ConfigureAwait(false);
                throw;
            }
        }
    }
}
