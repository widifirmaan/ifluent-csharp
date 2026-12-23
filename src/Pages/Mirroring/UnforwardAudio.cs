namespace iFluent.Pages.Mirroring;

// Stops PC audio forwarding (used on disconnect, minimize and audio toggle off).
public sealed partial class MirroringController
{
    // Proses ini menghentikan decoder + output audio PC dan mengosongkan flag forwarding.
    private void UnforwardAudio()
    {
        bool wasForwarded = _isAudioForwardedToPc;
        _isAudioForwardedToPc = false;
        _audioPresenter.Stop();
        if (wasForwarded)
        {
            _app.Log("[Audio] Stopped PC audio forwarding.");
        }
    }
}
