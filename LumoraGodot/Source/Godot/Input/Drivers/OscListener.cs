// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Net;
using System.Text;
using Lumora.Core.Networking.Udp;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Source.Godot.Input.Drivers;

// one OSC port through the games shared UDP port, a graph on the same number gets the same packets and neither blocks
// the other
// the port takes nothing from outside the local network. this machine only unless asked, a headset running its own
// tracker sends over the home network -xlinka
internal sealed class OscListener : IUdpConsumer
{
    public delegate void MessageHandler(string address, ReadOnlySpan<float> values);
    public delegate void SenderHandler(IPAddress sender, string address, ReadOnlySpan<float> values);

    // numbers as floats same as the plain one, text arguments beside them in their own order
    public delegate void TextHandler(string address, ReadOnlySpan<float> values, ReadOnlySpan<string> texts);

    private const int MaxValues = 4;
    private const int MaxTexts = 4;

    private readonly string _name;
    private readonly int _port;
    private readonly MessageHandler? _handler;
    private readonly SenderHandler? _senderHandler;
    private readonly TextHandler? _textHandler;
    private readonly bool _localNetwork;
    private UdpLease? _lease;
    private volatile bool _stopping;
    private bool _toldFirst;
    private bool _toldRefused;

    public OscListener(string name, int port, MessageHandler handler, bool localNetwork = false)
    {
        _name = name;
        _port = port;
        _handler = handler;
        _localNetwork = localNetwork;
    }

    public OscListener(string name, int port, TextHandler handler, bool localNetwork = false)
    {
        _name = name;
        _port = port;
        _textHandler = handler;
        _localNetwork = localNetwork;
    }

    public OscListener(string name, int port, SenderHandler handler, bool localNetwork = false)
    {
        _name = name;
        _port = port;
        _senderHandler = handler;
        _localNetwork = localNetwork;
    }

    // false + reason when the port cant be bound, like another program holding it
    public bool TryStart(out string? error)
    {
        _lease = UdpPorts.Join(_port, this, out error);
        return _lease != null;
    }

    public void Close()
    {
        _stopping = true;
        _lease?.Dispose();
        _lease = null;
    }

    void IUdpConsumer.Received(ReadOnlySpan<byte> datagram, IPAddress from)
    {
        if (_stopping || !Welcome(from))
            return;
        try
        {
            ReadPacket(datagram, from, 0);
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"{_name}: a malformed packet on port {_port} was skipped ({ex.GetType().Name})");
        }
    }

    // first question for a tracker that does nothing is whether anything arrives, so log the first packet. never the
    // address, logs get passed around -xlinka
    private bool Welcome(IPAddress from)
    {
        bool here = IPAddress.IsLoopback(from);
        if (!here && !_localNetwork)
        {
            if (!_toldRefused)
            {
                _toldRefused = true;
                LumoraLogger.Log($"{_name}: ignored a packet on port {_port} from another machine");
            }
            return false;
        }
        if (!_toldFirst)
        {
            _toldFirst = true;
            LumoraLogger.Log($"{_name}: first packet on port {_port}, from {(here ? "this machine" : "the local network")}");
        }
        return true;
    }

    // OSC: bundle = "#bundle", 8 byte time tag, then size-prefixed elements. message = padded address, padded type
    // tag string, big-endian args
    private void ReadPacket(ReadOnlySpan<byte> data, IPAddress sender, int depth)
    {
        if (depth > 16)
            return;
        if (data.Length >= 16 && data[..7].SequenceEqual("#bundle"u8))
        {
            int at = 16;
            while (at + 4 <= data.Length)
            {
                int size = ReadInt(data, at);
                at += 4;
                if (size <= 0 || size > data.Length - at)
                    return;
                ReadPacket(data.Slice(at, size), sender, depth + 1);
                at += size;
            }
            return;
        }
        ReadMessage(data, sender);
    }

    private void ReadMessage(ReadOnlySpan<byte> data, IPAddress sender)
    {
        int at = 0;
        string address = ReadString(data, ref at);
        if (address.Length == 0 || at >= data.Length || data[at] != (byte)',')
            return;
        string tags = ReadString(data, ref at);
        // LeftRightVec carries two xyz directions
        Span<float> values = stackalloc float[address == "/tracking/eye/LeftRightVec" ? 6 : MaxValues];
        int count = 0;
        string[]? texts = null;
        int textCount = 0;
        bool numeric = true;
        int parsed = 0;
        for (int i = 1; i < tags.Length && count < values.Length; i++)
        {
            char tag = tags[i];
            // a numbers only handler steps over text unread so numbers after it still land
            if (tag is 's' or 'S' && at < data.Length)
            {
                numeric = false;
                if (_textHandler != null && textCount < MaxTexts)
                    (texts ??= new string[MaxTexts])[textCount++] = ReadText(data, ref at);
                else
                    SkipString(data, ref at);
            }
            else if (tag == 'f' && at + 4 <= data.Length)
            {
                values[count++] = BitConverter.Int32BitsToSingle(ReadInt(data, at));
                at += 4;
            }
            else if (tag == 'd' && at + 8 <= data.Length)
            {
                long bits = ((long)ReadInt(data, at) << 32) | (uint)ReadInt(data, at + 4);
                values[count++] = (float)BitConverter.Int64BitsToDouble(bits);
                at += 8;
            }
            else if (tag == 'i' && at + 4 <= data.Length)
            {
                values[count++] = ReadInt(data, at);
                at += 4;
            }
            else if (tag == 'T')
                values[count++] = 1f;
            else if (tag == 'F')
                values[count++] = 0f;
            else
                break;
            parsed++;
        }
        if (_senderHandler != null)
        {
            if (numeric && count > 0 && parsed == tags.Length - 1 && at == data.Length)
                _senderHandler(sender, address, values[..count]);
            return;
        }
        if (_textHandler != null)
        {
            if (count > 0 || textCount > 0)
                _textHandler(address, values[..count], texts.AsSpan(0, textCount));
            return;
        }
        if (count == 0)
            return;
        _handler!(address, values[..count]);
    }

    private static int ReadInt(ReadOnlySpan<byte> data, int at)
        => (data[at] << 24) | (data[at + 1] << 16) | (data[at + 2] << 8) | data[at + 3];

    // strings run to their zero terminator, padded so the next field starts on a 4 byte boundary
    private static string ReadString(ReadOnlySpan<byte> data, ref int at) => Read(data, ref at, Encoding.ASCII);

    // argument text is utf8, chat comes in every language
    private static string ReadText(ReadOnlySpan<byte> data, ref int at) => Read(data, ref at, Encoding.UTF8);

    private static void SkipString(ReadOnlySpan<byte> data, ref int at)
    {
        int begin = at;
        while (at < data.Length && data[at] != 0)
            at++;
        at = Math.Min(begin + ((at - begin + 4) & ~3), data.Length);
    }

    private static string Read(ReadOnlySpan<byte> data, ref int at, Encoding encoding)
    {
        int begin = at;
        while (at < data.Length && data[at] != 0)
            at++;
        string text = encoding.GetString(data[begin..at]);
        at = Math.Min(begin + ((at - begin + 4) & ~3), data.Length);
        return text;
    }
}
