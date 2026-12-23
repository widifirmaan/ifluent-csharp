using System.Net;
using System.Net.Sockets;

namespace iFluent.Pages.Mirroring;

// TCP probes for the dynamic RemotePairing port an iPhone opens on Wi-Fi (49152-49172 range).
public static partial class RemotePairingProbe
{
    public static async Task<ushort?> ProbeSinglePortAsync(IPAddress ip, ushort port, CancellationToken ct)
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
}
