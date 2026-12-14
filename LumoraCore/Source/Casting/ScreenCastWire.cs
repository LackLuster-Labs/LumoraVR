// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Buffers.Binary;
using Lumora.Core.Networking.Session;

namespace Lumora.Core.Casting;

// keep the fully framed and encrypted piece under 1024 bytes or transport switches to reliable delivery - xlinka
public static class ScreenCastWire
{
    public const byte Media = 0x01;
    public const byte Feedback = RawFrameRouter.ToOwner | 0x01;

    public const int MediaHeader = 14;
    public const int PieceBytes = 900;
    public const int MaxPayload = MediaHeader + PieceBytes;

    // a 1080p keyframe at the top bitrate is about 200 pieces, past this the frame is junk or hostile
    public const int MaxPieces = 512;

    public const byte FlagKeyframe = 1;
    public const byte FlagRefresh = 2;

    public const int FeedbackBytes = 16;
    public const byte AskKeyframe = 1;
    // the viewer's world is still loading in, its link is busy with that. a sharer without it reads only the ask bit
    public const byte ViewerLoading = 2;

    public readonly struct Piece
    {
        public readonly uint Frame;
        public readonly int Index;
        public readonly int Count;
        public readonly byte Flags;
        public readonly uint SenderMs;

        public Piece(uint frame, int index, int count, byte flags, uint senderMs)
        {
            Frame = frame;
            Index = index;
            Count = count;
            Flags = flags;
            SenderMs = senderMs;
        }

        public bool Keyframe => (Flags & FlagKeyframe) != 0;
    }

    public static void WritePiece(Span<byte> into, in Piece piece)
    {
        into[0] = Media;
        BinaryPrimitives.WriteUInt32LittleEndian(into.Slice(1), piece.Frame);
        BinaryPrimitives.WriteUInt16LittleEndian(into.Slice(5), (ushort)piece.Index);
        BinaryPrimitives.WriteUInt16LittleEndian(into.Slice(7), (ushort)piece.Count);
        into[9] = piece.Flags;
        BinaryPrimitives.WriteUInt32LittleEndian(into.Slice(10), piece.SenderMs);
    }

    public static bool TryReadPiece(ReadOnlySpan<byte> payload, out Piece piece, out ReadOnlySpan<byte> data)
    {
        piece = default;
        data = default;
        if (payload.Length <= MediaHeader || payload.Length > MaxPayload || payload[0] != Media)
            return false;
        int index = BinaryPrimitives.ReadUInt16LittleEndian(payload.Slice(5));
        int count = BinaryPrimitives.ReadUInt16LittleEndian(payload.Slice(7));
        if (count <= 0 || count > MaxPieces || index >= count)
            return false;
        piece = new Piece(BinaryPrimitives.ReadUInt32LittleEndian(payload.Slice(1)), index, count, payload[9],
            BinaryPrimitives.ReadUInt32LittleEndian(payload.Slice(10)));
        data = payload.Slice(MediaHeader);
        return true;
    }

    // a parity piece rebuilds lost pieces of its frame, see ScreenCastParity. a kind of its own so a build without
    // the repair skips it at the first byte, and a sequence of its own so that build never counts it as a gap in
    // the media pieces -xlinka
    public const byte Parity = 0x02;
    public const int ParityHeader = 20;
    public const int MaxParityPayload = ParityHeader + PieceBytes;

    public readonly struct ParityPiece
    {
        public readonly uint Frame;
        public readonly int Count;
        public readonly byte Flags;
        public readonly uint SenderMs;
        // the whole encoded frame in bytes, the last piece's length comes from it when that piece is rebuilt
        public readonly int Length;
        public readonly int Blocks;
        public readonly int Block;
        public readonly int Row;
        public readonly int Rows;

        public ParityPiece(uint frame, int count, byte flags, uint senderMs, int length, int blocks, int block, int row, int rows)
        {
            Frame = frame;
            Count = count;
            Flags = flags;
            SenderMs = senderMs;
            Length = length;
            Blocks = blocks;
            Block = block;
            Row = row;
            Rows = rows;
        }
    }

