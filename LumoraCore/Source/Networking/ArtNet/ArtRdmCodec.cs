// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace Lumora.Core.Networking.ArtNet;

// RDM is GET-only with no SET encoding path - xlinka
public static class ArtRdmCodec
{
    public const int TodRequestLength = 56;
    public const int TodDataHeaderLength = 28;
    public const int RdmHeaderLength = 24;
    public const int UidLength = 6;
    public const int MaxLabelLength = 32;

    public const int ParameterDeviceModel = 0x0080;
    public const int ParameterManufacturer = 0x0081;
    public const int ParameterDeviceLabel = 0x0082;

    public const byte ResponseAck = 0x00;
    public const byte ResponseAckTimer = 0x01;
    public const byte ResponseNack = 0x02;
    public const byte ResponseOverflow = 0x03;

    private const byte RdmVersion = 0x01;
    private const byte TodNak = 0xFF;
    private const byte SubStartCode = 0x01;
    private const byte CommandClassGet = 0x20;
    private const byte CommandClassGetResponse = 0x21;

    // RDM message without its start code cos ArtRdm drops it, byte 0 is the sub start code
    private const int MessageHeaderLength = 23;
    private const int MaxParameterData = 231;

    // manufacturer id reserved for prototypes, so we never claim a registered maker's id
    private const long ControllerManufacturer = 0x7FF0;

    private static ReadOnlySpan<byte> Id => "Art-Net\0"u8;

    public static long NewControllerUid() => (ControllerManufacturer << 32) | (uint)Random.Shared.Next();

    public static string UidText(long uid)
        => $"{(uid >> 32) & 0xFFFF:X4}:{uid & 0xFFFFFFFF:X8}";

    public static bool TryParseUid(string? text, out long uid)
    {
        uid = 0;
        if (text is not { Length: 13 } || text[4] != ':')
            return false;
        if (!uint.TryParse(text.AsSpan(0, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint maker)
            || !uint.TryParse(text.AsSpan(5), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint device))
            return false;
        uid = ((long)maker << 32) | device;
        return true;
    }

    private static long ReadUid(ReadOnlySpan<byte> field)
        => ((long)((field[0] << 8) | field[1]) << 32) | BinaryPrimitives.ReadUInt32BigEndian(field.Slice(2));

    public static long UidAt(ReadOnlySpan<byte> uids, int index) => ReadUid(uids.Slice(index * UidLength, UidLength));

    private static void WriteUid(Span<byte> field, long uid)
    {
        field[0] = (byte)(uid >> 40);
        field[1] = (byte)(uid >> 32);
        BinaryPrimitives.WriteUInt32BigEndian(field.Slice(2), (uint)uid);
    }

    // requests the ports whole table on this universe, never forces discovery, the protocol forbids it
    public static byte[] WriteTodRequest(int universe)
    {
        var packet = new byte[TodRequestLength];
        Id.CopyTo(packet);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(8), ArtNetProtocol.OpTodRequest);
        packet[11] = ArtNetProtocol.Revision;
        packet[21] = (byte)((universe >> 8) & 0x7F);
        packet[23] = 1;
        packet[24] = (byte)universe;
        return packet;
    }

    public static bool TryReadTod(ReadOnlySpan<byte> data, out ArtTodPacket packet)
    {
        packet = default;
        if (data.Length < TodDataHeaderLength || !ArtNetCodec.TryReadOpCode(data, out ushort opCode) || opCode != ArtNetProtocol.OpTodData
            || ((data[10] << 8) | data[11]) < ArtNetProtocol.Revision)
            return false;
        int count = data[27];
        if (data.Length - TodDataHeaderLength < count * UidLength)
            return false;
        packet = new ArtTodPacket(((data[21] & 0x7F) << 8) | data[23], data[22] == TodNak, (data[24] << 8) | data[25], data[26],
            data.Slice(TodDataHeaderLength, count * UidLength));
        return true;
    }

    // ArtRdm with one GET, no parameter data
    public static byte[] WriteRdmGet(int universe, long destination, long source, byte transaction, int parameter)
    {
        var packet = new byte[RdmHeaderLength + MessageHeaderLength + 2];
        Id.CopyTo(packet);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(8), ArtNetProtocol.OpRdm);
        packet[11] = ArtNetProtocol.Revision;
        packet[12] = RdmVersion;
        packet[21] = (byte)((universe >> 8) & 0x7F);
        packet[23] = (byte)universe;
        var message = packet.AsSpan(RdmHeaderLength);
        message[0] = SubStartCode;
        // length counts from the missing start code to the last byte before the checksum
        message[1] = (byte)(MessageHeaderLength + 1);
        WriteUid(message.Slice(2), destination);
        WriteUid(message.Slice(8), source);
        message[14] = transaction;
        // port id, controller side, from 1
        message[15] = 1;
        message[19] = CommandClassGet;
        BinaryPrimitives.WriteUInt16BigEndian(message.Slice(20), (ushort)parameter);
        BinaryPrimitives.WriteUInt16BigEndian(message.Slice(MessageHeaderLength), Checksum(message.Slice(0, MessageHeaderLength)));
        return packet;
    }

    // additive sum from the start code on, the start code isn't in the buffer so it's seeded in
    private static ushort Checksum(ReadOnlySpan<byte> message)
    {
        int sum = ArtNetProtocol.StartCodeRdm;
        foreach (byte part in message)
            sum += part;
        return (ushort)sum;
    }

    public static bool TryReadRdmResponse(ReadOnlySpan<byte> data, out RdmResponse response)
    {
        response = default;
        if (data.Length < RdmHeaderLength + MessageHeaderLength + 2 || !ArtNetCodec.TryReadOpCode(data, out ushort opCode) || opCode != ArtNetProtocol.OpRdm
            || ((data[10] << 8) | data[11]) < ArtNetProtocol.Revision)
            return false;
        var message = data.Slice(RdmHeaderLength);
        int dataLength = message[22];
        if (message[0] != SubStartCode || message[19] != CommandClassGetResponse || dataLength > MaxParameterData
            || message.Length < MessageHeaderLength + dataLength + 2 || message[1] != MessageHeaderLength + 1 + dataLength)
            return false;
        int end = MessageHeaderLength + dataLength;
        if (BinaryPrimitives.ReadUInt16BigEndian(message.Slice(end)) != Checksum(message.Slice(0, end)))
            return false;
        response = new RdmResponse(ReadUid(message.Slice(2)), ReadUid(message.Slice(8)), message[14], message[15],
            BinaryPrimitives.ReadUInt16BigEndian(message.Slice(20)), message.Slice(MessageHeaderLength, dataLength));
        return true;
    }

    // untrusted fixture text, printable ASCII, bounded
    public static string ReadLabel(ReadOnlySpan<byte> field)
    {
        int end = field.IndexOf((byte)0);
        if (end < 0)
            end = field.Length;
        end = System.Math.Min(end, MaxLabelLength);
        var text = new StringBuilder(end);
        foreach (byte part in field.Slice(0, end))
            text.Append(part is >= 0x20 and < 0x7F ? (char)part : '?');
        return text.ToString().Trim();
    }
}
