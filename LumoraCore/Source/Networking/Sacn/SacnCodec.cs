// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Buffers.Binary;
using System.Text;
using Lumora.Core.Networking.Dmx;

namespace Lumora.Core.Networking.Sacn;

// validate every nested PDU length against its containing packet - xlinka
public static class SacnCodec
{
    public const int HeaderLength = 126;
    public const int SyncLength = 49;
    public const int DiscoveryHeaderLength = 120;
    public const int MaxUniversesPerPage = 512;

    private const int RootStart = 16;
    private const int FramingStart = 38;
    private const int DmpStart = 115;
    private const int ValuesStart = 125;
    private const int DiscoveryLayerStart = 112;
    private const int MinDatagram = 22;

    private const uint VectorRootData = 0x00000004;
    private const uint VectorRootExtended = 0x00000008;
    private const uint VectorFramingData = 0x00000002;
    private const uint VectorFramingSync = 0x00000001;
    private const uint VectorFramingDiscovery = 0x00000002;
    private const uint VectorDiscoveryList = 0x00000001;
    private const byte VectorDmpSetProperty = 0x02;
    private const byte AddressAndData = 0xA1;
    private const ushort FlagsMask = 0xF000;
    private const ushort Flags = 0x7000;

    private const byte OptionPreview = 0x80;
    private const byte OptionTerminated = 0x40;
    private const byte OptionForceSync = 0x20;

    public const int SourceNameLength = 64;
    private const string DefaultSourceName = "Lumora";

    private static ReadOnlySpan<byte> Preamble => new byte[] { 0x00, 0x10, 0x00, 0x00 };
    private static ReadOnlySpan<byte> PacketId => "ASC-E1.17\0\0\0"u8;

    // preamble and packet id only, whatever follows
    public static bool IsE131(ReadOnlySpan<byte> data)
        => data.Length >= MinDatagram && data.Slice(0, 4).SequenceEqual(Preamble) && data.Slice(4, PacketId.Length).SequenceEqual(PacketId);

    // sync and discovery, neither carries levels, both optional for a receiver
    public static bool IsExtended(ReadOnlySpan<byte> data)
        => IsE131(data) && BinaryPrimitives.ReadUInt32BigEndian(data.Slice(18)) == VectorRootExtended;

