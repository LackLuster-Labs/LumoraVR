// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Core.Components.Scripting;

// retain chunk membership so node changes rebuild only affected meshes - xlinka
internal sealed class ScriptMeshChunks<TKey, TItem> where TKey : notnull
{
    private sealed class Chunk
    {
        public readonly List<TItem> Items = new();
        public HashCode Hash;
        public int Stamp;
        public int Held;
        public bool Shown;
    }

    private readonly List<Chunk> _chunks = new();
    private readonly Dictionary<TKey, (int Chunk, int Seen)> _homes = new();
    private readonly List<TKey> _gone = new();
    private readonly int _size;
    private int _round;

    public ScriptMeshChunks(int size)
    {
        _size = size;
    }

    public int Count => _chunks.Count;

    public void Begin()
    {
        _round++;
        foreach (var chunk in _chunks)
        {
            chunk.Items.Clear();
            chunk.Hash = new HashCode();
        }
    }

    // hash = what the item looks like, the same item drawn the same way hashes the same
    public void Add(TKey key, in TItem item, int hash)
    {
        if (!_homes.TryGetValue(key, out var home))
        {
            home.Chunk = Roomy();
            _chunks[home.Chunk].Held++;
        }
        _homes[key] = (home.Chunk, _round);
        var chunk = _chunks[home.Chunk];
        chunk.Items.Add(item);
        chunk.Hash.Add(hash);
    }

    // the first mesh with room, so a gap left by something gone fills before a new mesh starts
    private int Roomy()
    {
        for (int i = 0; i < _chunks.Count; i++)
        {
            if (_chunks[i].Held < _size)
                return i;
        }
        _chunks.Add(new Chunk());
        return _chunks.Count - 1;
    }

    // show gets every chunk whose items changed since it was last shown, by index. true when any did
    public bool End(Action<int, List<TItem>> show)
    {
        _gone.Clear();
        foreach (var (key, home) in _homes)
        {
            if (home.Seen != _round)
                _gone.Add(key);
        }
        foreach (var key in _gone)
        {
            _chunks[_homes[key].Chunk].Held--;
            _homes.Remove(key);
        }
        _gone.Clear();
        bool any = false;
        for (int i = 0; i < _chunks.Count; i++)
        {
            var chunk = _chunks[i];
            chunk.Hash.Add(chunk.Items.Count);
            int stamp = chunk.Hash.ToHashCode();
            if (chunk.Shown && stamp == chunk.Stamp)
                continue;
            chunk.Stamp = stamp;
            chunk.Shown = true;
            any = true;
            show(i, chunk.Items);
        }
        return any;
    }

    public void Clear()
    {
        _chunks.Clear();
        _homes.Clear();
        _gone.Clear();
    }
}
