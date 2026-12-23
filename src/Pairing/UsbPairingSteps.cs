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
    // Reads DeviceName, ProductType, ProductVersion and ECID. Missing keys fall back to defaults so
    // the next steps still run.
    private async Task<UsbDeviceInfo> ReadDeviceInfoAsync(LockdownClient lockdown, CancellationToken ct)
    {
        Report(PairingStep.DeviceInfo, 20, "Reading iPhone details...");
        async Task<string?> GetAsync(string key) =>
            (await lockdown.TryGetValueAsync(key, null, ct).ConfigureAwait(false))?.AsString();

        return new UsbDeviceInfo(
            Name: await GetAsync("DeviceName").ConfigureAwait(false) ?? "iPhone",
            ProductType: await GetAsync("ProductType").ConfigureAwait(false) ?? "iPhone",
            ProductVersion: await GetAsync("ProductVersion").ConfigureAwait(false) ?? "18.0",
            Ecid: (await lockdown.TryGetValueAsync("UniqueChipID", null, ct).ConfigureAwait(false))?.AsUInt64() ?? 0);
    }

    // Enables "Sync with this iPhone over Wi-Fi" so the device stays reachable after unplug.
    private async Task EnableWifiSyncAsync(UsbDevice device, CancellationToken ct)
    {
        Report(PairingStep.WifiSync, 25, $"Enabling Wi-Fi sync on {device.Info.Name}...");
        try
        {
            await device.Lockdown.EnableWifiConnectionsAsync(true, ct).ConfigureAwait(false);
            _log("[Pairing] Wi-Fi sync diaktifkan di iPhone.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log($"[Pairing] Gagal mengaktifkan Wi-Fi sync: {ex.Message}");
            throw new ActionRequiredException(
                "Enable Wi-Fi Sync Failed",
                $"Could not enable Wi-Fi sync on \"{device.Info.Name}\". Unlock your iPhone on USB and click Retry.",
                ex);
        }
    }

    // Ensures Developer Mode is ON. Tries Lockdown first, then AMFI (Reveal/Enable/Accept).
    private async Task EnsureDeveloperModeAsync(UsbDevice device, CancellationToken ct)
    {
        Report(PairingStep.DeveloperMode, 30, $"Checking Developer Mode on {device.Info.Name}...");
        if (await TryEnableDeveloperModeAsync(device, ct).ConfigureAwait(false))
        {
            _log("[Pairing] Developer Mode sudah aktif.");
            return;
        }

        _log("[Pairing] Developer Mode OFF dan tidak bisa diaktifkan otomatis; user harus menyalakan manual.");
        throw new ActionRequiredException(
            "Enable Developer Mode on iPhone",
            $"Developer Mode is OFF on \"{device.Info.Name}\". Open Settings -> Privacy & Security -> Developer Mode on your iPhone, turn it ON, restart & unlock your iPhone while connected via USB, then click Retry.");
    }

    private async Task<bool> TryEnableDeveloperModeAsync(UsbDevice device, CancellationToken ct)
    {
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
        catch (Exception ex)
        {
            _log($"[Pairing] Aktivasi Developer Mode lewat AMFI gagal ({ex.Message}); mengecek ulang lewat Lockdown.");
        }

        return await lockdown.GetDeveloperModeStatusViaLockdownAsync(ct).ConfigureAwait(false);
    }

    // Creates a fresh RemotePairing identity (Ed25519 key + AltIrk) over USB and stores it in the vault.
    private async Task ProvisionRemotePairingAsync(UsbDevice device, CancellationToken ct)
    {
        Report(PairingStep.RemotePairing, 35, "Provisioning wireless RemotePairing keys...");
        try
        {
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
            _log($"[Pairing] Identitas RemotePairing baru disimpan ke vault (nama={updated.DeviceName}, model={updated.DeviceModel}).");
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not ActionRequiredException)
        {
            _log($"[Pairing] Provisioning RemotePairing gagal: {ex.Message}");
            throw new ActionRequiredException(
                "Wireless Pairing Setup Failed",
                $"Could not provision wireless pairing keys on \"{device.Info.Name}\". Keep your iPhone unlocked on USB and click Retry.",
                ex);
        }
    }

    // Mounts the Developer Disk Image when needed, then opens the USB CoreDevice tunnel and RSD handshake.
    private async Task<(UserspaceIpv6TunnelStack Stack, RsdHandshake Rsd)> OpenUsbTunnelAsync(UsbDevice device, CancellationToken ct)
    {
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
            _log($"[Pairing] Tunnel USB / DDI gagal: {ex.Message}");
            throw new ActionRequiredException(
                "Developer Image / CoreDevice Setup Failed",
                $"Failed to mount Developer Disk Image or open CoreDevice tunnel for \"{device.Info.Name}\". Unlock your iPhone, verify Windows has internet access for DDI download, and click Retry.",
                ex);
        }
    }

    // Mounts the Personalized Developer Disk Image with this device's ECID.
    private async Task MountPersonalizedDdiAsync(UsbDevice device, CancellationToken ct)
    {
        Report(PairingStep.DeveloperDiskImage, 70, "Checking Personalized Developer Disk Image...");
        async Task<Stream> OpenMounterAsync(CancellationToken token)
        {
            var ep = await device.Lockdown
                .StartServiceAsync(MobileImageMounterClient.LockdownServiceName, device.Record.EscrowBag, token).ConfigureAwait(false);
            return await OpenLockdownServiceStreamAsync(device.UsbDeviceId, ep, device.Record, token).ConfigureAwait(false);
        }

        await using var initialStream = await OpenMounterAsync(ct).ConfigureAwait(false);
        using var mounter = new MobileImageMounterClient(initialStream);
        if (await mounter.IsImageMountedAsync("Personalized", ct).ConfigureAwait(false))
        {
            _log("[Pairing] Personalized DDI sudah terpasang.");
            return;
        }

        string ddiDir = await DdiManager.EnsureDdiDownloadedAsync(
            DdiKind.Personalized,
            (pct, msg) => _progress?.Report(new PairingProgress(PairingStep.DeveloperDiskImage, pct, msg)),
            ct).ConfigureAwait(false);
        byte[] image = await File.ReadAllBytesAsync(Path.Combine(ddiDir, "Image.dmg"), ct).ConfigureAwait(false);
        byte[] trustcache = await File.ReadAllBytesAsync(Path.Combine(ddiDir, "Image.dmg.trustcache"), ct).ConfigureAwait(false);
        byte[] manifest = await File.ReadAllBytesAsync(Path.Combine(ddiDir, "BuildManifest.plist"), ct).ConfigureAwait(false);

        Report(PairingStep.DeveloperDiskImage, 78, "Mounting Personalized Developer Disk Image...");
        await mounter.MountPersonalizedAsync(OpenMounterAsync, image, trustcache, manifest, device.Info.Ecid, ct).ConfigureAwait(false);
        _log($"[Pairing] Personalized DDI terpasang untuk ECID={device.Info.Ecid}.");
    }
}
