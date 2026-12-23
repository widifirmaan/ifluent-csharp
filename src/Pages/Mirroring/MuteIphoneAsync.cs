using IphoneFluent.AppleProtocol.Services;

namespace iFluent.Pages.Mirroring;

// Volume-based iPhone mute/unmute via Consumer HID VolumeDown/VolumeUp holds.
// The Consumer "Mute" usage (0xE2) on iOS only lowers volume by one step. iOS ramps the
// volume continuously while VolumeDown/VolumeUp is held, so one 10 second hold mutes fully
// and one 5 second hold restores it.
public sealed partial class MirroringController
{
    private const int MuteHoldMs = 10_000;
    private const int UnmuteHoldMs = 5_000;

    // Proses ini menurunkan volume iPhone sampai minimum dengan menahan VolumeDown 10 detik.
    private static Task MuteIphoneAsync(HidController hid, CancellationToken ct) =>
        hid.PressButtonAsync(IndigoButtonKind.VolumeDown, holdMs: MuteHoldMs, ct);

    // Proses ini menaikkan volume iPhone kembali dengan menahan VolumeUp 5 detik.
    private static Task UnmuteIphoneAsync(HidController hid, CancellationToken ct) =>
        hid.PressButtonAsync(IndigoButtonKind.VolumeUp, holdMs: UnmuteHoldMs, ct);
}
