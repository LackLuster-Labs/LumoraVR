// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Buffers;
using System.IO;
using Lumora.Core.Networking;
using Lumora.Nexus.Transport;

namespace Lumora.Core.Networking.Sync;

// receivers consume the pooled payload during dispatch or copy it, dispose returns the buffer to the pool
// wire: UserID varint (validated against sender connection), StreamRefID u64, Sequence u16 (caller-managed),
// PayloadLength varint (capped at NetworkLimits.MaxRawFrameBytes), Payload bytes
public class RawFrameMessage : SyncMessage
{
    public override MessageType MessageType => Networking.Sync.MessageType.RawFrame;
    public override bool Reliable => false;

    // the pieces going out to viewers, a viewer's report back to the owner is small and goes as sync - xlinka
    public override bool Media => _payloadLength > 0 && !global::Lumora.Core.Networking.Session.RawFrameRouter.IsToOwner(new ReadOnlySpan<byte>(_payloadBuffer, 0, _payloadLength));

    public ulong UserID { get; set; }

    public RefID StreamRefID { get; set; }

    // caller-managed, never interpreted here
    public ushort Sequence { get; set; }

    private byte[] _payloadBuffer = null!;
    private int _payloadLength;
    private bool _payloadPooled;

    // valid only until Dispose
    public ReadOnlyMemory<byte> Payload => new(_payloadBuffer, 0, _payloadLength);

    public int PayloadLength => _payloadLength;

    public RawFrameMessage(ulong stateVersion, ulong syncTick, IConnection sender = null!)
        : base(stateVersion, syncTick, sender)
    {
    }

    // copies, the caller can reuse the span after this returns
    public void SetPayload(ReadOnlySpan<byte> source)
    {
        if (source.Length > NetworkLimits.MaxRawFrameBytes)
            throw new ArgumentException($"Payload length {source.Length} exceeds cap {NetworkLimits.MaxRawFrameBytes}.", nameof(source));

        ReleasePayload();
        if (source.Length == 0)
        {
            _payloadBuffer = Array.Empty<byte>();
            _payloadLength = 0;
            _payloadPooled = false;
            return;
        }

        _payloadBuffer = new byte[source.Length];
        _payloadLength = source.Length;
        _payloadPooled = false;
        source.CopyTo(_payloadBuffer);
    }

    // straight into the encode thread's stream, a screen cast sends a thousand of these a second
    public override int EncodeInto(MemoryStream output, BinaryWriter writer)
    {
        output.SetLength(0);
        writer.Write((byte)MessageType);
        writer.Write7BitEncoded(SenderStateVersion);
        writer.Write7BitEncoded(SenderSyncTick);
        writer.Write7BitEncoded(UserID);
        writer.Write((ulong)StreamRefID);
        writer.Write(Sequence);
        writer.Write7BitEncoded((ulong)_payloadLength);
        if (_payloadLength > 0)
            writer.Write(_payloadBuffer, 0, _payloadLength);
        writer.Flush();
        return (int)output.Length;
    }

    public override byte[] Encode()
    {
        // upper bound = type(1) + 3xvarint64(10) + RefID(8) + seq(2) + payloadLen varint(10)
        const int HeaderUpperBound = 1 + 10 + 10 + 10 + 8 + 2 + 10;
        int upper = HeaderUpperBound + _payloadLength;
        var buf = new byte[upper];
        using var ms = new MemoryStream(buf, writable: true);
        using var w = new BinaryWriter(ms);

        w.Write((byte)MessageType);
        w.Write7BitEncoded(SenderStateVersion);
        w.Write7BitEncoded(SenderSyncTick);
        w.Write7BitEncoded(UserID);
        w.Write((ulong)StreamRefID);
        w.Write(Sequence);
        w.Write7BitEncoded((ulong)_payloadLength);
        if (_payloadLength > 0)
            w.Write(_payloadBuffer, 0, _payloadLength);

        int written = (int)ms.Position;
        if (written == buf.Length)
            return buf;

        var fitted = new byte[written];
        Buffer.BlockCopy(buf, 0, fitted, 0, written);
        return fitted;
    }

    public static RawFrameMessage Decode(BinaryReader reader)
    {
        var msg = new RawFrameMessage(0, 0)
        {
            UserID = reader.Read7BitEncodedUInt64(),
            StreamRefID = new RefID(reader.ReadUInt64()),
            Sequence = reader.ReadUInt16(),
        };

        var declared = reader.Read7BitEncodedUInt64();
        if (declared > (ulong)NetworkLimits.MaxRawFrameBytes)
            throw new InvalidDataException($"RawFrame payload length {declared} exceeds cap {NetworkLimits.MaxRawFrameBytes}.");

        int n = (int)declared;
        if (n == 0)
        {
            msg._payloadBuffer = Array.Empty<byte>();
            msg._payloadLength = 0;
            msg._payloadPooled = false;
            return msg;
        }

        var rented = ArrayPool<byte>.Shared.Rent(n);
        int read = 0;
        while (read < n)
        {
            int chunk = reader.Read(rented, read, n - read);
            if (chunk <= 0)
            {
                ArrayPool<byte>.Shared.Return(rented);
                throw new EndOfStreamException($"RawFrame: expected {n} payload bytes, got {read}.");
            }
            read += chunk;
        }
        msg._payloadBuffer = rented;
        msg._payloadLength = n;
        msg._payloadPooled = true;
        return msg;
    }

    // clone gets its own non-pooled payload copy
    public RawFrameMessage CloneForRelay()
    {
        var clone = new RawFrameMessage(SenderStateVersion, SenderSyncTick)
        {
            UserID = UserID,
            StreamRefID = StreamRefID,
            Sequence = Sequence,
        };
        if (_payloadLength > 0)
            clone.SetPayload(new ReadOnlySpan<byte>(_payloadBuffer, 0, _payloadLength));
        return clone;
    }

    private void ReleasePayload()
    {
        if (_payloadPooled && _payloadBuffer != null)
            ArrayPool<byte>.Shared.Return(_payloadBuffer);
        _payloadBuffer = null!;
        _payloadLength = 0;
        _payloadPooled = false;
    }

    public override void Dispose()
    {
        base.Dispose();
        ReleasePayload();
    }
}
