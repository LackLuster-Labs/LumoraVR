// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Simulation.Particles;

// live particle at Src moves down into the hole at Dst
public readonly struct ParticleMove
{
    public readonly int Dst;
    public readonly int Src;

    public ParticleMove(int dst, int src)
    {
        Dst = dst;
        Src = src;
    }
}

// all columns replay one move plan on death, out of step and a velocity lands on another particles position -xlinka
public sealed class ParticleBuffer<T> where T : unmanaged
{
    private const int DefaultCapacity = 128;

    private T[] _data;

    public int Count { get; private set; }

    public int Capacity => _data.Length;

    public ParticleBuffer(int capacity = DefaultCapacity)
        => _data = new T[System.Math.Max(capacity, 1)];

    // raw backing array, valid entries are [0, Count)
    public T[] Array => _data;

    public Span<T> AsSpan() => _data.AsSpan();

    public Span<T> Live => _data.AsSpan(0, Count);

    public Span<T> Slice(int offset, int count) => _data.AsSpan(offset, count);

    // grows Count and returns just the new slice
    public Span<T> IncreaseCount(int newParticles)
    {
        int required = Count + newParticles;
        if (required > _data.Length)
            Grow(System.Math.Max(_data.Length * 2, required));
        Count = required;
        return _data.AsSpan(Count - newParticles, newParticles);
    }

    public void EnsureCapacity(int capacity)
    {
        if (capacity > _data.Length)
            Grow(capacity);
    }

    private void Grow(int capacity)
    {
        var grown = new T[capacity];
        System.Array.Copy(_data, grown, Count);
        _data = grown;
    }

    public void ApplyCompaction(ReadOnlySpan<ParticleMove> moves, int newCount)
    {
        for (int i = 0; i < moves.Length; i++)
            _data[moves[i].Dst] = _data[moves[i].Src];
        Count = newCount;
    }

    // drops the tail, surviving entries untouched
    public void TrimParticles(int newCount)
    {
        if (newCount < 0 || newCount > Count)
            throw new ArgumentOutOfRangeException(nameof(newCount));
        Count = newCount;
    }

    public void Clear() => Count = 0;
}
