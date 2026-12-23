namespace iFluent;

// Waits until the iPhone trusts this PC over USB: reuses an existing pair record or triggers the
// on-device "Trust" prompt (Pair) and saves the record once the user confirms.
public sealed partial class PairingFlow
{
    // Proses ini memastikan trust USB sudah ada sebelum reset/setup dimulai.
    // Jika pairing record sudah tersimpan, langsung true; jika belum, Pair dijalankan sehingga iPhone
    // menampilkan dialog Trust dan fungsi ini menunggu sampai user menekan Trust/Pair.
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
        catch (Exception ex)
        {
            return false;
        }
    }
}
