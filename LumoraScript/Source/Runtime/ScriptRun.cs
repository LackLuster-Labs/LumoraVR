// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Script;

// Local Values hold lanes or objects not transient handles so they survive waits. a run no wait kept goes back to its
// instance for reuse, a fresh one a call was most of what scripts allocated a frame in a big world - xlinka
public sealed class ScriptRun
{
    private readonly IReadOnlyList<ScriptLocalEntry> _locals;
    private readonly ScriptContextBase _context;
    private ulong[]?[]? _lanes;
    private bool[]? _laneWritten;
    private object?[]? _things;
    private bool[]? _thingWritten;
    private bool _written;

    internal ScriptRun(IReadOnlyList<ScriptLocalEntry> locals, ScriptContextBase context)
    {
        _locals = locals;
        _context = context;
    }

    // a wait or a waiting loop holds on to it, so it is never handed out again
    internal bool Kept { get; set; }

    internal ulong[] ReadLanes(int slot) => _laneWritten != null && _laneWritten[slot] ? _lanes![slot]! : _locals[slot].InitialLanes;

    internal ulong[] WriteLanes(int slot)
    {
        _lanes ??= new ulong[]?[_locals.Count];
        _laneWritten ??= new bool[_locals.Count];
        _written = true;
        var held = _lanes[slot];
        if (_laneWritten[slot])
            return held!;
        var initial = _locals[slot].InitialLanes;
        if (held == null || held.Length != initial.Length)
            _lanes[slot] = held = (ulong[])initial.Clone();
        else
            Array.Copy(initial, held, initial.Length);
        _laneWritten[slot] = true;
        return held;
    }

    // as a fresh run starts, what a flow wrote forgotten and the arrays kept
    internal void Reset()
    {
        if (!_written)
            return;
        _written = false;
        if (_laneWritten != null)
            Array.Clear(_laneWritten);
        if (_things != null)
            Array.Clear(_things);
        if (_thingWritten != null)
            Array.Clear(_thingWritten);
    }

    internal object? ReadThing(int slot)
    {
        if (_thingWritten != null && _thingWritten[slot])
            return _things![slot];
        var local = _locals[slot];
        return local.InitialBinding >= 0 ? _context.GetHandle(local.InitialBinding + 1) : local.InitialThing;
    }

    internal void WriteThing(int slot, object? thing)
    {
        _things ??= new object?[_locals.Count];
        _thingWritten ??= new bool[_locals.Count];
        _written = true;
        _things[slot] = thing;
        _thingWritten[slot] = true;
    }
}
