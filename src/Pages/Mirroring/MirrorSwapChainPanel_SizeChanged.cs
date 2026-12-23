using Microsoft.UI.Input;
using iFluent.Services;
using Windows.Foundation;
using IphoneFluent.AppleProtocol;
using IphoneFluent.AppleProtocol.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using Windows.UI;
using Windows.UI.Core;
using WinRT;

namespace iFluent.Pages.Mirroring;

// The mirroring page view: screen stage (SwapChainPanel + touch overlay), bottom action bar and the
// connection/lock/clipboard modals. All protocol work stays in MirroringController, LockState and InputForwarder.
public partial class MirroringPage
{
    private void MirrorSwapChainPanel_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!_swapChainAttached)
        {
            AttachSwapChainIfReady();
            return;
        }

        float scale = Math.Max(1.0f, MirrorSwapChainPanel.CompositionScaleX);
        uint pw = (uint)Math.Max(16, Math.Ceiling(e.NewSize.Width * scale));
        uint ph = (uint)Math.Max(16, Math.Ceiling(e.NewSize.Height * scale));
        Mirror.Presenter.Resize(pw, ph, scale);

        if (_reanchorVerifyBudget > 0 && Visibility == Visibility.Visible && e.NewSize.Height >= 64)
        {
            var (vw, vh) = Mirror.Presenter.CurrentVideoSize;
            if (vw > 0 && vh > 0)
            {
                double expectedW = ph * ((double)vw / vh);
                if (Math.Abs((double)pw - expectedW) > 2.0)
                {
                    _reanchorVerifyBudget--;
                    DispatcherQueue.TryEnqueue(Host.FitWindowToVideoAspect);
                }
                else
                {
                    _reanchorVerifyBudget = 0;
                }
            }
        }
    }
}
