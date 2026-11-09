// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Concurrent;
using Lumora.Core.Networking.Streams;

namespace Lumora.Core.Networking.Session;

// route raw frames on the decode thread to avoid a world-frame wait at both host and viewer
// register streams and receivers on the world thread; the decode thread only reads the routing table - xlinka
public sealed class RawFrameRouter
{
    // Bit 0x80 of the first payload byte routes to the owner; clear routes from the owner to other peers. - xlinka
    public const byte ToOwner = 0x80;

    internal sealed class Entry
    {
        public readonly User Owner;
        public readonly ulong OwnerId;
        public readonly IRawFrameSink Sink;
        // host only, the owner may send on it, the role gate refreshed on the world thread
        public volatile bool Open;

        public Entry(User owner, IRawFrameSink sink, bool open)
        {
            Owner = owner;
            OwnerId = (ulong)owner.ReferenceID;
            Sink = sink;
            Open = open;
        }
    }

    private readonly ConcurrentDictionary<ulong, Entry> _streams = new();

    public static bool IsToOwner(ReadOnlySpan<byte> payload) => payload.Length > 0 && (payload[0] & ToOwner) != 0;

    // WORLD THREAD. sink takes this machine's frames for the stream, open is the host's gate
    public void Register(Stream stream, IRawFrameSink sink, bool open)
    {
        var owner = stream?.Owner;
        if (stream == null || owner == null || sink == null)
            return;
        _streams[(ulong)stream.ReferenceID] = new Entry(owner, sink, open);
    }

    public bool IsRegistered(Stream stream, IRawFrameSink sink)
        => stream != null && _streams.TryGetValue((ulong)stream.ReferenceID, out var entry) && ReferenceEquals(entry.Sink, sink);

    public void SetOpen(Stream stream, bool open)
    {
        if (stream != null && _streams.TryGetValue((ulong)stream.ReferenceID, out var entry))
            entry.Open = open;
    }

    public void Unregister(Stream stream, IRawFrameSink sink)
    {
        if (stream == null)
            return;
        var key = (ulong)stream.ReferenceID;
        if (_streams.TryGetValue(key, out var entry) && ReferenceEquals(entry.Sink, sink))
            _streams.TryRemove(new System.Collections.Generic.KeyValuePair<ulong, Entry>(key, entry));
    }

    internal bool TryGet(RefID stream, out Entry entry) => _streams.TryGetValue((ulong)stream, out entry!);

    public void Clear() => _streams.Clear();
}
