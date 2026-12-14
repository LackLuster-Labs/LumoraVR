// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Threading.Tasks;
using Lumora.Core.Components.Network;
using Lumora.Core.Networking.ArtNet;
using Lumora.Core.Networking.Dmx;
using Lumora.Core.Networking.Web;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// presses keys on the device, more than setting levels, so it needs its own approval per device
// unicast only, a broadcast hits every device on the network and one approval covers one
[Node("Network/Art-Net/Send Trigger", Capability.Web, Description = "Sends a trigger to the sender's device. With maker 65535, key 0 is a key press, 1 a macro, 2 a soft key, 3 a show, sub key says which. Any other maker's meanings are that maker's. Its own yes. 10 a second at most.",
    Keywords = "artnet, dmx, light, lighting, trigger, macro, key, show, soft key, oem")]
[Answers("sent", "failed", "denied")]
public sealed class SendArtNetTrigger : AwaitNode<ArtNetSent>
{
    public static void Start(AwaitTicket<ArtNetSent> ticket, ArtNetSender? sender, int key, int subKey, int maker = ArtNetProtocol.AnyMaker, ScriptList<int>? data = null)
    {
        if (sender == null)
        {
            ticket.Answer("failed", new ArtNetSent("No Art-Net sender"));
            return;
        }
        sender.SendTriggerAsync(maker, key, subKey, Bytes(data), ticket.Cancelled).ContinueWith(done =>
        {
            if (ticket.Cancelled.IsCancellationRequested)
            {
                ticket.Abandon();
                return;
            }
            var result = done.IsCompletedSuccessfully ? done.Result : ArtNetSendAnswer.Failed("The packet could not be sent");
            string exit = result.Outcome switch
            {
                WebOutcome.Response => "sent",
                WebOutcome.Denied => "denied",
                _ => "failed",
            };
            ticket.Answer(exit, new ArtNetSent(result.Error));
        }, TaskScheduler.Default);
    }

    private static byte[] Bytes(ScriptList<int>? data)
    {
        if (data == null)
            return System.Array.Empty<byte>();
        int count = System.Math.Min(data.Count, ArtNetCodec.TriggerDataLength);
        var bytes = new byte[count];
        for (int i = 0; i < count; i++)
            bytes[i] = DmxMapping.ToByte(data.Items[i]);
        return bytes;
    }
}
