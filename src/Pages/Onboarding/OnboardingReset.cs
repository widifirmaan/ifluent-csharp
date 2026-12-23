using iFluent.Services;
using IphoneFluent.Clipboard;

namespace iFluent.Pages.Onboarding;

// Resets every piece of per-install state before a fresh USB setup: vault, preferences, clipboard cache, logs.
public static class OnboardingReset
{
    // Proses ini mereset seluruh state aplikasi sebelum setup baru.
    // Vault device dihapus, preferensi kembali default, inbox clipboard dikosongkan, dan log dibersihkan.
    public static async Task ResetAllAsync(AppController app, CancellationToken ct)
    {
        Trace.Step("src/Pages/Onboarding/OnboardingReset.cs:13", "enter method");
        await Task.CompletedTask.ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();

        app.Vault.ClearAllDevices();
        app.ResetPreferencesToDefaults();

        var inbox = new ClipboardInboxWriter(AppData.Root);
        inbox.ClearInbox();

        app.Logs.Clear();
        app.RefreshSavedDevices();
        app.Log("[Setup] Reset saved devices, PINs, clipboard cache, and preferences to defaults.");
        app.RaiseStateChanged();
    }
}
