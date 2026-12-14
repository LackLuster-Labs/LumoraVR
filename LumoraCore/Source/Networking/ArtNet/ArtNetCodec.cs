// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Text;
using Lumora.Core.Networking.Dmx;

namespace Lumora.Core.Networking.ArtNet;

// reject short packets but accept trailing fields from later protocol revisions
// address reprogramming and firmware upload are deliberately unsupported - xlinka
public static class ArtNetCodec
{
    public const int DmxHeaderLength = 18;
    public const int PollLength = 22;
    public const int SyncLength = 14;
    public const int PollReplyLength = 239;
    public const int TimeCodeLength = 19;
    public const int TriggerHeaderLength = 18;
    public const int TriggerDataLength = 512;
    public const int TriggerLength = TriggerHeaderLength + TriggerDataLength;
    public const int CommandHeaderLength = 16;
    public const int DiagHeaderLength = 18;
    public const int NzsHeaderLength = 18;
    public const int AddressLength = 107;

    public const int PortNameLength = 17;
    public const int DeviceLongNameLength = 63;

    public const byte CommandNone = 0x00;
    public const byte CommandMergeLatest = 0x10;
    public const byte CommandMergeHighest = 0x50;

    private const int HeaderLength = 10;
    private const int MinPollLength = 14;
    private const int MinPollReplyLength = 207;

    private const int ShortNameLength = 18;
    private const int LongNameLength = 64;
    private const int NodeReportLength = 64;

    // ArtAddress Port-Address parts, top bit set programs the value, clear leaves it alone
    private const byte Program = 0x80;
    private const byte LeaveAlone = 0x7F;
    private const byte LeavePriority = 0xFF;

    private const byte PollTargeted = 0x20;
    private const byte PollDiagnostics = 0x04;
    private const byte PollDiagnosticsToMe = 0x08;
    private const byte PortOutputsDmx = 0x80;
    private const byte PortInputsDmx = 0x40;
    private const byte OutputRunning = 0x80;
    private const byte OutputMerging = 0x08;
    private const byte OutputMergesLatest = 0x02;
    private const byte StyleVisualiser = 0x06;
    private const byte Status2FullPortAddress = 0x08;
    private const byte OutputBNothingToManage = 0xF0;

    private const string ShortName = "Lumora";
    private const string LongName = "LumoraVR Art-Net receiver";

    private static ReadOnlySpan<byte> Id => "Art-Net\0"u8;

