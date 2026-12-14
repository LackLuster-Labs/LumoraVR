// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using Lumora.Nexus.Protocol;

namespace Lumora.Core.Networking.Sync;

// batch due stream groups per receiver up to the datagram budget to amortise framing and encryption - xlinka
public sealed class StreamBundle : SyncMessage
{
    // under one datagram once sealed and framed, whatever the path's MTU turned out to be
    public const int MaxBytes = 900;
    public const int MaxBlocks = 256;

    public List<StreamMessage> Blocks { get; } = new();

    public override MessageType MessageType => MessageType.StreamBundle;
    public override bool Reliable => false;

    private StreamBundle()
        : base(0, 0)
    {
    }

    // frame header only, the blocks follow as StreamMessage.WriteBlock wrote them
    public static void WriteHeader(BinaryWriter writer, ulong stateVersion, ulong syncTick, int blockCount)
    {
        writer.Write((byte)MessageType.StreamBundle);
        writer.Write7BitEncoded(stateVersion);
        writer.Write7BitEncoded(syncTick);
        writer.Write7BitEncoded((ulong)blockCount);
    }

    public override byte[] Encode() => throw new NotSupportedException("a bundle is written by the session's relay batch");

    public static StreamBundle Decode(BinaryReader reader)
    {
        var bundle = new StreamBundle();
        ulong count = reader.Read7BitEncodedUInt64();
        if (count > MaxBlocks)
            throw new InvalidDataException($"Stream bundle declared {count} blocks (cap {MaxBlocks}).");
        for (ulong i = 0; i < count; i++)
            bundle.Blocks.Add(StreamMessage.ReadBlock(reader));
        return bundle;
    }
}
