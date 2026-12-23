using System.Net;
using System.Net.Sockets;
using IphoneFluent.AppleProtocol;
using IphoneFluent.AppleProtocol.Discovery;
using IphoneFluent.AppleProtocol.RemotePairing;
using IphoneFluent.AppleProtocol.RemoteXpc;
using IphoneFluent.AppleProtocol.Security;
using IphoneFluent.AppleProtocol.Tunnel;

namespace iFluent.Pages.Mirroring;

// Clean wireless connection logic for both local Wi-Fi and Tailscale.
//
// Order:
// 1. Build the path plan from user preferences: local Wi-Fi first by default, Tailscale first when
//    requested, Tailscale-only when selected.
// 2. Find the iPhone endpoint on the chosen path:
//    - Local Wi-Fi: mDNS `_remotepairing._tcp` filtered by AltIrk, plus a direct probe of the last
//      known LAN IP when it is on the same subnet.
//    - Tailscale: unicast mDNS to the 100.x address, then a TCP scan of the RemotePairing port range.
// 3. Establish the session: RemotePairing Pair-Verify, create the TLS-PSK listener, connect the data
//    channel, authenticate TLS-PSK, run the CDTunnel handshake, then the RSD handshake.
// 4. If the first path fails on a network error and the other path is allowed, try the other path.
//
// Every decision is logged with the reason and the result.
public static class ConnectionWireless
{
    private static readonly ushort[] RemotePairingPorts = BuildPortRange(49152, 49172);

    public static async Task<IphoneSession> ConnectAsync(
        DeviceSecretVault vault,
        string hostName,
        StoredDeviceRecord record,
        ConnectWirelessOptions options,
        Action<int, string>? onProgress,
        CancellationToken ct)
    {
        if (record.RemotePairingIdentity is not { AltIrk.Length: 16 } rpId)
        {
            throw new InvalidOperationException($"Device '{record.Udid}' lacks RemotePairing credentials. Plug via USB first.");
        }

        var plan = BuildPlan(record, options);
        AppleLog.Write($"[Wireless] Rencana koneksi: tailscale={(plan.TailscaleIp?.ToString() ?? "nonaktif")}, lanHint={(plan.LanHintIp?.ToString() ?? "tidak ada")}, cobaTailscaleDulu={plan.TryTailscaleFirst}, tailscaleOnly={plan.TailscaleOnly}.");

        using var overallCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        overallCts.CancelAfter(TimeSpan.FromSeconds(22));
        CancellationToken attemptCt = overallCts.Token;

        try
        {
            var first = await FindTargetAsync(record, rpId, plan, onProgress, attemptCt).ConfigureAwait(false);
            if (first.Target is not null)
            {
                try
                {
                    return await EstablishSessionAsync(vault, hostName, record, rpId, first.Target, first.ViaTailscale, onProgress, attemptCt).ConfigureAwait(false);
                }
                catch (Exception ex) when (!first.ViaTailscale && plan.CanFallbackToTailscale &&
                                           ex is IOException or SocketException or TimeoutException)
                {
                    AppleLog.Write($"[Wireless] Koneksi lewat Wi-Fi Lokal gagal ({ex.Message}); mencoba fallback Tailscale.");
                    var tsTarget = await TailscaleFindAsync(plan.TailscaleIp!, record, rpId.AltIrk, onProgress, attemptCt).ConfigureAwait(false);
                    if (tsTarget is null)
                    {
                        throw;
                    }
                    return await EstablishSessionAsync(vault, hostName, record, rpId, tsTarget, usingTailscale: true, onProgress, attemptCt).ConfigureAwait(false);
                }
            }

            if (!plan.TryTailscaleFirst && plan.CanFallbackToTailscale)
            {
                AppleLog.Write("[Wireless] iPhone tidak ditemukan di Wi-Fi Lokal; mencoba Tailscale.");
                var tsTarget = await TailscaleFindAsync(plan.TailscaleIp!, record, rpId.AltIrk, onProgress, attemptCt).ConfigureAwait(false);
                if (tsTarget is not null)
                {
                    return await EstablishSessionAsync(vault, hostName, record, rpId, tsTarget, usingTailscale: true, onProgress, attemptCt).ConfigureAwait(false);
                }
            }

            throw new TimeoutException(plan.TailscaleIp is not null
                ? "iPhone not found on Wi-Fi Lokal or Tailscale (ensure Wi-Fi/Tailscale is active and iPhone is awake)."
                : "iPhone not found on Wi-Fi Lokal (check same Wi-Fi network or log in Tailscale for fallback).");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested && overallCts.IsCancellationRequested)
        {
            throw new TimeoutException("Connection timed out while searching or pairing with iPhone.");
        }
    }

