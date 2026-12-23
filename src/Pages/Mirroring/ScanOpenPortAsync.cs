using System.Net;
using System.Net.Sockets;

namespace iFluent.Pages.Mirroring;

// TCP probes for the dynamic RemotePairing port an iPhone opens on Wi-Fi (49152-49172 range).
public static partial class RemotePairingProbe
{
    // Proses ini mencari port RemotePairing yang terbuka di alamat iPhone.
    // Jika port terakhir yang diketahui (preferredPort) masih terbuka, langsung dipakai;
    // jika tidak, seluruh rentang 49152-49172 dipindai paralel dengan batas waktu ~2.8 detik.
    public static async Task<ushort?> ScanOpenPortAsync(IPAddress targetIp, int? preferredPort, CancellationToken ct)
    {
        var candidates = new List<ushort>(24);
        if (preferredPort is > 0 and <= 65535)
        {
            candidates.Add((ushort)preferredPort.Value);
        }
        for (ushort p = 49152; p <= 49172; p++)
        {
            if (preferredPort != p)
            {
                candidates.Add(p);
            }
        }

        using var scanCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        scanCts.CancelAfter(TimeSpan.FromMilliseconds(2800));

        var probeTasks = candidates.Select(port => ProbeSinglePortAsync(targetIp, port, scanCts.Token)).ToList();
        while (probeTasks.Count > 0)
        {
            Task<ushort?> finished = await Task.WhenAny(probeTasks).ConfigureAwait(false);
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
}
