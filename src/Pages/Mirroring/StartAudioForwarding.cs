using iFluent.Services;

namespace iFluent.Pages.Mirroring;

// Starts PC audio output (AAC-ELD decode + waveOut) for the live display stream.
public sealed partial class MirroringController
{
    // Proses ini memulai decoder AAC-ELD + output waveOut PC dengan volume dari preferensi.
    // Jika stream audio CoreDevice tidak aktif atau waveOut gagal dibuka, status forwarding tetap false dan alasannya dicatat.
    private void StartAudioForwarding(AppPreferencesData prefs)
    {
        if (_displaySession is not { IsAudioStreamActive: true })
        {
            _app.Log($"[Audio] Forward dilewati: stream audio CoreDevice tidak aktif ({_displaySession?.AudioStartupError ?? "inactive"}).");
            return;
        }
        if (_isAudioForwardedToPc && _audioPresenter.IsActive)
        {
            _app.Log("[Audio] Forward sudah berjalan; tidak memulai ulang.");
            return;
        }

        _audioPresenter.VolumePercent = Math.Clamp(prefs.PcAudioVolumePercent, 0, 100);
        _audioPresenter.Muted = false;

        if (!_audioPresenter.Start())
        {
            _app.Log($"[Audio] Output audio PC gagal dibuka: {_audioPresenter.LastError ?? "unknown"}; _isAudioForwardedToPc tetap false sehingga auto-mute tidak dijalankan.");
            _isAudioForwardedToPc = false;
            return;
        }

        _isAudioForwardedToPc = true;
        _app.Log($"[Audio] Forward suara iPhone -> PC aktif (48 kHz AAC-ELD, volume={prefs.PcAudioVolumePercent}%).");
    }
}
