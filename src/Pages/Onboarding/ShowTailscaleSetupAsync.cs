using iFluent.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace iFluent.Pages.Onboarding;

// Modal dialogs shown during USB onboarding: reset confirmation, passcode prompt, Tailscale setup and action/retry.
public static partial class OnboardingDialogs
{
    // Proses ini menawarkan Tailscale (opsional) setelah PIN; hanya muncul jika Windows sudah login Tailscale.
    public static async Task<TailscaleSetupResult> ShowTailscaleSetupAsync(
        XamlRoot xamlRoot, TailscaleStatusSnapshot snap, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var accountNote = new TextBlock
        {
            IsTextSelectionEnabled = true,
            Text = $"Windows is signed in to Tailscale ({snap.AccountLabel ?? snap.SelfIpv4 ?? "Connected"}).",
            TextWrapping = TextWrapping.Wrap
        };

        var enableToggle = new ToggleSwitch
        {
            Header = "Tailscale Remote Connection",
            OnContent = "Enabled (fallback when outside local Wi-Fi)",
            OffContent = "Disabled (local Wi-Fi only)",
            IsOn = true
        };

        var preferToggle = new ToggleSwitch
        {
            Header = "Prefer Tailscale over Wi-Fi Lokal",
            OnContent = "Try Tailscale first",
            OffContent = "Try local Wi-Fi first",
            IsOn = false,
            IsEnabled = true
        };

        ComboBox? peerCombo = null;
        TextBox? ipBox = null;

        if (snap.Peers.Count > 0)
        {
            peerCombo = new ComboBox
            {
                Header = "iPhone Tailscale Peer (optional)",
                HorizontalAlignment = HorizontalAlignment.Stretch,
                ItemsSource = snap.Peers,
                DisplayMemberPath = nameof(TailscalePeerInfo.DisplayLabel),
                IsEnabled = true
            };
            TailscalePeerInfo? defaultPeer =
                snap.Peers.FirstOrDefault(p => p.IsIos && p.Online) ??
                snap.Peers.FirstOrDefault(p => p.IsIos);
            if (defaultPeer is not null)
            {
                peerCombo.SelectedItem = defaultPeer;
            }
        }
        else
        {
            ipBox = new TextBox
            {
                Header = "iPhone Tailscale IP (optional)",
                PlaceholderText = "100.x.y.z (auto-detected if online on Tailnet)",
                IsEnabled = true
            };
        }

        enableToggle.Toggled += (_, _) =>
        {
            if (!enableToggle.IsOn) preferToggle.IsOn = false;
        };

        var panel = new StackPanel { Spacing = 10, Width = 390 };
        panel.Children.Add(accountNote);
        panel.Children.Add(enableToggle);
        panel.Children.Add(preferToggle);
        if (peerCombo is not null) panel.Children.Add(peerCombo);
        if (ipBox is not null) panel.Children.Add(ipBox);

        var dialog = new ContentDialog
        {
            XamlRoot = xamlRoot,
            Title = "Configure Tailscale Remote Access",
            Content = panel,
            PrimaryButtonText = "Continue",
            DefaultButton = ContentDialogButton.Primary
        };

        ContentDialogResult result = await ShowWithCancelAsync(dialog, ct);
        string? selectedIp = peerCombo?.SelectedItem is TailscalePeerInfo selectedPeer
            ? selectedPeer.Ipv4
            : ipBox?.Text?.Trim();

        return new TailscaleSetupResult(
            Saved: result == ContentDialogResult.Primary,
            Enabled: enableToggle.IsOn,
            PreferOverLan: enableToggle.IsOn && preferToggle.IsOn,
            SelectedIp: string.IsNullOrWhiteSpace(selectedIp) ? null : selectedIp);
    }
}
