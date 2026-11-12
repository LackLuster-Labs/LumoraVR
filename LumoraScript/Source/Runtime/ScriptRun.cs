// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Script;

// Local Values survive waits by holding lanes or objects, not transient handles. Allocate storage on first write; untouched locals read their initial values. - xlinka
public sealed class ScriptRun
{
    private readonly IReadOnlyList<ScriptLocalEntry> _locals;
    private readonly ScriptContextBase _context;
    private ulong[]?[]? _lanes;
    private object?[]? _things;
    private bool[]? _thingWritten;

    internal ScriptRun(IReadOnlyList<ScriptLocalEntry> locals, ScriptContextBase context)
    {
        _locals = locals;
        _context = context;
    }

    internal ulong[] ReadLanes(int slot) => _lanes?[slot] ?? _locals[slot].InitialLanes;

    internal ulong[] WriteLanes(int slot)
    {
        _lanes ??= new ulong[]?[_locals.Count];
        return _lanes[slot] ??= (ulong[])_locals[slot].InitialLanes.Clone();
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
        _things[slot] = thing;
        _thingWritten[slot] = true;
    }
}
