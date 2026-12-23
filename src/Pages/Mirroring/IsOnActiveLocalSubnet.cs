using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Net.NetworkInformation;
using IphoneFluent.AppleProtocol.Discovery;
using IphoneFluent.AppleProtocol.Security;

namespace iFluent.Pages.Mirroring;

// Local Wi-Fi discovery for a paired iPhone: mDNS _remotepairing._tcp with the saved AltIrk,
// plus a direct TCP probe of the last known LAN IP (same subnet only).
public static partial class LocalWifiConnection
{
    // Proses ini mengecek apakah IP target berada di subnet salah satu adapter LAN aktif PC.
    // Jika IP itu milik Tailscale/virtual/APIPA, atau tidak cocok mask adapter mana pun, hasilnya false.
    public static bool IsOnActiveLocalSubnet(IPAddress targetIp)
    {
        if (targetIp.AddressFamily != AddressFamily.InterNetwork || MdnsDiscovery.IsVirtualOrTailscaleIpv4(targetIp))
        {
            return false;
        }

        try
        {
            uint targetVal = BinaryPrimitives.ReadUInt32BigEndian(targetIp.GetAddressBytes());
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                if (MdnsDiscovery.IsVirtualOrTunnelAdapter(nic.Name, nic.Description)) continue;

                foreach (var ua in nic.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    if (MdnsDiscovery.IsVirtualOrTailscaleIpv4(ua.Address)) continue;
                    if (ua.IPv4Mask is null) continue;

                    uint localVal = BinaryPrimitives.ReadUInt32BigEndian(ua.Address.GetAddressBytes());
                    uint maskVal = BinaryPrimitives.ReadUInt32BigEndian(ua.IPv4Mask.GetAddressBytes());
                    if ((localVal & maskVal) == (targetVal & maskVal))
                    {
                        return true;
                    }
                }
            }
        }
        catch
        {
        }
        return false;
    }
}
