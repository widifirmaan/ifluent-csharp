using IphoneFluent.AppleProtocol.Ddi;
using IphoneFluent.AppleProtocol.Lockdown;
using IphoneFluent.AppleProtocol.Plist;
using IphoneFluent.AppleProtocol.RemoteXpc;
using IphoneFluent.AppleProtocol.Security;
using IphoneFluent.AppleProtocol.Tunnel;
using IphoneFluent.AppleProtocol.Usbmux;

namespace iFluent;

// Clean USB onboarding pairing flow.
//
// Order of operations:
// 1. Get or create the USB trust record (Pair dialog on iPhone).
// 2. Open an authenticated Lockdown session. If a cached record is rejected, delete it and pair again once.
// 3. Read device info (name, model, iOS version, ECID).
// 4. Enable Wi-Fi sync.
// 5. Ensure Developer Mode is ON.
// 6. Provision a fresh RemotePairing identity (keys + AltIrk) and save it to the vault.
// 7. Mount the Developer Disk Image when needed.
// 8. Open the USB CoreDevice tunnel and perform the RSD handshake.
//
// Every step logs why it failed and what the user must do to fix it.
public sealed partial class PairingFlow
{
    public const string CoreDeviceProxyServiceName = "com.apple.internal.devicecompute.CoreDeviceProxy";
    public const string RemotePairingLockdownServiceName = "com.apple.dt.remotepairingdeviced.lockdown";

    private readonly DeviceSecretVault _vault;
    private readonly string _hostName;
    private readonly IProgress<PairingProgress>? _progress;
    private readonly Action<string> _log;

    public PairingFlow(DeviceSecretVault vault, string? hostName = null, IProgress<PairingProgress>? progress = null, Action<string>? log = null)
    {
        _vault = vault;
        _hostName = string.IsNullOrWhiteSpace(hostName) ? Environment.MachineName : hostName;
        _progress = progress;
        _log = log ?? (_ => { });
    }

    public event Action<PairingStep, string>? StepChanged;

    private void Report(PairingStep step, int percent, string message)
    {
        StepChanged?.Invoke(step, message);
        _progress?.Report(new PairingProgress(step, percent, message));
    }

    private sealed record UsbDeviceInfo(string Name, string ProductType, string ProductVersion, ulong Ecid);

    private sealed record UsbDevice(
        uint UsbDeviceId, string Udid, UsbDeviceInfo Info, LockdownClient Lockdown, PairingRecord Record);
}

// Result of a completed USB pairing flow.
public sealed record PairedUsbDevice(
    string Udid,
    string Name,
    string Model,
    string ProductVersion,
    ulong Ecid,
    UserspaceIpv6TunnelStack Tunnel,
    RsdHandshake Rsd);