    public static bool TryReadData(ReadOnlySpan<byte> data, out SacnDataPacket packet)
    {
        packet = default;
        if (data.Length < ValuesStart + 1 || !IsE131(data))
            return false;
        if (BinaryPrimitives.ReadUInt32BigEndian(data.Slice(18)) != VectorRootData
            || BinaryPrimitives.ReadUInt32BigEndian(data.Slice(40)) != VectorFramingData
            || data[117] != VectorDmpSetProperty || data[118] != AddressAndData
            || BinaryPrimitives.ReadUInt16BigEndian(data.Slice(119)) != 0
            || BinaryPrimitives.ReadUInt16BigEndian(data.Slice(121)) != 1)
            return false;
        int values = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(123));
        if (values is < 1 or > DmxRules.ChannelCount + 1 || data.Length - ValuesStart < values)
            return false;
        int total = ValuesStart + values;
        if (!LengthIs(data, RootStart, total) || !LengthIs(data, FramingStart, total) || !LengthIs(data, DmpStart, total))
            return false;
        byte priority = data[108];
        int universe = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(113));
        if (priority > SacnProtocol.MaxPriority || !SacnProtocol.IsUniverse(universe))
            return false;
        byte options = data[112];
        int sync = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(109));
        packet = new SacnDataPacket(new Guid(data.Slice(22, 16), bigEndian: true), priority, data[111],
            (options & OptionPreview) != 0, (options & OptionTerminated) != 0, universe, data[ValuesStart],
            data.Slice(ValuesStart + 1, values - 1), data.Slice(44, SourceNameLength), SacnProtocol.IsUniverse(sync) ? sync : 0, (options & OptionForceSync) != 0);
        return true;
    }

    private static bool LengthIs(ReadOnlySpan<byte> data, int start, int total)
    {
        ushort field = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(start));
        return (field & FlagsMask) == Flags && (field & ~FlagsMask) == total - start;
    }

    private static void WriteRoot(Span<byte> span, Guid source, uint vector, int total)
    {
        Preamble.CopyTo(span);
        PacketId.CopyTo(span.Slice(4));
        BinaryPrimitives.WriteUInt16BigEndian(span.Slice(RootStart), (ushort)(Flags | (total - RootStart)));
        BinaryPrimitives.WriteUInt32BigEndian(span.Slice(18), vector);
        source.TryWriteBytes(span.Slice(22, 16), bigEndian: true, out _);
    }

    // blank uses the default. cut at a whole character, room left for the zero
    private static void WriteSourceName(Span<byte> field, string? name)
    {
        string text = string.IsNullOrEmpty(name) ? DefaultSourceName : name;
        var encoder = Encoding.UTF8.GetEncoder();
        encoder.Convert(text.AsSpan(), field.Slice(0, SourceNameLength - 1), flush: true, out _, out _, out _);
    }

    // a sync address always goes with the force flag, so receivers never wait forever on a world that went away
    public static byte[] WriteData(Guid source, byte priority, byte sequence, int universe, ReadOnlySpan<byte> channels, bool terminated,
        string? sourceName = null, bool preview = false, int syncAddress = 0, byte startCode = 0)
    {
        int count = System.Math.Min(channels.Length, DmxRules.ChannelCount);
        int total = HeaderLength + count;
        var packet = new byte[total];
        var span = packet.AsSpan();
        WriteRoot(span, source, VectorRootData, total);
        BinaryPrimitives.WriteUInt16BigEndian(span.Slice(FramingStart), (ushort)(Flags | (total - FramingStart)));
        BinaryPrimitives.WriteUInt32BigEndian(span.Slice(40), VectorFramingData);
        WriteSourceName(span.Slice(44, SourceNameLength), sourceName);
        span[108] = priority;
        BinaryPrimitives.WriteUInt16BigEndian(span.Slice(109), (ushort)syncAddress);
        span[111] = sequence;
        span[112] = (byte)((terminated ? OptionTerminated : 0) | (preview ? OptionPreview : 0) | (syncAddress != 0 ? OptionForceSync : 0));
        BinaryPrimitives.WriteUInt16BigEndian(span.Slice(113), (ushort)universe);
        BinaryPrimitives.WriteUInt16BigEndian(span.Slice(DmpStart), (ushort)(Flags | (total - DmpStart)));
        span[117] = VectorDmpSetProperty;
        span[118] = AddressAndData;
        BinaryPrimitives.WriteUInt16BigEndian(span.Slice(121), 1);
        BinaryPrimitives.WriteUInt16BigEndian(span.Slice(123), (ushort)(count + 1));
        span[ValuesStart] = startCode;
        channels.Slice(0, count).CopyTo(span.Slice(HeaderLength));
        return packet;
    }

    public static byte[] WriteSync(Guid source, byte sequence, int syncAddress)
    {
        var packet = new byte[SyncLength];
        var span = packet.AsSpan();
        WriteRoot(span, source, VectorRootExtended, SyncLength);
        BinaryPrimitives.WriteUInt16BigEndian(span.Slice(FramingStart), (ushort)(Flags | (SyncLength - FramingStart)));
        BinaryPrimitives.WriteUInt32BigEndian(span.Slice(40), VectorFramingSync);
        span[44] = sequence;
        BinaryPrimitives.WriteUInt16BigEndian(span.Slice(45), (ushort)syncAddress);
        return packet;
    }

    // zero and out of range are ignored, the standard's rule for zero and the only sane one past it
    public static bool TryReadSync(ReadOnlySpan<byte> data, out int syncAddress)
    {
        syncAddress = 0;
        if (data.Length < SyncLength || !IsExtended(data) || BinaryPrimitives.ReadUInt32BigEndian(data.Slice(40)) != VectorFramingSync
            || !LengthIs(data, RootStart, SyncLength) || !LengthIs(data, FramingStart, SyncLength))
            return false;
        int address = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(45));
        if (!SacnProtocol.IsUniverse(address))
            return false;
        syncAddress = address;
        return true;
    }

    // one page, universes sorted, up to 512, the caller pages them
    public static byte[] WriteDiscovery(Guid source, string? sourceName, byte page, byte lastPage, ReadOnlySpan<int> universes)
    {
        int count = System.Math.Min(universes.Length, MaxUniversesPerPage);
        int total = DiscoveryHeaderLength + count * 2;
        var packet = new byte[total];
        var span = packet.AsSpan();
        WriteRoot(span, source, VectorRootExtended, total);
        BinaryPrimitives.WriteUInt16BigEndian(span.Slice(FramingStart), (ushort)(Flags | (total - FramingStart)));
        BinaryPrimitives.WriteUInt32BigEndian(span.Slice(40), VectorFramingDiscovery);
        WriteSourceName(span.Slice(44, SourceNameLength), sourceName);
        BinaryPrimitives.WriteUInt16BigEndian(span.Slice(DiscoveryLayerStart), (ushort)(Flags | (total - DiscoveryLayerStart)));
        BinaryPrimitives.WriteUInt32BigEndian(span.Slice(114), VectorDiscoveryList);
        span[118] = page;
        span[119] = lastPage;
        for (int i = 0; i < count; i++)
            BinaryPrimitives.WriteUInt16BigEndian(span.Slice(DiscoveryHeaderLength + i * 2), (ushort)universes[i]);
        return packet;
    }

    public static bool TryReadDiscovery(ReadOnlySpan<byte> data, out SacnDiscoveryPacket packet)
    {
        packet = default;
        if (data.Length < DiscoveryHeaderLength || !IsExtended(data) || BinaryPrimitives.ReadUInt32BigEndian(data.Slice(40)) != VectorFramingDiscovery
            || BinaryPrimitives.ReadUInt32BigEndian(data.Slice(114)) != VectorDiscoveryList)
            return false;
        int declared = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(RootStart)) & ~FlagsMask;
        int total = RootStart + declared;
        int listBytes = total - DiscoveryHeaderLength;
        if (total > data.Length || listBytes < 0 || listBytes % 2 != 0 || listBytes / 2 > MaxUniversesPerPage
            || !LengthIs(data, FramingStart, total) || !LengthIs(data, DiscoveryLayerStart, total))
            return false;
        packet = new SacnDiscoveryPacket(new Guid(data.Slice(22, 16), bigEndian: true), data.Slice(44, SourceNameLength), data[118], data[119], data.Slice(DiscoveryHeaderLength, listBytes));
        return true;
    }

    public static int UniverseAt(ReadOnlySpan<byte> list, int index) => BinaryPrimitives.ReadUInt16BigEndian(list.Slice(index * 2));

    // untrusted device text. stops at the zero, control chars and bad bytes are dropped
    public static string ReadName(ReadOnlySpan<byte> field)
    {
        int end = field.IndexOf((byte)0);
        if (end < 0)
            end = field.Length;
        var text = Encoding.UTF8.GetString(field.Slice(0, end));
        var builder = new StringBuilder(text.Length);
        foreach (char c in text)
            builder.Append(char.IsControl(c) || c == '�' ? '?' : c);
        return builder.ToString().Trim();
    }

    // only decodes when the bytes changed, a flood from one source allocates no text
    internal static void ReadSourceName(ReadOnlySpan<byte> field, DmxSourceTable.Source source)
    {
        if (field.SequenceEqual(source.NameBytes))
            return;
        field.CopyTo(source.NameBytes);
        source.Name = ReadName(field);
    }
}