    private sealed record WirelessPlan(IPAddress? LanHintIp, IPAddress? TailscaleIp, bool TryTailscaleFirst, bool TailscaleOnly)
    {
        public bool CanFallbackToTailscale => !TailscaleOnly && TailscaleIp is not null;
    }

    private static WirelessPlan BuildPlan(StoredDeviceRecord record, ConnectWirelessOptions options)
    {
        string? tsIpStr = options.TailscaleEnabled
            ? (string.IsNullOrWhiteSpace(options.OverrideTailscaleIp) ? record.TailscaleIp : options.OverrideTailscaleIp.Trim())
            : null;
        IPAddress? tsIp = IPAddress.TryParse(tsIpStr, out var parsedTs) ? parsedTs : null;
        IPAddress? lanHintIp = IPAddress.TryParse(record.LastWifiIp, out var parsedLan) ? parsedLan : null;
        bool tryTailscaleFirst = tsIp is not null && (options.PreferTailscale || record.PreferTailscale || options.TailscaleOnly);
        return new WirelessPlan(lanHintIp, tsIp, tryTailscaleFirst, options.TailscaleOnly);
    }

    private static async Task<(MdnsDiscoveredEndpoint? Target, bool ViaTailscale)> FindTargetAsync(
        StoredDeviceRecord record, RemotePairingIdentity rpId, WirelessPlan plan,
        Action<int, string>? onProgress, CancellationToken ct)
    {
        onProgress?.Invoke(10, plan.TryTailscaleFirst ? "Searching via Tailscale..." : "Searching via Wi-Fi Lokal...");

        if (plan.TryTailscaleFirst)
        {
            var ts = await TailscaleFindAsync(plan.TailscaleIp!, record, rpId.AltIrk, onProgress, ct).ConfigureAwait(false);
            if (ts is not null) return (ts, true);
            AppleLog.Write("[Wireless] Tailscale tidak menemukan iPhone; mencoba Wi-Fi Lokal.");
        }

        if (!plan.TailscaleOnly)
        {
            if (plan.TryTailscaleFirst) onProgress?.Invoke(20, "Tailscale unreachable. Searching via Wi-Fi Lokal...");
            var lan = await LocalFindAsync(plan.LanHintIp, record, rpId.AltIrk, onProgress, ct).ConfigureAwait(false);
            if (lan is not null) return (lan, false);
            AppleLog.Write("[Wireless] Wi-Fi Lokal tidak menemukan iPhone.");
        }

        return (null, false);
    }

