using System.Runtime.CompilerServices;
using IphoneFluent.AppleProtocol.Plist;

namespace IphoneFluent.AppleProtocol.RemoteXpc;

public sealed class CoreDeviceException : Exception
{
    public CoreDeviceException(string message) : base(message) { }
}

// Wraps RemoteXpcClient with CoreDevice invocation framing (DDI protocol versions 0 and 2, action dispatch, and side-channel streaming).
public sealed class CoreDeviceServiceClient : IAsyncDisposable, IDisposable
{
    private const string CoreDeviceVersion = "629.3";
    private const string SideChannelStatusKey = "CoreDevice.XPCMessageKey.sideChannelStatus";

    private readonly RemoteXpcClient _xpc;
    private readonly SemaphoreSlim _rpcLock = new(1, 1);

    private CoreDeviceServiceClient(RemoteXpcClient xpc)
    {
        _xpc = xpc;
    }

    public static async Task<CoreDeviceServiceClient> CreateAsync(Stream stream, CancellationToken ct = default)
    {
        var xpc = new RemoteXpcClient(stream);
        try
        {
            await xpc.DoHandshakeAsync(ct).ConfigureAwait(false);
        }
        catch
        {
            xpc.Dispose();
            throw;
        }
        return new CoreDeviceServiceClient(xpc);
    }

    public RemoteXpcClient InnerXpc => _xpc;

    public Task<PlistValue> InvokeWithPlistAsync(
        string featureIdentifier,
        Dictionary<string, PlistValue> input,
        CancellationToken ct = default) =>
        InvokeInnerAsync(featureIdentifier, input, null, ct);


    private async Task<PlistValue> InvokeInnerAsync(
        string? featureIdentifier,
        Dictionary<string, PlistValue>? input,
        string? actionIdentifier,
        CancellationToken ct)
    {
        // CoreDevice features (appservice launchapplication, etc.) expect protocol version 2.
        long protoVer = 2;
        var inputObj = input is null ? XpcObject.Dict() : XpcObject.FromPlist(PlistValue.Dict(input));
        var req = BuildEnvelope(featureIdentifier, inputObj, actionIdentifier, protoVer);

        // ReplyChannel is an uncorrelated FIFO; serialize request/reply on the shared client.
        await _rpcLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await _xpc.SendObjectAsync(req, expectReply: true, ct).ConfigureAwait(false);
            var reply = await _xpc.ReceiveAsync(TimeSpan.FromSeconds(15), ct).ConfigureAwait(false);

            if (reply.Get("CoreDevice.output") is { } output)
            {
                return output;
            }

            if (reply.Get("CoreDevice.error") is { } err)
            {
                string? desc = err.Get("userInfo")?.Get("NSLocalizedDescription")?.AsString()
                    ?? err.Get("userInfo")?.Get("NSDebugDescription")?.AsString();
                if (desc is null)
                {
                    // Dump the error dict once so an unknown reject format is diagnosable from the log.
                    desc = err.AsDict() is { } errDict
                        ? "error dictionary: " + string.Join(", ", errDict.Keys)
                        : err.AsString() ?? err.Kind.ToString();
                }
                long? code = err.Get("code")?.AsInt64();
                string suffix = code is not null ? $" (code {code})" : string.Empty;
                throw new CoreDeviceException($"CoreDevice invocation failed: {desc}{suffix}");
            }

            throw new CoreDeviceException("Missing CoreDevice.output in reply.");
        }
        finally
        {
            _rpcLock.Release();
        }
    }

    private static XpcObject BuildEnvelope(
        string? featureIdentifier,
        XpcObject inputObj,
        string? actionIdentifier,
        long protocolVersion)
    {
        // Ported from pymobiledevice3 remote/core_device/core_device_service.py invoke():
        // "CoreDevice.action" is only sent alongside a featureIdentifier; actionIdentifier is
        // only added for actions that expose it (streaming features).
        var req = new Dictionary<string, XpcObject>(StringComparer.Ordinal)
        {
            ["CoreDevice.CoreDeviceDDIProtocolVersion"] = XpcObject.Int64(protocolVersion),
            ["CoreDevice.coreDeviceVersion"] = BuildVersionObject(CoreDeviceVersion),
            ["CoreDevice.deviceIdentifier"] = XpcObject.String(Guid.NewGuid().ToString("D"))
        };
        if (!string.IsNullOrEmpty(featureIdentifier))
        {
            req["CoreDevice.featureIdentifier"] = XpcObject.String(featureIdentifier);
            req["CoreDevice.action"] = XpcObject.Dict();
        }
        req["CoreDevice.input"] = inputObj;
        req["CoreDevice.invocationIdentifier"] = XpcObject.String(Guid.NewGuid().ToString("D"));
        if (!string.IsNullOrEmpty(actionIdentifier))
        {
            req["CoreDevice.actionIdentifier"] = XpcObject.String(actionIdentifier);
        }
        return XpcObject.Dict(req);
    }

    private static XpcObject BuildVersionObject(string version)
    {
        var components = new List<XpcObject>();
        foreach (string part in version.Split('.'))
        {
            if (ulong.TryParse(part, out ulong num))
            {
                components.Add(XpcObject.UInt64(num));
            }
        }
        return XpcObject.Dict(new Dictionary<string, XpcObject>(StringComparer.Ordinal)
        {
            ["originalComponentsCount"] = XpcObject.Int64(components.Count),
            ["components"] = XpcObject.Array(components),
            ["stringValue"] = XpcObject.String(version)
        });
    }

    public void Dispose() => _xpc.Dispose();
    public ValueTask DisposeAsync() => _xpc.DisposeAsync();
}
