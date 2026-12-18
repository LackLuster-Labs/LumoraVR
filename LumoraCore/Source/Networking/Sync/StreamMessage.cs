// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.IO;
using Lumora.Core.Networking;
using Lumora.Nexus.Transport;

namespace Lumora.Core.Networking.Sync;

public class StreamMessage : SyncMessage
{
    public const float MAX_AGE_SECONDS = 4f;

    private MemoryStream _memoryStream;

    public override MessageType MessageType => IsAsynchronous ? MessageType.AsyncStream : MessageType.Stream;
    public override bool Reliable => false;

    // streams are latency-sensitive, only compress past 200 bytes where the ratio beats the per-frame CPU, tiny
    // tracking frames go raw -xlinka
    public override int CompressionThreshold => 200;

    internal bool RelayedAhead { get; set; }
    internal bool RelayRejected { get; set; }
    internal bool Consumed { get; set; }
    internal int? EntryLength { get; set; }

    // played before the world let the sync thread in, the locked pass only lets it go -xlinka
    internal bool DecodedAhead { get; set; }

    // arrival count of this block among its user's group, 1 up, 0 for one made here
    internal long Order { get; set; }

    public bool IsAsynchronous { get; set; }
    public ulong UserID { get; set; }
    public uint StreamStateVersion { get; set; }
    public double StreamTime { get; set; }
    public ushort StreamGroup { get; set; }

    public bool IsOutdated => SecondsSinceReceived >= MAX_AGE_SECONDS;

    public StreamMessage(ulong stateVersion, ulong syncTick, IConnection sender = null!)
        : base(stateVersion, syncTick, sender)
    {
        _memoryStream = new MemoryStream();
    }

    public MemoryStream GetData()
    {
        _memoryStream.Position = 0;
        return _memoryStream;
    }

    public override byte[] Encode()
    {
        using var output = new MemoryStream();
        using var writer = new BinaryWriter(output);
        WriteFrame(writer, output);
        return output.ToArray();
    }

    public override int EncodeInto(MemoryStream output, BinaryWriter writer)
    {
        output.SetLength(0);
        WriteFrame(writer, output);
        writer.Flush();
        return (int)output.Length;
    }

    private void WriteFrame(BinaryWriter writer, Stream output)
    {
        writer.Write((byte)MessageType);
        writer.Write7BitEncoded(SenderStateVersion);
        writer.Write7BitEncoded(SenderSyncTick);
        writer.Write7BitEncoded(UserID);
        writer.Write7BitEncoded(StreamStateVersion);
        writer.Write(StreamTime);
        writer.Write(StreamGroup);
        writer.Write7BitEncoded((ulong)_memoryStream.Length);

        writer.Flush();
        _memoryStream.Position = 0;
        _memoryStream.CopyTo(output);
    }

    public static StreamMessage Decode(BinaryReader reader)
    {
        var userId = reader.Read7BitEncodedUInt64();
        var streamStateVersion = (uint)reader.Read7BitEncodedUInt64();
        var streamTime = reader.ReadDouble();
        var streamGroup = reader.ReadUInt16();

        // bounded, peer-declared size is capped before allocating
        var data = reader.ReadBoundedBytes7Bit(NetworkLimits.MaxStreamMessageData);

        // readable underneath like a bundles block, the hosts owner check and its relay read the raw bytes
        return new StreamMessage(new MemoryStream(data, 0, data.Length, writable: false, publiclyVisible: true))
        {
            UserID = userId,
            StreamStateVersion = streamStateVersion,
            StreamTime = streamTime,
            StreamGroup = streamGroup,
        };
    }

    // one users group inside a StreamBundle = who, which stream setup, when, which group, the entries
    public void WriteBlock(BinaryWriter writer)
    {
        writer.Write7BitEncoded(UserID);
        writer.Write7BitEncoded(StreamStateVersion);
        writer.Write(StreamTime);
        writer.Write7BitEncoded(StreamGroup);
        int length = (int)_memoryStream.Length;
        writer.Write7BitEncoded((ulong)length);
        writer.Write(_memoryStream.GetBuffer(), 0, length);
    }

    public static StreamMessage ReadBlock(BinaryReader reader)
    {
        var userId = reader.Read7BitEncodedUInt64();
        var streamStateVersion = (uint)reader.Read7BitEncodedUInt64();
        var streamTime = reader.ReadDouble();
        var streamGroup = (ushort)reader.Read7BitEncodedUInt64();
        var data = reader.ReadBoundedBytes7Bit(NetworkLimits.MaxStreamMessageData);
        return new StreamMessage(new MemoryStream(data, 0, data.Length, writable: false, publiclyVisible: true))
        {
            UserID = userId,
            StreamStateVersion = streamStateVersion,
            StreamTime = streamTime,
            StreamGroup = streamGroup,
        };
    }

    // a received message keeps the bytes it came with, skips the empty stream the other ctor makes
    private StreamMessage(MemoryStream data)
        : base(0, 0)
    {
        _memoryStream = data;
    }

    public override void Dispose()
    {
        base.Dispose();
        _memoryStream?.Dispose();
    }
}
