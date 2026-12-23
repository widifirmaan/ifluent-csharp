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
    private async Task<bool> TryEnableDeveloperModeAsync(UsbDevice device, CancellationToken ct)
    {
        // Proses ini membaca status Developer Mode dari Lockdown; jika sudah ON langsung selesai.
        // Jika OFF, service AMFI dibuka untuk Reveal -> Enable -> Accept, lalu status dicek ulang.
        // Jika semua upaya gagal, hasilnya false dan pemanggil meminta user menyalakan manual.
        var lockdown = device.Lockdown;
        if (await lockdown.GetDeveloperModeStatusViaLockdownAsync(ct).ConfigureAwait(false))
        {
            return true;
        }

        try
        {
            var ep = await lockdown.StartServiceAsync(AmfiClient.LockdownServiceName, device.Record.EscrowBag, ct).ConfigureAwait(false);
            Stream amfiStream = await OpenLockdownServiceStreamAsync(device.UsbDeviceId, ep, device.Record, ct).ConfigureAwait(false);
            await using (amfiStream)
            using (var amfi = new AmfiClient(amfiStream))
            {
                if (await amfi.GetDeveloperModeStatusAsync(ct).ConfigureAwait(false))
                {
                    return true;
                }

                Report(PairingStep.DeveloperMode, 32, "Enabling Developer Mode on iPhone...");
                try { await amfi.RevealDeveloperModeOptionAsync(ct).ConfigureAwait(false); } catch { }
                try { await amfi.EnableDeveloperModeAsync(ct).ConfigureAwait(false); } catch { }
                await Task.Delay(250, ct).ConfigureAwait(false);
                try { await amfi.AcceptDeveloperModeAsync(ct).ConfigureAwait(false); } catch { }

                if (await amfi.GetDeveloperModeStatusAsync(ct).ConfigureAwait(false))
                {
                    return true;
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // Best effort; re-check via Lockdown below.
        }

        return await lockdown.GetDeveloperModeStatusViaLockdownAsync(ct).ConfigureAwait(false);
    }
}
