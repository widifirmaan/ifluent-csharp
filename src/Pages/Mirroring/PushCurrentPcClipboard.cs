namespace iFluent.Pages.Mirroring;

// Manually pushes whatever is on the PC clipboard to the iPhone pasteboard.
public sealed partial class MirroringController
{
    public Task PushCurrentPcClipboardAsync(CancellationToken ct = default) =>
        Volatile.Read(ref _clipboard) is { } clipboard
            ? clipboard.PushCurrentPcClipboardAsync(ct)
            : Task.CompletedTask;
}