    public static bool TryReadOpCode(ReadOnlySpan<byte> data, out ushort opCode)
    {
        opCode = 0;
        if (data.Length < HeaderLength || !data.Slice(0, Id.Length).SequenceEqual(Id))
            return false;
        opCode = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(8));
        return true;
    }

    private static bool IsVersioned(ReadOnlySpan<byte> data, ushort wanted, int minLength)
        => data.Length >= minLength && TryReadOpCode(data, out ushort opCode) && opCode == wanted
            && ((data[10] << 8) | data[11]) >= ArtNetProtocol.Revision;

    private static byte[] NewPacket(int length, ushort opCode)
    {
        var packet = new byte[length];
        Id.CopyTo(packet);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(8), opCode);
        packet[11] = ArtNetProtocol.Revision;
        return packet;
    }

    // odd lengths read as sent, even is only a SHOULD in the spec. nothing past 512 or the datagram end is read
    public static bool TryReadDmx(ReadOnlySpan<byte> data, out ArtDmxPacket packet)
    {
        packet = default;
        if (!IsVersioned(data, ArtNetProtocol.OpDmx, DmxHeaderLength))
            return false;
        int length = (data[16] << 8) | data[17];
        if (length is < 1 or > DmxRules.ChannelCount || data.Length - DmxHeaderLength < length)
            return false;
        int universe = data[14] | ((data[15] & 0x7F) << 8);
        packet = new ArtDmxPacket(data[12], data[13], universe, data.Slice(DmxHeaderLength, length));
        return true;
    }

    // length always even, 2 to 512, short frames padded with one zero
    public static byte[] WriteDmx(byte sequence, int universe, ReadOnlySpan<byte> channels)
    {
        int count = System.Math.Min(channels.Length, DmxRules.ChannelCount);
        int length = System.Math.Max(2, count + (count & 1));
        var packet = NewPacket(DmxHeaderLength + length, ArtNetProtocol.OpDmx);
        packet[12] = sequence;
        packet[14] = (byte)universe;
        packet[15] = (byte)((universe >> 8) & 0x7F);
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(16), (ushort)length);
        channels.Slice(0, count).CopyTo(packet.AsSpan(DmxHeaderLength));
        return packet;
    }

    public static bool IsSync(ReadOnlySpan<byte> data) => IsVersioned(data, ArtNetProtocol.OpSync, SyncLength);

    // Aux1 and Aux2 stay zero
    public static byte[] WriteSync() => NewPacket(SyncLength, ArtNetProtocol.OpSync);

    // fields missing from a short poll read as zero
    public static bool TryReadPoll(ReadOnlySpan<byte> data, out ArtPollPacket packet)
    {
        packet = default;
        if (!IsVersioned(data, ArtNetProtocol.OpPoll, MinPollLength))
            return false;
        int top = data.Length >= 16 ? (data[14] << 8) | data[15] : 0;
        int bottom = data.Length >= 18 ? (data[16] << 8) | data[17] : 0;
        packet = new ArtPollPacket((data[12] & PollTargeted) != 0, top, bottom);
        return true;
    }

    public static byte[] WritePoll() => WritePoll(diagnostics: false, 0);

    // diagnostics unicast back to the poller, not broadcast. priority is the minimum worth sending
    public static byte[] WritePoll(bool diagnostics, int diagnosticPriority)
    {
        var packet = NewPacket(PollLength, ArtNetProtocol.OpPoll);
        if (diagnostics)
        {
            packet[12] = PollDiagnostics | PollDiagnosticsToMe;
            packet[13] = (byte)diagnosticPriority;
        }
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(20), ArtNetProtocol.OemCode);
        return packet;
    }

    // replies carry no protocol version. one output port cos were a visualiser, one reply per universe, split by bindIndex
    public static byte[] WritePollReply(IPAddress address, int universe, int bindIndex, bool outputting, int reportCounter,
        string? shortName = null, string? longName = null, bool merging = false, bool mergesLatest = false)
    {
        var packet = new byte[PollReplyLength];
        var span = packet.AsSpan();
        Id.CopyTo(span);
        BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(8), ArtNetProtocol.OpPollReply);
        Span<byte> ip = stackalloc byte[4];
        if (!address.TryWriteBytes(ip, out int written) || written != 4)
            ip.Clear();
        ip.CopyTo(span.Slice(10));
        BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(14), ArtNetProtocol.StandardPort);
        span[18] = (byte)((universe >> 8) & 0x7F);
        span[19] = (byte)((universe >> 4) & 0x0F);
        BinaryPrimitives.WriteUInt16BigEndian(span.Slice(20), ArtNetProtocol.OemCode);
        string shown = string.IsNullOrEmpty(shortName) ? ShortName : shortName;
        WriteName(span.Slice(26, ShortNameLength), shown);
        WriteName(span.Slice(44, LongNameLength), string.IsNullOrEmpty(longName) ? LongName : longName);
        string report = "#0001 [" + (reportCounter % 10000).ToString("D4", CultureInfo.InvariantCulture) + "] " + shown;
        WriteName(span.Slice(108, NodeReportLength), report);
        span[173] = 1;
        span[174] = PortOutputsDmx;
        span[182] = (byte)((outputting ? OutputRunning : 0) | (merging ? OutputMerging : 0) | (mergesLatest ? OutputMergesLatest : 0));
        span[190] = (byte)(universe & 0x0F);
        span[200] = StyleVisualiser;
        ip.CopyTo(span.Slice(207));
        span[211] = (byte)bindIndex;
        span[212] = Status2FullPortAddress;
        span[213] = OutputBNothingToManage;
        return packet;
    }

    public static bool TryReadPollReply(ReadOnlySpan<byte> data, out ArtPollReplyPacket packet)
    {
        packet = default!;
        if (data.Length < MinPollReplyLength || !TryReadOpCode(data, out ushort opCode) || opCode != ArtNetProtocol.OpPollReply)
            return false;
        int net = data[18] & 0x7F;
        int subNet = data[19] & 0x0F;
        var universes = new List<int>(4);
        for (int i = 0; i < 4; i++)
        {
            if ((data[174 + i] & PortOutputsDmx) != 0)
                universes.Add((net << 8) | (subNet << 4) | (data[190 + i] & 0x0F));
        }
        byte bindIndex = data.Length > 211 ? data[211] : (byte)0;
        // the count is advisory, a port type or status means a port exists
        int portCount = System.Math.Min((int)data[173], 4);
        for (int i = 3; i >= portCount; i--)
        {
            if (data[174 + i] != 0 || data[178 + i] != 0 || data[182 + i] != 0)
            {
                portCount = i + 1;
                break;
            }
        }
        var ports = new ArtNetPort[portCount];
        for (int i = 0; i < portCount; i++)
        {
            byte type = data[174 + i];
            int goodB = data.Length > 213 + i ? data[213 + i] : 0;
            ports[i] = new ArtNetPort((type & PortOutputsDmx) != 0, (type & PortInputsDmx) != 0, type & 0x3F,
                (net << 8) | (subNet << 4) | (data[190 + i] & 0x0F), (net << 8) | (subNet << 4) | (data[186 + i] & 0x0F),
                data[182 + i], data[178 + i], goodB);
        }
        string report = ReadName(data.Slice(108, NodeReportLength));
        ParseReport(report, out int code, out int counter);
        packet = new ArtPollReplyPacket(ReadName(data.Slice(26, ShortNameLength)), ReadName(data.Slice(44, LongNameLength)),
            bindIndex, universes.ToArray())
        {
            Claimed = $"{data[10]}.{data[11]}.{data[12]}.{data[13]}",
            NodeReport = report,
            ReportCode = code,
            ReportCounter = counter,
            Firmware = (data[16] << 8) | data[17],
            Oem = (data[20] << 8) | data[21],
            EstaManufacturer = (data[25] << 8) | data[24],
            Style = data[200],
            Mac = ReadMac(data.Slice(201, 6)),
            PortCount = portCount,
            RefreshRate = data.Length >= 228 ? (data[226] << 8) | data[227] : 0,
            Status1 = data[23],
            Status2 = data.Length > 212 ? data[212] : 0,
            Status3 = data.Length > 217 ? data[217] : 0,
            Ports = ports,
        };
        return true;
    }

    // format "#xxxx [yyyy] text", hex then decimal, anything else is text only
    private static void ParseReport(string report, out int code, out int counter)
    {
        code = -1;
        counter = -1;
        if (report.Length < 12 || report[0] != '#' || report[5] != ' ' || report[6] != '[' || report[11] != ']')
            return;
        if (int.TryParse(report.AsSpan(1, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int hex)
            && int.TryParse(report.AsSpan(7, 4), NumberStyles.None, CultureInfo.InvariantCulture, out int count))
        {
            code = hex;
            counter = count;
        }
    }

    private static string ReadMac(ReadOnlySpan<byte> field)
    {
        if (field.IndexOfAnyExcept((byte)0) < 0)
            return string.Empty;
        var text = new StringBuilder(17);
        for (int i = 0; i < field.Length; i++)
        {
            if (i > 0)
                text.Append(':');
            text.Append(field[i].ToString("X2", CultureInfo.InvariantCulture));
        }
        return text.ToString();
    }

    // TIME CODE

    public static byte[] WriteTimeCode(in ArtNetTimeCode code)
    {
        var packet = NewPacket(TimeCodeLength, ArtNetProtocol.OpTimeCode);
        packet[13] = (byte)code.Stream;
        packet[14] = (byte)code.Frames;
        packet[15] = (byte)code.Seconds;
        packet[16] = (byte)code.Minutes;
        packet[17] = (byte)code.Hours;
        packet[18] = (byte)code.Type;
        return packet;
    }

    // a time past what its type can count is invalid
    public static bool TryReadTimeCode(ReadOnlySpan<byte> data, out ArtNetTimeCode code)
    {
        code = default;
        if (!IsVersioned(data, ArtNetProtocol.OpTimeCode, TimeCodeLength)
            || !ArtNetTimeCode.IsValid(data[17], data[16], data[15], data[14], data[18]))
            return false;
        code = new ArtNetTimeCode(data[17], data[16], data[15], data[14], data[18], data[13]);
        return true;
    }

    // TRIGGER

    // always the full 512 data bytes per the layout, a shorter list leaves the rest zero
    public static byte[] WriteTrigger(int oem, byte key, byte subKey, ReadOnlySpan<byte> data)
    {
        var packet = NewPacket(TriggerLength, ArtNetProtocol.OpTrigger);
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(14), (ushort)oem);
        packet[16] = key;
        packet[17] = subKey;
        data.Slice(0, System.Math.Min(data.Length, TriggerDataLength)).CopyTo(packet.AsSpan(TriggerHeaderLength));
        return packet;
    }

    // only the minimum length is checked, a packet with no payload still reads
    public static bool TryReadTrigger(ReadOnlySpan<byte> data, out ArtTriggerPacket packet)
    {
        packet = default;
        if (!IsVersioned(data, ArtNetProtocol.OpTrigger, TriggerHeaderLength))
            return false;
        int payload = System.Math.Min(data.Length - TriggerHeaderLength, TriggerDataLength);
        packet = new ArtTriggerPacket((data[14] << 8) | data[15], data[16], data[17], data.Slice(TriggerHeaderLength, payload));
        return true;
    }

    // take it if Oem is ours, or AnyMaker with a protocol-defined key
    public static bool TriggerIsForUs(int oem, int key)
        => oem == ArtNetProtocol.OemCode || (oem == ArtNetProtocol.AnyMaker && key <= ArtNetProtocol.MaxTriggerKey);

    // COMMAND

    // null if the text plus its zero terminator won't fit, or isn't plain ASCII
    public static byte[]? WriteCommand(int estaManufacturer, string text)
    {
        if (text.Length + 1 > ArtNetProtocol.MaxTextLength || !IsPlainAscii(text))
            return null;
        var packet = NewPacket(CommandHeaderLength + text.Length + 1, ArtNetProtocol.OpCommand);
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(12), (ushort)estaManufacturer);
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(14), (ushort)(text.Length + 1));
        Encoding.ASCII.GetBytes(text, packet.AsSpan(CommandHeaderLength));
        return packet;
    }

    public static bool IsPlainAscii(string text)
    {
        foreach (char c in text)
        {
            if (c is < ' ' or >= (char)0x7F)
                return false;
        }
        return true;
    }

    public static bool TryReadCommand(ReadOnlySpan<byte> data, out int estaManufacturer, out string text)
    {
        estaManufacturer = 0;
        text = string.Empty;
        if (!IsVersioned(data, ArtNetProtocol.OpCommand, CommandHeaderLength))
            return false;
        int length = (data[14] << 8) | data[15];
        if (length > ArtNetProtocol.MaxTextLength || data.Length - CommandHeaderLength < length)
            return false;
        estaManufacturer = (data[12] << 8) | data[13];
        text = ReadName(data.Slice(CommandHeaderLength, length));
        return true;
    }

    // DIAGNOSTICS

    public static bool TryReadDiagnostic(ReadOnlySpan<byte> data, out int priority, out int logicalPort, out string text)
    {
        priority = 0;
        logicalPort = 0;
        text = string.Empty;
        if (!IsVersioned(data, ArtNetProtocol.OpDiagData, DiagHeaderLength))
            return false;
        int length = (data[16] << 8) | data[17];
        if (length > ArtNetProtocol.MaxTextLength || data.Length - DiagHeaderLength < length)
            return false;
        priority = data[13];
        logicalPort = data[14];
        text = ReadName(data.Slice(DiagHeaderLength, length));
        return true;
    }

    // ALTERNATE START CODES

    public static bool IsAlternateStartCode(int startCode) => startCode is > 0 and <= 255 && startCode != ArtNetProtocol.StartCodeRdm;

    public static byte[] WriteNzs(byte sequence, byte startCode, int universe, ReadOnlySpan<byte> values)
    {
        int count = System.Math.Clamp(values.Length, 1, DmxRules.ChannelCount);
        var packet = NewPacket(NzsHeaderLength + count, ArtNetProtocol.OpNzs);
        packet[12] = sequence;
        packet[13] = startCode;
        packet[14] = (byte)universe;
        packet[15] = (byte)((universe >> 8) & 0x7F);
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(16), (ushort)count);
        values.Slice(0, System.Math.Min(values.Length, count)).CopyTo(packet.AsSpan(NzsHeaderLength));
        return packet;
    }

    public static bool TryReadNzs(ReadOnlySpan<byte> data, out ArtNzsPacket packet)
    {
        packet = default;
        if (!IsVersioned(data, ArtNetProtocol.OpNzs, NzsHeaderLength) || !IsAlternateStartCode(data[13]))
            return false;
        int length = (data[16] << 8) | data[17];
        if (length is < 1 or > DmxRules.ChannelCount || data.Length - NzsHeaderLength < length)
            return false;
        packet = new ArtNzsPacket(data[12], data[13], data[14] | ((data[15] & 0x7F) << 8), data.Slice(NzsHeaderLength, length));
        return true;
    }

    // REPROGRAMMING
    // only what a world can change, names, universes, merge mode. every other field goes as leave-alone

    public static byte[] WriteAddressNames(int bindIndex, string shortName, string longName)
    {
        var packet = NewAddress(bindIndex, CommandNone);
        WriteName(packet.AsSpan(14, ShortNameLength), shortName);
        WriteName(packet.AsSpan(32, LongNameLength), longName);
        return packet;
    }

    // net and sub-net are per device, so a port's universe sets them for the whole bind
    public static byte[] WriteAddressUniverse(int bindIndex, int port, int universe, bool input)
    {
        var packet = NewAddress(bindIndex, CommandNone);
        packet[12] = (byte)(Program | ((universe >> 8) & 0x7F));
        packet[104] = (byte)(Program | ((universe >> 4) & 0x0F));
        packet[(input ? 96 : 100) + port] = (byte)(Program | (universe & 0x0F));
        return packet;
    }

    public static byte[] WriteAddressMerge(int bindIndex, bool latest)
        => NewAddress(bindIndex, latest ? CommandMergeLatest : CommandMergeHighest);

    private static byte[] NewAddress(int bindIndex, byte command)
    {
        var packet = NewPacket(AddressLength, ArtNetProtocol.OpAddress);
        packet[12] = LeaveAlone;
        packet[13] = (byte)bindIndex;
        packet.AsSpan(96, 8).Fill(LeaveAlone);
        packet[104] = LeaveAlone;
        packet[105] = LeavePriority;
        packet[106] = command;
        return packet;
    }

    private static void WriteName(Span<byte> field, string text)
    {
        int count = System.Math.Min(text.Length, field.Length - 1);
        Encoding.ASCII.GetBytes(text.AsSpan(0, count), field);
    }

    // text ends up in a world, anything but printable ASCII becomes ?
    private static string ReadName(ReadOnlySpan<byte> field)
    {
        int end = field.IndexOf((byte)0);
        if (end < 0)
            end = field.Length;
        Span<char> text = stackalloc char[end];
        for (int i = 0; i < end; i++)
            text[i] = field[i] is >= 0x20 and < 0x7F ? (char)field[i] : '?';
        return text.ToString().Trim();
    }
}