    private static async Task<MdnsDiscoveredEndpoint?> LocalFindAsync(
        IPAddress? lanHintIp, StoredDeviceRecord record, byte[] altIrk, Action<int, string>? onProgress, CancellationToken ct)
    {
        onProgress?.Invoke(15, "Searching via Wi-Fi Lokal (mDNS)...");
        using var winCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        bool hintOnSameSubnet = lanHintIp is not null && IsOnActiveLocalSubnet(lanHintIp);

        var tasks = new List<Task<MdnsDiscoveredEndpoint?>>
        {
            RunMdnsLanProbeAsync(lanHintIp, altIrk, winCts.Token)
        };
        if (hintOnSameSubnet)
        {
            tasks.Add(RunDirectLanHintProbeAsync(lanHintIp!, record, winCts.Token));
        }

        try
        {
            while (tasks.Count > 0)
            {
                var done = await Task.WhenAny(tasks).ConfigureAwait(false);
                tasks.Remove(done);
                var found = await done.ConfigureAwait(false);
                if (found is not null)
                {
                    AppleLog.Write($"[Wireless] iPhone ditemukan di Wi-Fi Lokal: {found.IpAddress}:{found.Port}.");
                    return found;
                }
            }
            return null;
        }
        finally
        {
            winCts.Cancel();
        }
    }

    private static async Task<MdnsDiscoveredEndpoint?> RunMdnsLanProbeAsync(IPAddress? lanHintIp, byte[] altIrk, CancellationToken ct)
    {
        int[] windowMs = [900, 1200, 1500];
        for (int round = 0; round < windowMs.Length && !ct.IsCancellationRequested; round++)
        {
            var eps = await MdnsDiscovery.DiscoverRemotePairingAsync(
                lanHintIp, altIrk, TimeSpan.FromMilliseconds(windowMs[round]), ct).ConfigureAwait(false);
            foreach (var ep in eps)
            {
                if (MdnsDiscovery.IsVirtualOrTailscaleIpv4(ep.IpAddress)) continue;
                if (await ProbeSinglePortAsync(ep.IpAddress, ep.Port, ct).ConfigureAwait(false) is not null)
                {
                    return ep;
                }
                AppleLog.Write($"[Wireless] Hasil mDNS {ep.IpAddress}:{ep.Port} tidak menjawab TCP; dilewati.");
            }
            if (round + 1 < windowMs.Length)
            {
                try { await Task.Delay(250, ct).ConfigureAwait(false); } catch (OperationCanceledException) { break; }
            }
        }
        return null;
    }

