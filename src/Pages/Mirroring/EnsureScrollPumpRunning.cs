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
    private void EnsureScrollPumpRunning()
    {
        if (_scrollPumpTimer is null)
        {
            _scrollPumpTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
            _scrollPumpTimer.Tick += (_, _) =>
            {
                if (_closing || !Mirror.IsConnected || _pointerDown || Mirror.IsIphoneLocked || Mirror.IsUnlocking)
                {
                    CancelActiveTrackpadScroll();
                    return;
                }

                long now = Environment.TickCount64;
                var cmd = _scrollPlanner.Step(now);
                var cmdH = _scrollPlannerH.Step(now);
                if (cmd.Kind != ScrollActionKind.None)
                {
                    _ = Mirror.ExecuteScrollCommandAsync(cmd);
                }
                if (cmdH.Kind != ScrollActionKind.None)
                {
                    _ = Mirror.ExecuteScrollCommandAsync(cmdH with { Horizontal = true });
                }
                if (cmd.Kind == ScrollActionKind.None && cmdH.Kind == ScrollActionKind.None &&
                    !_scrollPlanner.IsActive && !_scrollPlannerH.IsActive)
                {
                    _scrollPumpTimer.Stop();
                }
            };
        }
        if (!_scrollPumpTimer.IsEnabled)
        {
            _scrollPumpTimer.Start();
        }
    }
}
