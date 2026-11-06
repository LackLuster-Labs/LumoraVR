// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Core.Networking.Dmx;
using Lumora.Core.Networking.Web;

namespace Lumora.Core.Networking.ArtNet;

// persistent device changes require separate per-device session consent and unicast delivery - xlinka
internal static class ArtNetDeviceChange
{
    private static readonly DmxWindow Overall = new(ArtNetLimits.AddressesPerMinuteOverall, 60);

    public static async Task<ArtNetDeviceAnswer> SendAsync(IPAddress device, uint paceKey, byte[] packet, string asker, World world, string? stated, CancellationToken cancel)
    {
        if (ArtNetExchange.Refusal(device) is { } why)
            return ArtNetDeviceAnswer.Failed(why);
        string address = device.ToString();
        var session = new AccessWorld(world.SessionAccessId, world.Name);
        var target = AccessTarget.ToHost(AccessScope.ArtNetAddress, address, ArtNetProtocol.Port).In(session);
        var answer = await ScriptWebClient.Shared.Access.AskAsync(target, asker, world.Name, stated, cancel).ConfigureAwait(false);
        if (answer != WebAccessAnswer.Allowed)
        {
            return ArtNetDeviceAnswer.Denied(answer == WebAccessAnswer.Denied
                ? $"Changing {address} was denied"
                : $"Changing {address} was not answered");
        }
        if (!DmxPace.TryTake(paceKey, DmxPace.AddressLane, ArtNetLimits.AddressesPerSecond))
            return ArtNetDeviceAnswer.Failed($"{address} was changed a moment ago");
        if (!Overall.TryTake())
            return ArtNetDeviceAnswer.Failed("Too many devices were changed in the last minute");
        if (!ArtNetExchange.TryEnter())
            return ArtNetDeviceAnswer.Failed("Another request to a device is under way");
        try
        {
            ArtPollReplyPacket? reply = null;
            var outcome = await ArtNetExchange.RunAsync(device, packet, datagram =>
            {
                if (!ArtNetCodec.TryReadOpCode(datagram, out ushort op) || op != ArtNetProtocol.OpPollReply || !ArtNetCodec.TryReadPollReply(datagram, out var read))
                    return false;
                reply = read;
                return true;
            }, ArtNetLimits.AddressAnswerSeconds, cancel).ConfigureAwait(false);
            if (outcome == null)
                return new ArtNetDeviceAnswer(WebOutcome.Response, reply!.ShortName, reply.LongName, string.Empty);
            return ArtNetDeviceAnswer.Failed(outcome.Length == 0 ? $"{address} did not answer: the change may or may not have landed" : outcome);
        }
        finally
        {
            ArtNetExchange.Leave();
        }
    }
}
