using IphoneFluent.AppleProtocol.Lockdown;
using IphoneFluent.AppleProtocol.Plist;
using IphoneFluent.AppleProtocol.RemotePairing;
using IphoneFluent.AppleProtocol.RemoteXpc;
using IphoneFluent.AppleProtocol.Security;
using IphoneFluent.AppleProtocol.Tunnel;
using IphoneFluent.AppleProtocol.Usbmux;

namespace iFluent;

public sealed partial class PairingFlow
{
    public PairingFlow(DeviceSecretVault vault, string? hostName = null, IProgress<PairingProgress>? progress = null)
    {
        _vault = vault;
        _hostName = string.IsNullOrWhiteSpace(hostName) ? Environment.MachineName : hostName;
        _progress = progress;
    }
}
