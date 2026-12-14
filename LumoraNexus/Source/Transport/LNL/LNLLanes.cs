// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Threading;
using LiteNetLib;

namespace Lumora.Nexus.Transport.LNL;

// Use wide windows and choose the least-unacknowledged lane. Bulk lanes require out-of-order chunk support; older peers open only two channels and discard the rest. - xlinka
internal sealed class LNLLanes
{
    // ms of silence before a peer counts as gone. LNL pings every second on its own threads whatever the main thread
    // is doing
    // so 10s of silence is a dead machine or link not a busy frame. 30s left guests stuck in a world whose host had
    // fucked off -xlinka
    public const int SilenceTimeoutMs = 10000;

    // channels per endpoint, foreground, background, then the lanes. LNL caps it at 64
    public const byte Channels = 64;
    // foreground and background, the channels live data rides
    public const byte LiveChannels = 2;
    private const byte FirstLane = LiveChannels;
    private const int LaneCount = (Channels - FirstLane) * 2;
    private const int FragmentHeader = 6;
    // bytes per queued packet when counting a backlog in bytes
    public const int PacketBytes = 1400;

    public static void Configure(NetManager manager)
    {
        // max tick wait in ms. a send or a reliable arrival that needs an ack wakes it at once
        manager.UpdateTime = 15;
        manager.ChannelsCount = Channels;
        manager.WideChannels = FirstLane;
        // datagrams up to 1432 bytes where the path allows, not 1024, so a 64 KB chunk is 47 packets instead of 66
        // a peer of any build answers the probe
        manager.MtuDiscovery = true;
        // lane counts drop on the LNL thread as soon as an ack lands, not at the next poll
        manager.UnsyncedDeliveryEvent = true;
    }

    private readonly int[] _unacked = new int[LaneCount];
    private int _next;

    // picks the lane with the fewest unacked packets and returns this send's packet cost
    // the outbox gives the count back through Release when LNL reports it delivered
    public int Choose(NetPeer peer, int length, out byte channel, out DeliveryMethod method, out int packets)
    {
        int best = 0, least = int.MaxValue;
        for (int i = 0; i < LaneCount; i++)
        {
            int lane = (_next + i) % LaneCount;
            int unacked = Volatile.Read(ref _unacked[lane]);
            if (unacked < least)
            {
                best = lane;
                least = unacked;
                if (unacked == 0)
                    break;
            }
        }
        _next = (best + 1) % LaneCount;

        method = best % 2 == 0 ? DeliveryMethod.ReliableUnordered : DeliveryMethod.ReliableOrdered;
        channel = (byte)(FirstLane + best / 2);
        int perPacket = System.Math.Max(1, peer.GetMaxSinglePacketSize(method) - FragmentHeader);
        packets = length <= perPacket + FragmentHeader ? 1 : (length + perPacket - 1) / perPacket;
        Interlocked.Add(ref _unacked[best], packets);
        return best;
    }

    public void Release(int lane, int packets)
    {
        if (lane >= 0 && lane < LaneCount)
            Interlocked.Add(ref _unacked[lane], -packets);
    }

    // packets LNL keeps in flight on a channel before the rest queues
    public static int WindowPackets(int channel)
        => channel < FirstLane ? NetConstants.WideWindowSize : NetConstants.DefaultWindowSize;

    // reliable packets LNL holds unsent on foreground and background, what the next live message waits behind. bulk lanes excluded
    public static int QueuedLive(NetPeer? peer)
    {
        if (peer == null)
            return 0;
        int queued = 0;
        for (byte channel = 0; channel < FirstLane; channel++)
            queued += peer.GetPacketsCountInReliableQueue(channel, false) + peer.GetPacketsCountInReliableQueue(channel, true);
        return queued;
    }

    // bulk packets LNL holds unsent, across every lane
    public static int QueuedBulk(NetPeer peer)
    {
        int queued = 0;
        for (byte channel = FirstLane; channel < Channels; channel++)
            queued += peer.GetPacketsCountInReliableQueue(channel, false) + peer.GetPacketsCountInReliableQueue(channel, true);
        return queued;
    }

    // reliable packets queued on every channel
    public static int Queued(NetPeer? peer)
    {
        if (peer == null)
            return 0;
        int queued = 0;
        for (byte channel = 0; channel < Channels; channel++)
            queued += peer.GetPacketsCountInReliableQueue(channel, false) + peer.GetPacketsCountInReliableQueue(channel, true);
        return queued;
    }
}
