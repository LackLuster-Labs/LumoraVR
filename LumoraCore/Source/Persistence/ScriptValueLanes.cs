// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Script;

namespace Lumora.Core.Persistence;

// store script-only values as raw lanes for bit-exact round trips when regular coders lack the type
// a hand-maintained type list would silently omit constructed types - xlinka
internal static class ScriptValueLanes
{
    public static bool Holds(Type type) => Of(type) != null;

    public static ulong[] Lanes(Type type, object? value)
    {
        var script = Of(type)!;
        var lanes = new ulong[script.LaneCount];
        LaneCodec.Write(script, value, lanes, null);
        return lanes;
    }

    public static object Value(Type type, ReadOnlySpan<ulong> lanes)
        => LaneCodec.Read(Of(type)!, lanes, null)!;

    public static int LaneCount(Type type) => Of(type)!.LaneCount;

    private static ScriptType? Of(Type type)
        => ScriptTypes.TryGet(type, out var script) && script.Kind is ScriptTypeKind.Coded or ScriptTypeKind.Vector ? script : null;
}
