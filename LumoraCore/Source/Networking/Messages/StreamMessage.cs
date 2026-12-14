// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.IO;
using Lumora.Core.Networking;
using Lumora.Nexus.Protocol;
using Lumora.Nexus.Transport;

namespace Lumora.Core.Networking.Messages;

public class StreamMessage
{
    public List<StreamEntry> Entries = new();

    public MessageType Type => MessageType.Stream;
    public bool Reliable => false; // streams go unreliable for low latency

    public byte[] Encode()
    {
        using var ms = new MemoryStream();
        using var writer = new BinaryWriter(ms);

        writer.Write((byte)Type);
        writer.Write(Entries.Count);

        foreach (var entry in Entries)
        {
            entry.Encode(writer);
        }

        return ms.ToArray();
    }

    public static StreamMessage Decode(BinaryReader reader)
    {
        var message = new StreamMessage();
        int count = reader.ReadInt32();

        // capped so a malformed message can't walk off the end of the stream or force a giant allocation
        if (count < 0 || count > NetworkLimits.MaxStreamEntriesPerMessage)
            throw new InvalidDataException($"StreamMessage entry count {count} out of bounds (cap {NetworkLimits.MaxStreamEntriesPerMessage}).");

        for (int i = 0; i < count; i++)
        {
            message.Entries.Add(StreamEntry.Decode(reader));
        }

        return message;
    }
}

public struct StreamEntry
{
    public ulong UserID;

    public int StreamID;

    public byte[] Data;

    public void Encode(BinaryWriter writer)
    {
        writer.Write(UserID);
        writer.Write(StreamID);
        writer.Write(Data.Length);
        writer.Write(Data);
    }

    public static StreamEntry Decode(BinaryReader reader)
    {
        return new StreamEntry
        {
            UserID = reader.ReadUInt64(),
            StreamID = reader.ReadInt32(),
            // bounded, entries are high-rate tracking/audio payloads, anything past MaxStreamEntryData is malformed
            // or a bug
            Data = reader.ReadBoundedBytesInt32(NetworkLimits.MaxStreamEntryData)
        };
    }
}
