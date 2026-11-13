// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Linq;

namespace Lumora.Script;

// unit lookup, same rules as reading text with units, see ScriptQuantities.FindUnit
// blank is the base unit, an unknown unit faults the call and lists the valid ones
internal static class QuantityUnitLookup
{
    private const int MaxShown = 32;

    public static ScriptUnit Find<T>(string? unit) where T : struct, IScriptQuantity<T>
    {
        var found = ScriptQuantities.FindUnit(T.Units, unit);
        if (found != null)
            return found;
        var kind = ScriptTypes.TryGet(typeof(T), out var type) ? type.Name : typeof(T).Name;
        var shown = unit!.Length > MaxShown ? unit[..MaxShown] + "..." : unit;
        throw new InvalidOperationException($"{kind} has no unit '{shown}'; it has {string.Join(", ", T.Units.Select(u => u.Symbol))}");
    }
}
