// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Script;

[Node("Math/Quantities/Format Quantity", Description = "Text such as \"1.50 km\": the number in the named unit and the unit's symbol.",
    Keywords = "units, measurement, distance text, unit text, duration text, percent, percentage, %")]
public sealed class FormatQuantity<T> : ValueNode where T : struct, IScriptQuantity<T>
{
    [return: Port("text")]
    public static string Run(T quantity, string? unit, int decimals = -1, string? format = null, bool longNames = false)
    {
        var chosen = string.Equals(unit?.Trim(), "auto", StringComparison.OrdinalIgnoreCase)
            ? ScriptQuantities.AutoUnit(T.Units, quantity.BaseValue)
            : QuantityUnitLookup.Find<T>(unit);
        return ScriptQuantities.Format(quantity.BaseValue, chosen, decimals, format, longNames);
    }
}
