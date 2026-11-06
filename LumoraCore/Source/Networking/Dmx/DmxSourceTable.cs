// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Net;

namespace Lumora.Core.Networking.Dmx;

// reuse capped source storage under the receiver lock
// merge on frame demand at most 44 times per second, never for each packet - xlinka
internal sealed class DmxSourceTable
{
    internal sealed class Source
    {
        public readonly byte[] Channels = new byte[DmxRules.ChannelCount];
        public readonly byte[] NameBytes = new byte[Sacn.SacnCodec.SourceNameLength];
        public Guid Id;
        public IPAddress? From;
        public string Name = string.Empty;
        public byte Priority;
        public byte Sequence;
        public bool Preview;
        public int SyncAddress;
        public bool Forced;
        public bool SyncSeen;
        public long SyncUntil;
        public int Length;
        public long Heard;
        public long Order;
        public byte[]? Parked;
        public int ParkedLength;

        // per-channel priority, overrides Priority while they keep arriving. 0 means this source doesn't touch that channel
        public byte[]? ChannelPriorities;
        public long ChannelPrioritiesHeard;
    }

    private readonly Source?[] _sources;
    private int _count;

    public DmxSourceTable(int capacity)
    {
        _sources = new Source?[capacity];
    }

    public int Count => _count;

    public Source At(int index) => _sources[index]!;

    public Source? Find(Guid id)
    {
        for (int i = 0; i < _count; i++)
        {
            if (_sources[i]!.Id == id)
                return _sources[i];
        }
        return null;
    }

    // null when full, further sources are ignored until one drops
    public Source? Add(Guid id)
    {
        if (_count == _sources.Length)
            return null;
        var source = _sources[_count] ??= new Source();
        _count++;
        source.Id = id;
        source.From = null;
        source.Name = string.Empty;
        Array.Clear(source.NameBytes);
        source.Priority = 0;
        source.Sequence = 0;
        source.Preview = false;
        source.SyncAddress = 0;
        source.Forced = false;
        source.SyncSeen = false;
        source.SyncUntil = 0;
        source.Length = 0;
        source.Heard = 0;
        source.Order = 0;
        source.ParkedLength = 0;
        source.ChannelPrioritiesHeard = 0;
        return source;
    }

    public void RemoveAt(int index)
    {
        // swap to the end for reuse
        (_sources[index], _sources[_count - 1]) = (_sources[_count - 1], _sources[index]);
        _count--;
    }

    public void Clear() => _count = 0;

    // a channel no source sends keeps its last value, like a fixture holds it
    public void Merge(Span<byte> into, DmxMergeMode mode)
    {
        if (_count == 1 && _sources[0]!.ChannelPrioritiesHeard == 0)
        {
            var only = _sources[0]!;
            only.Channels.AsSpan(0, only.Length).CopyTo(into);
            return;
        }
        for (int channel = 0; channel < into.Length; channel++)
        {
            int best = -1;
            byte level = 0;
            long order = -1;
            for (int i = 0; i < _count; i++)
            {
                var source = _sources[i]!;
                if (channel >= source.Length)
                    continue;
                int priority = source.Priority;
                if (source.ChannelPrioritiesHeard != 0)
                {
                    priority = source.ChannelPriorities![channel];
                    if (priority == 0)
                        continue;
                }
                if (priority < best)
                    continue;
                byte heard = source.Channels[channel];
                if (priority > best || (mode == DmxMergeMode.Highest ? heard > level : source.Order > order))
                {
                    best = priority;
                    level = heard;
                    order = source.Order;
                }
            }
            if (best >= 0)
                into[channel] = level;
        }
    }
}
