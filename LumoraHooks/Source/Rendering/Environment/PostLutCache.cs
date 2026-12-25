// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading.Tasks;
using Lumora.Core.Components;

namespace Lumora.Godot.Hooks;

// baked colour tables by grade, one bake at a time on a worker, newest asked first. the eye and each camera keep a
// texture apiece, see PostLutSlot, so a table here is only bytes and never shown by two people at once - xlinka
internal static class PostLutCache
{
    private sealed class Baked
    {
        public readonly PostLook Key = new();
        public byte[] Bytes = null!;
        public ulong Used;
    }

    // a few grades crossing a zone edge and a camera or two, 128 KB each
    private const int Kept = 16;
    private const int Waiting = 8;

    private static readonly List<Baked> _baked = new();
    private static readonly List<PostLook> _waiting = new();
    private static readonly ConcurrentQueue<(PostLook Key, byte[]? Bytes)> _done = new();
    private static readonly Stack<PostLook> _spare = new();
    private static bool _running;
    private static ulong _stamp;

    // bumped when a bake lands, a slot still waiting asks again
    public static int Version { get; private set; }

    // the table for this grade, null while it bakes
    public static byte[]? TryGet(PostLook look)
    {
        foreach (var baked in _baked)
        {
            if (baked.Key.SameGrading(look))
            {
                baked.Used = ++_stamp;
                return baked.Bytes;
            }
        }
        Request(look);
        return null;
    }

    private static void Request(PostLook look)
    {
        foreach (var waiting in _waiting)
        {
            if (waiting.SameGrading(look))
                return;
        }
        if (_waiting.Count == Waiting)
        {
            _spare.Push(_waiting[0]);
            _waiting.RemoveAt(0);
        }
        var key = _spare.Count > 0 ? _spare.Pop() : new PostLook();
        key.CopyGrading(look);
        _waiting.Add(key);
        StartNext();
    }

    // main thread, every frame from WorldLook. true when a bake landed
    public static bool Pump()
    {
        bool landed = false;
        while (_done.TryDequeue(out var done))
        {
            _running = false;
            landed = true;
            if (done.Bytes != null)
                Keep(done.Key, done.Bytes);
            else
                _spare.Push(done.Key);
        }
        if (landed)
        {
            Version++;
            StartNext();
        }
        return landed;
    }

    private static void Keep(PostLook key, byte[] bytes)
    {
        Baked? into = null;
        if (_baked.Count < Kept)
        {
            into = new Baked();
            _baked.Add(into);
        }
        else
        {
            foreach (var baked in _baked)
            {
                if (into == null || baked.Used < into.Used)
                    into = baked;
            }
        }
        into!.Key.CopyGrading(key);
        into.Bytes = bytes;
        into.Used = ++_stamp;
        _spare.Push(key);
    }

    // newest first, an older grade crossed over already
    private static void StartNext()
    {
        if (_running || _waiting.Count == 0)
            return;
        var key = _waiting[^1];
        _waiting.RemoveAt(_waiting.Count - 1);
        _running = true;
        Task.Run(() =>
        {
            byte[]? bytes = new byte[PostLutBaker.Size * PostLutBaker.Size * PostLutBaker.Size * 4];
            try
            {
                PostLutBaker.Bake(key, PostLutBaker.Size, bytes);
            }
            catch (System.Exception ex)
            {
                Lumora.Core.Logging.Logger.Warn($"PostLutCache: a colour table bake failed: {ex.Message}");
                bytes = null;
            }
            _done.Enqueue((key, bytes));
        });
    }
}
