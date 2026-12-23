namespace iFluent.Pages.Mirroring;

// Requests a fresh keyframe from the active video stream.
public sealed partial class MirroringController
{
    // Proses ini meminta keyframe baru dari stream video (misal setelah layar diam lama).
    public async Task RequestKeyframeAsync()
    {
        if (Volatile.Read(ref _displaySession) is { } display)
        {
            await display.RequestKeyframeAsync().ConfigureAwait(false);
        }
    }
}
