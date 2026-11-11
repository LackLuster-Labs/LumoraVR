// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Simulation.Particles;

internal sealed class TrailPointStore
{
    private float3[] _positions = System.Array.Empty<float3>();
    private colorHDR[] _colors = System.Array.Empty<colorHDR>();
    private float[] _widths = System.Array.Empty<float>();

    // sim time the point was laid, not an age. age = clock minus this, nothing to update per point per frame and no drift
    private float[] _times = System.Array.Empty<float>();

    private int[] _head = System.Array.Empty<int>();
    private int[] _count = System.Array.Empty<int>();
    private int[] _free = System.Array.Empty<int>();
    private int _freeCount;

    public int SlotCapacity { get; private set; }

    public int PointsPerSlot { get; private set; }

    public int FreeSlots => _freeCount;

    public int UsedSlots => SlotCapacity - _freeCount;

    // drops everything stored so callers have to release slots first
    public void Configure(int slotCapacity, int pointsPerSlot)
    {
        slotCapacity = System.Math.Max(1, slotCapacity);
        pointsPerSlot = System.Math.Max(2, pointsPerSlot);
        if (slotCapacity == SlotCapacity && pointsPerSlot == PointsPerSlot)
            return;

        SlotCapacity = slotCapacity;
        PointsPerSlot = pointsPerSlot;
        int total = slotCapacity * pointsPerSlot;

        _positions = new float3[total];
        _colors = new colorHDR[total];
        _widths = new float[total];
        _times = new float[total];
        _head = new int[slotCapacity];
        _count = new int[slotCapacity];
        _free = new int[slotCapacity];
        Clear();
    }

    public void Clear()
    {
        _freeCount = SlotCapacity;
        for (int i = 0; i < SlotCapacity; i++)
        {
            // handed out from the end so a fresh store issues slot 0 first and the debug view reads in creation order
            _free[i] = SlotCapacity - 1 - i;
            _head[i] = 0;
            _count[i] = 0;
        }
    }

    public bool TryAllocate(out int slot)
    {
        if (_freeCount == 0)
        {
            slot = -1;
            return false;
        }
        slot = _free[--_freeCount];
        _head[slot] = 0;
        _count[slot] = 0;
        return true;
    }

    public void Release(int slot)
    {
        _count[slot] = 0;
        _head[slot] = 0;
        _free[_freeCount++] = slot;
    }

    public int CountOf(int slot) => _count[slot];

    public bool IsFull(int slot) => _count[slot] >= PointsPerSlot;

    // age 0 is the newest point, CountOf-1 the oldest. outside that is a caller bug, not a wrap
    public int RawIndex(int slot, int age)
    {
        int offset = _head[slot] - age;
        if (offset < 0)
            offset += PointsPerSlot;
        return slot * PointsPerSlot + offset;
    }

    // a full ring overwrites the oldest point, that's the MaxPoints cap
    public int Push(int slot, in float3 position, in colorHDR color, float width, float time)
    {
        int head = _head[slot];
        if (_count[slot] == 0)
        {
            _count[slot] = 1;
        }
        else
        {
            head++;
            if (head == PointsPerSlot)
                head = 0;
            _head[slot] = head;
            if (_count[slot] < PointsPerSlot)
                _count[slot]++;
        }

        int raw = slot * PointsPerSlot + _head[slot];
        _positions[raw] = position;
        _colors[raw] = color;
        _widths[raw] = width;
        _times[raw] = time;
        return raw;
    }

    // head doesn't move, the newest point keeps its index
    public void DropOldest(int slot)
    {
        if (_count[slot] > 0)
            _count[slot]--;
    }

    public ref float3 Position(int raw) => ref _positions[raw];

    public ref colorHDR Color(int raw) => ref _colors[raw];

    public ref float Width(int raw) => ref _widths[raw];

    public ref float Time(int raw) => ref _times[raw];
}
