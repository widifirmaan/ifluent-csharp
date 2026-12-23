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
    private bool TryGetVideoFitRect(double panelW, double panelH, out double fitLeft, out double fitTop, out double fitW, out double fitH)
    {
        fitLeft = 0;
        fitTop = 0;
        fitW = panelW;
        fitH = panelH;

        var (vidW, vidH) = Mirror.Presenter.CurrentVideoSize;
        if (vidW == 0 || vidH == 0)
        {
            vidW = 1179;
            vidH = 2556;
        }

        double srcAspect = (double)vidW / vidH;
        double dstAspect = panelW / panelH;
        if (srcAspect > dstAspect)
        {
            fitW = panelW;
            fitH = panelW / srcAspect;
        }
        else
        {
            fitH = panelH;
            fitW = panelH * srcAspect;
        }

        fitLeft = (panelW - fitW) / 2.0;
        fitTop = (panelH - fitH) / 2.0;
        return fitW >= 1 && fitH >= 1;
    }
}
