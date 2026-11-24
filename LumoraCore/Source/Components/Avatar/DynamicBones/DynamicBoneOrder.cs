// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Lumora.Core.Components;

// Chains run in parallel only if neither reads a slot written by the other. Conflicts retain the serial order.
internal sealed class DynamicBoneOrder
{
    // slot -> first entry in _writers of the chains writing it
    private readonly Dictionary<Slot, int> _written = new(ReferenceEqualityComparer.Instance);
    private readonly List<(int Chain, int Next)> _writers = new();
    // slot nobody writes -> nearest written slot above it, null when there is none
    private readonly Dictionary<Slot, Slot?> _nearest = new(ReferenceEqualityComparer.Instance);
    // slot one chain alone writes -> nearest written slot above it that isnt that chains alone
    private readonly Dictionary<Slot, Slot?> _foreign = new(ReferenceEqualityComparer.Instance);
    private readonly List<Slot> _walk = new();
    private readonly List<Slot> _jump = new();
    private readonly List<Slot> _between = new();
    private readonly List<long> _pairs = new();

    // per chain id, the earlier ids it clashes with as a run in _earlier
    private int[] _earlierStart = Array.Empty<int>();
    private int[] _earlierCount = Array.Empty<int>();
    private int[] _earlier = Array.Empty<int>();
    private bool[] _alone = Array.Empty<bool>();
    private int _count;

    // every slot on a path the last rebuild walked with its parent at the time, while none moved the result holds
    private Slot[] _links = Array.Empty<Slot>();
    private Slot?[] _linkParents = Array.Empty<Slot?>();
    private int _linkCount;

    private bool _dirty = true;
    private int _epoch;

    public int Rebuilds { get; private set; }

    public double LastRebuildMilliseconds { get; private set; }

    public void MarkDirty() => _dirty = true;

    // the epoch bumps for any reparent anywhere so it's only a hint to look
    public bool Stale
    {
        get
        {
            if (_dirty)
                return true;
            int epoch = Slot.HierarchyEpoch;
            if (epoch == _epoch)
                return false;
            for (int i = 0; i < _linkCount; i++)
            {
                if (!ReferenceEquals(_links[i].Parent, _linkParents[i]))
                    return true;
            }
            _epoch = epoch;
            return false;
        }
    }

    public bool Alone(int id) => id < 0 || id >= _count || _alone[id];

    public ReadOnlySpan<int> Earlier(int id)
        => id < 0 || id >= _count ? ReadOnlySpan<int>.Empty : new ReadOnlySpan<int>(_earlier, _earlierStart[id], _earlierCount[id]);

    public void Rebuild(List<DynamicBoneChain> chains)
    {
        long start = Stopwatch.GetTimestamp();
        _dirty = false;
        _epoch = Slot.HierarchyEpoch;
        _count = chains.Count;
        if (_alone.Length < _count)
        {
            int size = System.Math.Max(_count, 16);
            _alone = new bool[size];
            _earlierStart = new int[size];
            _earlierCount = new int[size];
        }
        Array.Clear(_alone, 0, _count);

        for (int id = 0; id < _count; id++)
        {
            var chain = chains[id];
            if (chain == null || chain.IsDestroyed)
                continue;
            chain.OrderId = id;
            int particles = chain.StepParticleCount;
            for (int i = chain.StepWritesRoot ? 0 : 1; i < particles; i++)
            {
                var bone = chain.StepBone(i);
                if (bone != null)
                    Write(bone, id);
            }
        }

        for (int id = 0; id < _count; id++)
        {
            var chain = chains[id];
            if (chain != null && !chain.IsDestroyed)
                chain.ReportStepReads(this, id);
        }

        _pairs.Sort();
        int total = 0;
        for (int i = 0; i < _pairs.Count; i++)
            if (i == 0 || _pairs[i] != _pairs[i - 1])
                total++;
        if (_earlier.Length < total)
            _earlier = new int[System.Math.Max(total, 16)];
        Array.Clear(_earlierCount, 0, _count);
        int at = 0;
        for (int i = 0; i < _pairs.Count; i++)
        {
            if (i > 0 && _pairs[i] == _pairs[i - 1])
                continue;
            int later = (int)(_pairs[i] >> 32);
            int earlier = (int)(_pairs[i] & 0xffffffff);
            if (_earlierCount[later] == 0)
                _earlierStart[later] = at;
            _earlier[at++] = earlier;
            _earlierCount[later]++;
        }

        int links = _nearest.Count + _written.Count + _between.Count;
        if (_links.Length < links)
        {
            int size = System.Math.Max(links, 64);
            _links = new Slot[size];
            _linkParents = new Slot?[size];
        }
        _linkCount = 0;
        foreach (var slot in _nearest.Keys)
            Link(slot);
        foreach (var slot in _written.Keys)
            Link(slot);
        for (int i = 0; i < _between.Count; i++)
            Link(_between[i]);
        Array.Clear(_links, _linkCount, _links.Length - _linkCount);
        Array.Clear(_linkParents, _linkCount, _linkParents.Length - _linkCount);

        _written.Clear();
        _writers.Clear();
        _nearest.Clear();
        _foreign.Clear();
        _between.Clear();
        _pairs.Clear();
        Rebuilds++;
        LastRebuildMilliseconds = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
    }

