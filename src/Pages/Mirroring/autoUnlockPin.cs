using IphoneFluent.AppleProtocol.Services;
using IphoneFluent.Media;

namespace iFluent.Pages.Mirroring;

// HID auto-unlock: wakes the iPhone and types the saved passcode once per Wi-Fi session.
// The PIN is read from the DPAPI vault and never leaves this process in plaintext.
public sealed class AutoUnlockPin
{
    private readonly Action<string> _log;

    public AutoUnlockPin(Action<string> log)
    {
        _log = log;
    }

    // Proses ini menjalankan auto-unlock dengan PIN tersimpan setelah sesi Wi-Fi tersambung.
    // Jika device punya PIN (bukan NoPin), HID mencoba wake + swipe + ketik PIN satu kali;
    // jika gagal, error dicatat dan sesi tetap jalan (user bisa unlock manual dari tombol Lock).
    public async Task<bool> TryRunAsync(
        HidController hid,
        StoredDevicePin pin,
        CancellationToken ct)
    {
        if (pin.NoPin || string.IsNullOrWhiteSpace(pin.Pin))
        {
            return false;
        }

        try
        {
            bool ok = await hid.TryAutoUnlockWithPinAsync(pin.Pin, pin.NoPin, ct, _log).ConfigureAwait(false);
            _log(ok ? "[AutoUnlock] Executed 1-shot PIN unlock sequence." : "[AutoUnlock] PIN unlock did not complete.");
            return ok;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _log($"[AutoUnlock] Failed: {ex.Message}");
            return false;
        }
    }

    public readonly record struct StoredDevicePin(string? Pin, bool NoPin);
}
