// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Logging;

namespace Lumora.Core.Assets;

// BIG PICTURE ARRAYS GO ROUND, NOT TO THE COLLECTOR
// one heavy avatar arriving made 4 to 6 GB of large arrays in seconds on every viewer, decoded pixels, mip levels and
// compressed blocks, each used once then dropped. the large object heap only empties in a full collection so it grew
// by gigabytes, kept the memory after and stopped the game for up to 860 ms
// arrays come back once the renderer has its copy and the next picture of the same size takes them. exact lengths
// only, everything reading Length stays right
// LUMORA_PIXEL_POOL=0 turns it off - xlinka
public static class PixelBuffers
{
    // under the large object threshold the young heap clears them for next to nothing
    private const int Smallest = 85_000;

    // quiet this long and the lot goes, a load is a burst and the next one can make its own
    // with the machine nearly out of memory sooner, never mid burst, dropping them then only makes more garbage
    private const long QuietMs = 10_000;
    private const long PressedQuietMs = 2_000;

    private static readonly object Gate = new();
    private static readonly Dictionary<int, Stack<byte[]>> Kept = new();
    private static readonly Dictionary<int, long> LastUsed = new();
    private static long _keptBytes;
    private static long _lastActivity;
    private static long _lastPressureCheck;
    private static bool _pressed;

    private static long _reused, _reusedBytes, _made, _madeBytes, _returned;

    public static readonly bool Enabled = !string.Equals(Environment.GetEnvironmentVariable("LUMORA_PIXEL_POOL"), "0", StringComparison.Ordinal);

    // what may sit here waiting, past it the oldest sizes go first
    public static long Budget => Engine.UseConstrainedResources ? 128L << 20 : 384L << 20;

    // exactly length bytes, contents left from whoever had it last, the caller writes every byte
    public static byte[] Rent(int length)
    {
        if (length <= 0)
            return Array.Empty<byte>();
        if (Enabled && length >= Smallest)
        {
            lock (Gate)
            {
                _lastActivity = Environment.TickCount64;
                if (Kept.TryGetValue(length, out var stack) && stack.Count > 0)
                {
                    _keptBytes -= length;
                    _reused++;
                    _reusedBytes += length;
                    LastUsed[length] = _lastActivity;
                    return stack.Pop();
                }
                _made++;
                _madeBytes += length;
            }
        }
        return GC.AllocateUninitializedArray<byte>(length);
    }

    // only for an array nothing else holds any more, one handed back twice would go to two pictures at once
    public static void Return(byte[]? array)
    {
        if (!Enabled || array == null || array.Length < Smallest)
            return;
        int length = array.Length;
        lock (Gate)
        {
            long now = Environment.TickCount64;
            _lastActivity = now;
            if (!Kept.TryGetValue(length, out var stack))
                Kept[length] = stack = new Stack<byte[]>();
            foreach (var held in stack)
            {
                if (ReferenceEquals(held, array))
                    return;
            }
            long budget = Budget;
            while (_keptBytes + length > budget && DropOldestSize(length))
            {
            }
            if (_keptBytes + length > budget)
                return;
            stack.Push(array);
            _keptBytes += length;
            _returned++;
            LastUsed[length] = now;
        }
    }

    // under Gate. false when only arrays of the size being kept are left
    private static bool DropOldestSize(int keep)
    {
        int oldest = -1;
        long at = long.MaxValue;
        foreach (var (length, stack) in Kept)
        {
            if (length == keep || stack.Count == 0)
                continue;
            long used = LastUsed.TryGetValue(length, out var t) ? t : 0;
            if (used < at)
            {
                at = used;
                oldest = length;
            }
        }
        if (oldest < 0)
            return false;
        var dropping = Kept[oldest];
        _keptBytes -= (long)oldest * dropping.Count;
        dropping.Clear();
        return true;
    }

    // engine update, lets everything go once loads are quiet
    public static void Tick()
    {
        long now = Environment.TickCount64;
        if (now - _lastPressureCheck >= 1000)
        {
            _lastPressureCheck = now;
            _pressed = OwnProcessMemory.MachineLoad() >= 90;
        }
        bool pressed = _pressed;
        string? line = null;
        lock (Gate)
        {
            if (_keptBytes == 0 && _made == 0 && _reused == 0)
                return;
            if (now - _lastActivity < (pressed ? PressedQuietMs : QuietMs))
                return;
            if (_made + _reused > 0)
                line = $"PixelBuffers: {DescribeLocked()}, let go of them {(pressed ? "with the machine nearly out of memory" : "once loads went quiet")}";
            foreach (var stack in Kept.Values)
                stack.Clear();
            Kept.Clear();
            LastUsed.Clear();
            _keptBytes = 0;
            _made = _madeBytes = _reused = _reusedBytes = _returned = 0;
        }
        if (line != null)
            Logger.Log(line);
    }

    public static PixelBufferStats Stats
    {
        get
        {
            lock (Gate)
                return new PixelBufferStats(_keptBytes, _reused, _reusedBytes, _made, _madeBytes, _returned);
        }
    }

    private static string DescribeLocked() =>
        $"{_reused} large picture buffers used again ({_reusedBytes >> 20} MB not made again), {_made} made ({_madeBytes >> 20} MB), "
        + $"{_returned} handed back, {_keptBytes >> 20} MB waiting";
}
