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
    private void TouchOverlay_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_pointerDown || !Mirror.IsConnected)
        {
            return;
        }

        var pt = e.GetCurrentPoint(TouchOverlay);
        if (e.Pointer.PointerDeviceType == PointerDeviceType.Mouse && !pt.Properties.IsLeftButtonPressed)
        {
            EndPointerTouch(e);
            return;
        }

        e.Handled = true;
        if (!_pointerMovedPastDeadzone)
        {
            double dx = pt.Position.X - _pressPixelX;
            double dy = pt.Position.Y - _pressPixelY;
            if (dx * dx + dy * dy < 16)
            {
                return;
            }
            _pointerMovedPastDeadzone = true;
        }
        if (TryMapPointerToNormalized(pt, out double nx, out double ny))
        {
            _lastNormX = nx;
            _lastNormY = ny;
            _ = Mirror.SendTouchNormalizedAsync(true, nx, ny, isMove: true);
        }
    }
}