    private static async Task<MdnsDiscoveredEndpoint?> RunDirectLanHintProbeAsync(IPAddress lanHintIp, StoredDeviceRecord record, CancellationToken ct)
    {
        try
        {
            using var scanCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            scanCts.CancelAfter(TimeSpan.FromMilliseconds(2200));
            ushort? openPort = await ScanOpenPortAsync(lanHintIp, record.LastWifiPort, scanCts.Token).ConfigureAwait(false);
            if (openPort is > 0)
            {
                return new MdnsDiscoveredEndpoint(
                    lanHintIp, openPort.Value, string.Empty, string.Empty, null, null, record.DeviceModel, record.DeviceName);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            AppleLog.Write($"[Wireless] Probe langsung IP LAN {lanHintIp} gagal: {ex.Message}.");
        }
        return null;
    }

    private static async Task<MdnsDiscoveredEndpoint?> TailscaleFindAsync(
        IPAddress tailscaleIp, StoredDeviceRecord record, byte[] altIrk, Action<int, string>? onProgress, CancellationToken ct)
    {
        onProgress?.Invoke(26, "Searching via Tailscale...");
        var eps = await MdnsDiscovery.DiscoverRemotePairingUnicastAsync(
            tailscaleIp, altIrk, TimeSpan.FromMilliseconds(1200), ct).ConfigureAwait(false);
        if (eps.Count > 0)
        {
            AppleLog.Write($"[Wireless] iPhone ditemukan lewat unicast mDNS Tailscale: {eps[0].IpAddress}:{eps[0].Port}.");
            return eps[0];
        }

        onProgress?.Invoke(34, "Scanning Tailscale RemotePairing ports...");
        ushort? openPort = await ScanOpenPortAsync(tailscaleIp, record.LastWifiPort, ct).ConfigureAwait(false);
        if (openPort is > 0)
        {
            AppleLog.Write($"[Wireless] iPhone ditemukan lewat scan port Tailscale: {tailscaleIp}:{openPort}.");
            return new MdnsDiscoveredEndpoint(
                tailscaleIp, openPort.Value, string.Empty, string.Empty, null, null, record.DeviceModel, record.DeviceName);
        }

        AppleLog.Write($"[Wireless] Tidak ada endpoint Tailscale yang menjawab untuk {tailscaleIp}.");
        return null;
    }

    private static async Task<ushort?> ScanOpenPortAsync(IPAddress targetIp, int? preferredPort, CancellationToken ct)
    {
        var candidates = new List<ushort>(24);
        if (preferredPort is > 0 and <= 65535)
        {
            candidates.Add((ushort)preferredPort.Value);
        }
        foreach (ushort p in RemotePairingPorts)
        {
            if (preferredPort != p) candidates.Add(p);
        }

        using var scanCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        scanCts.CancelAfter(TimeSpan.FromMilliseconds(2800));
        var probeTasks = candidates.Select(port => ProbeSinglePortAsync(targetIp, port, scanCts.Token)).ToList();
        while (probeTasks.Count > 0)
        {
            var finished = await Task.WhenAny(probeTasks).ConfigureAwait(false);
            probeTasks.Remove(finished);
            ushort? open = await finished.ConfigureAwait(false);
            if (open.HasValue)
            {
                scanCts.Cancel();
                return open.Value;
            }
        }
        return null;
    }

    private static async Task<ushort?> ProbeSinglePortAsync(IPAddress ip, ushort port, CancellationToken ct)
    {
        using var tcp = new TcpClient(ip.AddressFamily) { NoDelay = true };
        try
        {
            await tcp.ConnectAsync(ip, port, ct).ConfigureAwait(false);
            return tcp.Connected ? port : null;
        }
        catch
        {
            return null;
        }
    }

    private static bool IsOnActiveLocalSubnet(IPAddress targetIp)
    {
        if (targetIp.AddressFamily != AddressFamily.InterNetwork || MdnsDiscovery.IsVirtualOrTailscaleIpv4(targetIp))
        {
            return false;
        }

        try
        {
            uint targetVal = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(targetIp.GetAddressBytes());
            foreach (var nic in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up) continue;
                if (nic.NetworkInterfaceType is System.Net.NetworkInformation.NetworkInterfaceType.Loopback or System.Net.NetworkInformation.NetworkInterfaceType.Tunnel) continue;
                if (MdnsDiscovery.IsVirtualOrTunnelAdapter(nic.Name, nic.Description)) continue;

                foreach (var ua in nic.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    if (MdnsDiscovery.IsVirtualOrTailscaleIpv4(ua.Address)) continue;
                    if (ua.IPv4Mask is null) continue;

                    uint localVal = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(ua.Address.GetAddressBytes());
                    uint maskVal = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(ua.IPv4Mask.GetAddressBytes());
                    if ((localVal & maskVal) == (targetVal & maskVal)) return true;
                }
            }
        }
        catch
        {
        }
        return false;
    }

    private static ushort[] BuildPortRange(ushort from, ushort to)
    {
        var list = new List<ushort>(to - from + 1);
        for (ushort p = from; p <= to; p++) list.Add(p);
        return list.ToArray();
    }