    public static void WriteParity(Span<byte> into, in ParityPiece piece)
    {
        into[0] = Parity;
        BinaryPrimitives.WriteUInt32LittleEndian(into.Slice(1), piece.Frame);
        BinaryPrimitives.WriteUInt16LittleEndian(into.Slice(5), (ushort)piece.Count);
        into[7] = piece.Flags;
        BinaryPrimitives.WriteUInt32LittleEndian(into.Slice(8), piece.SenderMs);
        BinaryPrimitives.WriteUInt32LittleEndian(into.Slice(12), (uint)piece.Length);
        into[16] = (byte)piece.Blocks;
        into[17] = (byte)piece.Block;
        into[18] = (byte)piece.Row;
        into[19] = (byte)piece.Rows;
    }

    public static bool TryReadParity(ReadOnlySpan<byte> payload, out ParityPiece piece, out ReadOnlySpan<byte> data)
    {
        piece = default;
        data = default;
        if (payload.Length != MaxParityPayload || payload[0] != Parity)
            return false;
        int count = BinaryPrimitives.ReadUInt16LittleEndian(payload.Slice(5));
        uint length = BinaryPrimitives.ReadUInt32LittleEndian(payload.Slice(12));
        int blocks = payload[16], block = payload[17], row = payload[18], rows = payload[19];
        if (count <= 0 || count > MaxPieces || blocks != ScreenCastParity.Blocks(count) || block >= blocks
            || rows <= 0 || rows > ScreenCastParity.MaxRows || row >= rows
            || length <= (uint)(count - 1) * PieceBytes || length > (uint)count * PieceBytes)
            return false;
        piece = new ParityPiece(BinaryPrimitives.ReadUInt32LittleEndian(payload.Slice(1)), count, payload[7],
            BinaryPrimitives.ReadUInt32LittleEndian(payload.Slice(8)), (int)length, blocks, block, row, rows);
        data = payload.Slice(ParityHeader);
        return true;
    }

    public readonly struct Report
    {
        public readonly byte Flags;
        public readonly int Received;
        public readonly int Lost;
        public readonly int Shown;
        public readonly int Dropped;
        public readonly uint Newest;
        // ms the frames took over the quickest one lately, a queue building somewhere on the path. the median of the
        // window from a repairing viewer, so jitter alone never reads as a queue
        public readonly int Rise;

        public Report(byte flags, int received, int lost, int shown, int dropped, uint newest, int rise)
        {
            Flags = flags;
            Received = received;
            Lost = lost;
            Shown = shown;
            Dropped = dropped;
            Newest = newest;
            Rise = rise;
        }

        public bool WantsKeyframe => (Flags & AskKeyframe) != 0;

        public bool Loading => (Flags & ViewerLoading) != 0;
    }

    public static void WriteReport(Span<byte> into, in Report report)
    {
        into[0] = Feedback;
        into[1] = report.Flags;
        BinaryPrimitives.WriteUInt16LittleEndian(into.Slice(2), Clamp16(report.Received));
        BinaryPrimitives.WriteUInt16LittleEndian(into.Slice(4), Clamp16(report.Lost));
        BinaryPrimitives.WriteUInt16LittleEndian(into.Slice(6), Clamp16(report.Shown));
        BinaryPrimitives.WriteUInt16LittleEndian(into.Slice(8), Clamp16(report.Dropped));
        BinaryPrimitives.WriteUInt32LittleEndian(into.Slice(10), report.Newest);
        BinaryPrimitives.WriteUInt16LittleEndian(into.Slice(14), Clamp16(report.Rise));
    }

    public static bool TryReadReport(ReadOnlySpan<byte> payload, out Report report)
    {
        report = default;
        if (payload.Length != FeedbackBytes || payload[0] != Feedback)
            return false;
        report = new Report(payload[1],
            BinaryPrimitives.ReadUInt16LittleEndian(payload.Slice(2)),
            BinaryPrimitives.ReadUInt16LittleEndian(payload.Slice(4)),
            BinaryPrimitives.ReadUInt16LittleEndian(payload.Slice(6)),
            BinaryPrimitives.ReadUInt16LittleEndian(payload.Slice(8)),
            BinaryPrimitives.ReadUInt32LittleEndian(payload.Slice(10)),
            BinaryPrimitives.ReadUInt16LittleEndian(payload.Slice(14)));
        return true;
    }

    private static ushort Clamp16(int value) => (ushort)System.Math.Clamp(value, 0, ushort.MaxValue);

    // ms on a monotonic clock, wraps after 49 days, only ever compared as a difference
    public static uint NowMs() => (uint)(System.Diagnostics.Stopwatch.GetTimestamp() * 1000 / System.Diagnostics.Stopwatch.Frequency);
}
