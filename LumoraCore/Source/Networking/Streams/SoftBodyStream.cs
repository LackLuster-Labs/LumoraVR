// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Networking.Streams;

// share one user stream for all simulated soft bodies, one opaque session-clock-stamped frame per body per send
// only bodies with queued data send, so resting bodies add no traffic - xlinka
public class SoftBodyStream : Stream
{
    public const string StreamName = "SoftBodies";
    public const string GroupName = "SoftBodies";

    public readonly struct Frame
    {
        public readonly double Time;
        public readonly byte[] Data;
        public readonly int Length;

        public Frame(double time, byte[] data, int length)
        {
            Time = time;
            Data = data;
            Length = length;
        }
    }

    public override uint Period => 0u;

    public override uint Phase => 0u;

    public override bool HasValidData => true;

    // OWNER SIDE

    private readonly MemoryStream _out = new();
    private BinaryWriter? _outWriter;
    private int _outCount;
    private double _outBase = double.NaN;

    // bytes sent since the stream began, for the inspector
    public long SentBytes { get; private set; }

    public long SentSends { get; private set; }

    public void Put(ulong body, double time, byte[] data, int length)
    {
        if (!IsLocal || length <= 0 || length > MaxFrameBytes)
            return;
        _outWriter ??= new BinaryWriter(_out);
        if (_outCount == 0)
            _outBase = time;
        _outWriter.Write7BitEncodedInt64((long)body);
        // tenths of a millisecond after the first frame of this send
        double offset = (time - _outBase) * 10000.0;
        _outWriter.Write((ushort)System.Math.Clamp(offset, 0.0, ushort.MaxValue));
        _outWriter.Write7BitEncodedInt(length);
        _outWriter.Write(data, 0, length);
        _outCount++;
    }

    public override bool IsExplicitUpdatePoint(ulong timePoint) => _outCount > 0;

    public override void Encode(BinaryWriter writer)
    {
        int length = (int)_out.Length;
        writer.Write(_outBase);
        writer.Write7BitEncodedInt(_outCount);
        writer.Write7BitEncodedInt(length);
        if (length > 0)
            writer.Write(_out.GetBuffer(), 0, length);
        SentBytes += length + 12;
        SentSends++;
        _out.SetLength(0);
        _out.Position = 0;
        _outCount = 0;
    }

    // RECEIVER SIDE
    // sync thread under the data model lock like every decode, bodies take on the world thread under the same lock

    private const int MaxFrameBytes = 64 * 1024;
    private const int MostHeld = 32;

    private readonly Dictionary<ulong, List<Frame>> _inbox = new();
    private readonly Stack<byte[]> _spare = new();

    public long ReceivedBytes { get; private set; }

    public override void Decode(BinaryReader reader, StreamMessage message)
    {
        double baseTime = reader.ReadDouble();
        int count = reader.Read7BitEncodedInt();
        int length = reader.Read7BitEncodedInt();
        if (count < 0 || length < 0 || length > MaxFrameBytes * 16)
            return;
        var block = reader.ReadBytes(length);
        ReceivedBytes += length + 12;
        using var data = new MemoryStream(block, writable: false);
        using var frames = new BinaryReader(data);
        for (int i = 0; i < count && data.Position < data.Length; i++)
        {
            ulong body = (ulong)frames.Read7BitEncodedInt64();
            double time = baseTime + frames.ReadUInt16() / 10000.0;
            int size = frames.Read7BitEncodedInt();
            if (size <= 0 || size > MaxFrameBytes || data.Position + size > data.Length)
                return;
            var bytes = Take(size);
            frames.Read(bytes, 0, size);
            if (!_inbox.TryGetValue(body, out var list))
                _inbox[body] = list = new List<Frame>();
            if (list.Count >= MostHeld)
            {
                GiveBack(list[0].Data);
                list.RemoveAt(0);
            }
            list.Add(new Frame(time, bytes, size));
        }
    }

    // frames for one body since its last take, oldest first. return each frame once read
    public bool TakeFrames(ulong body, List<Frame> into)
    {
        if (!_inbox.TryGetValue(body, out var list) || list.Count == 0)
            return false;
        into.AddRange(list);
        list.Clear();
        return true;
    }

    // drops queued frames for a body that's gone or no longer follows this user
    public void Forget(ulong body)
    {
        if (!_inbox.TryGetValue(body, out var list))
            return;
        foreach (var frame in list)
            GiveBack(frame.Data);
        _inbox.Remove(body);
    }

    public void GiveBack(byte[] data)
    {
        if (data != null && _spare.Count < 64)
            _spare.Push(data);
    }

    private byte[] Take(int size)
    {
        while (_spare.Count > 0)
        {
            var spare = _spare.Pop();
            if (spare.Length >= size)
                return spare;
        }
        return new byte[System.Math.Max(size, 64)];
    }

    public override void Dispose()
    {
        _inbox.Clear();
        _spare.Clear();
        _outWriter?.Dispose();
        _out.Dispose();
        base.Dispose();
    }
}
