// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Buffers.Binary;
using System.Net;
using System.Runtime.CompilerServices;
using System.Threading;
using LiteNetLib.Layers;

namespace Lumora.Nexus.Transport.LNL;

// LNL counts pending packets as loss too so that number is shit for counting resends - xlinka
// count sequences at or behind the channels newest sent sequence, read datagrams but dont change them - xlinka
internal sealed class LNLSendTally : PacketLayerBase
{
    public sealed class Counts
    {
        private readonly object _gate = new();
        private readonly int[] _newest = new int[256];
        private long _sent;
        private long _resent;

        public Counts() => Array.Fill(_newest, -1);

        public long Sent => Interlocked.Read(ref _sent);

        public long Resent => Interlocked.Read(ref _resent);

        internal void Note(ReadOnlySpan<byte> packet)
        {
            int property = packet[0] & 0x1F;
            if ((property != Channeled && property != ReliableMerged) || packet.Length < 4)
                return;
            byte channel = packet[3];
            // sequenced channels number packets too but never resend
            if (channel % 4 == SequencedMethod)
                return;
            int sequence = BinaryPrimitives.ReadUInt16LittleEndian(packet.Slice(1));
            lock (_gate)
            {
                Interlocked.Increment(ref _sent);
                int newest = _newest[channel];
                if (newest >= 0 && Relative(sequence, newest) <= 0)
                    Interlocked.Increment(ref _resent);
                else
                    _newest[channel] = sequence;
            }
        }

        private static int Relative(int number, int expected)
            => (number - expected + MaxSequence + MaxSequence / 2) % MaxSequence - MaxSequence / 2;
    }

    // LNL packet kinds. channel id = channel number * 4 + delivery method
    private const int Channeled = 1;
    private const int ReliableMerged = 2;
    private const int Merged = 13;
    private const int SequencedMethod = 1;
    private const int MaxSequence = 32768;

    public static readonly LNLSendTally Layer = new();

    private static readonly ConditionalWeakTable<IPEndPoint, Counts> _peers = new();

    private LNLSendTally() : base(0)
    {
    }

    // LNL peers are the endpoints it sends to, so counts are keyed by the endpoint
    public static Counts For(IPEndPoint peer) => _peers.GetValue(peer, static _ => new Counts());

    public override void ProcessInboundPacket(ref IPEndPoint endPoint, ref byte[] data, ref int length)
    {
    }

    public override void ProcessOutBoundPacket(ref IPEndPoint endPoint, ref byte[] data, ref int offset, ref int length)
    {
        if (endPoint == null || length < 4 || !_peers.TryGetValue(endPoint, out var counts))
            return;
        var datagram = data.AsSpan(offset, length);
        if ((datagram[0] & 0x1F) != Merged)
        {
            counts.Note(datagram);
            return;
        }
        // merged datagram = several packets each prefixed by its length
        int at = 1;
        while (at + 2 <= datagram.Length)
        {
            int size = BinaryPrimitives.ReadUInt16LittleEndian(datagram.Slice(at));
            at += 2;
            if (size == 0 || at + size > datagram.Length)
                return;
            counts.Note(datagram.Slice(at, size));
            at += size;
        }
    }
}