    private void Link(Slot slot)
    {
        _links[_linkCount] = slot;
        _linkParents[_linkCount] = slot.Parent;
        _linkCount++;
    }

    // two chains writing one bone both read it too
    private void Write(Slot slot, int chain)
    {
        ref int head = ref CollectionsMarshal.GetValueRefOrAddDefault(_written, slot, out bool known);
        if (!known)
            head = -1;
        for (int w = head; w >= 0; w = _writers[w].Next)
            Clash(_writers[w].Chain, chain);
        _writers.Add((chain, head));
        head = _writers.Count - 1;
    }

    private void Clash(int a, int b)
    {
        if (a == b)
            return;
        _pairs.Add(((long)System.Math.Max(a, b) << 32) | (uint)System.Math.Min(a, b));
    }

    // a chain reads this slots global transform or its fields, every other chain writing it or a slot above it clashes
    public void Read(Slot? slot, int chain)
    {
        var at = Nearest(slot);
        while (at != null)
        {
            int head = _written[at];
            if (_writers[head].Next < 0 && _writers[head].Chain == chain)
            {
                at = ForeignAbove(at, chain);
                continue;
            }
            for (int w = head; w >= 0; w = _writers[w].Next)
                Clash(_writers[w].Chain, chain);
            at = Nearest(at.Parent);
        }
    }

    // a slot between one of a chains bones and the bone it hangs from, whats above is that bones own look
    public void ReadBetween(Slot slot, int chain)
    {
        _between.Add(slot);
        if (_written.TryGetValue(slot, out int head))
            for (int w = head; w >= 0; w = _writers[w].Next)
                Clash(_writers[w].Chain, chain);
    }

    // a step reads something with no slot to follow, so the chain steps alone
    public void Unknown(int chain)
    {
        if (chain >= 0 && chain < _count)
            _alone[chain] = true;
    }

    private Slot? Nearest(Slot? slot)
    {
        _walk.Clear();
        Slot? found = null;
        for (var at = slot; at != null; at = at.Parent)
        {
            if (_written.ContainsKey(at))
            {
                found = at;
                break;
            }
            if (_nearest.TryGetValue(at, out var known))
            {
                found = known;
                break;
            }
            _walk.Add(at);
        }
        for (int i = 0; i < _walk.Count; i++)
            _nearest[_walk[i]] = found;
        return found;
    }

    // most of a chains reads are its own bones one under the next so jump over a run of them in one look
    private Slot? ForeignAbove(Slot slot, int writer)
    {
        if (_foreign.TryGetValue(slot, out var known))
            return known;
        _jump.Clear();
        Slot? found = null;
        for (var at = slot; ;)
        {
            _jump.Add(at);
            var above = Nearest(at.Parent);
            if (above == null)
                break;
            int head = _written[above];
            if (_writers[head].Next >= 0 || _writers[head].Chain != writer)
            {
                found = above;
                break;
            }
            if (_foreign.TryGetValue(above, out known))
            {
                found = known;
                break;
            }
            at = above;
        }
        for (int i = 0; i < _jump.Count; i++)
            _foreign[_jump[i]] = found;
        return found;
    }
}