    // Builds the session to the found endpoint: Pair-Verify, create tunnel listener, TLS-PSK data
    // channel, CDTunnel handshake, then RSD handshake.
    private static async Task<IphoneSession> EstablishSessionAsync(
        DeviceSecretVault vault, string hostName, StoredDeviceRecord record, RemotePairingIdentity rpId,
        MdnsDiscoveredEndpoint target, bool usingTailscale, Action<int, string>? onProgress, CancellationToken ct)
    {
        string label = usingTailscale ? "Tailscale" : "Wi-Fi Lokal";
        AppleLog.Write($"[Wireless] Membangun sesi lewat {label} ke {target.IpAddress}:{target.Port}.");
        onProgress?.Invoke(45, $"Pairing via {label} ({target.IpAddress}:{target.Port})...");

        ushort tunnelPort;
        byte[] tunnelPsk;
        using (var controlTcp = new TcpClient { NoDelay = true })
        {
            using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            connectCts.CancelAfter(TimeSpan.FromSeconds(4));
            await controlTcp.ConnectAsync(target.IpAddress, target.Port, connectCts.Token).ConfigureAwait(false);

            using var rp = new RemotePairingClient(controlTcp.GetStream(), hostName);
            await rp.AttemptPairVerifyAsync(ct).ConfigureAwait(false);
            if (!await rp.TryValidatePairingAsync(rpId, ct).ConfigureAwait(false))
            {
                AppleLog.Write("[Wireless] Pair-Verify ditolak iPhone; trust harus diperbarui lewat USB.");
                throw new UnauthorizedAccessException("Wireless Pair-Verify rejected by iPhone. Re-connect via USB to refresh trust.");
            }

            tunnelPsk = rp.EncryptionKey;
            tunnelPort = await rp.CreateTcpTunnelListenerAsync(ct).ConfigureAwait(false);
            AppleLog.Write($"[Wireless] Pair-Verify berhasil; listener tunnel dibuat di port {tunnelPort}.");
        }

        onProgress?.Invoke(65, $"Opening {label} TLS-PSK CDTunnel on port {tunnelPort}...");
        var dataTcp = new TcpClient { NoDelay = true };
        UserspaceIpv6TunnelStack? stack = null;
        try
        {
            using (var connectCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                connectCts.CancelAfter(TimeSpan.FromSeconds(4));
                await dataTcp.ConnectAsync(target.IpAddress, tunnelPort, connectCts.Token).ConfigureAwait(false);
            }

            var tlsStream = await TlsPskStream.AuthenticateAsClientAsync(dataTcp.GetStream(), tunnelPsk, ct).ConfigureAwait(false);
            CdTunnel cdTunnel;
            try
            {
                cdTunnel = await CdTunnel.HandshakeAsync(tlsStream, ct).ConfigureAwait(false);
            }
            catch
            {
                await tlsStream.DisposeAsync().ConfigureAwait(false);
                throw;
            }

            stack = new UserspaceIpv6TunnelStack(cdTunnel);

            onProgress?.Invoke(82, "Performing Wireless RemoteXPC RSD handshake...");
            await using var rsdStream = await stack.OpenTcpStreamAsync(cdTunnel.Info.ServerRsdPort, ct).ConfigureAwait(false);
            var rsd = await RsdHandshake.PerformAsync(rsdStream, ct).ConfigureAwait(false);

            if (usingTailscale)
            {
                vault.UpdateTailscaleEndpoint(record.Udid, target.IpAddress.ToString());
            }
            else
            {
                vault.UpdateLastWifiEndpoint(record.Udid, target.IpAddress.ToString(), target.Port);
            }
            AppleLog.Write($"[Wireless] Sesi {label} siap; endpoint disimpan ke vault (layanan RSD={rsd.Services.Count}).");

            var info = new ConnectedDeviceInfo(
                record.Udid,
                target.Name ?? record.DeviceName ?? "iPhone",
                target.Model ?? record.DeviceModel ?? "iPhone",
                string.Empty,
                0,
                usingTailscale ? ConnectionTransportKind.Tailscale : ConnectionTransportKind.Wifi,
                target.IpAddress.ToString(),
                DeveloperModeEnabled: true);

            onProgress?.Invoke(100, $"Connected via {label}.");
            return new IphoneSession(info, stack, rsd);
        }
        catch
        {
            dataTcp.Dispose();
            if (stack is not null)
            {
                await stack.DisposeAsync().ConfigureAwait(false);
            }
            throw;
        }
    }
}
