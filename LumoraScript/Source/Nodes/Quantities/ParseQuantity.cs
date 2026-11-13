// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

[Node("Math/Quantities/Parse Quantity", Description = "A quantity read from text such as \"1.5 km\", \"5 ft 3 in\", \"2 min\" or \"25%\", terms adding up.",
    Keywords = "units, read units, text to quantity, duration text, percent, percentage, %")]
public sealed class ParseQuantity<T> : ValueNode where T : struct, IScriptQuantity<T>
{
    [return: Port("quantity")]
    public static T Run(string? text, string? unit, out bool parsed)
    {
        double value = 0d;
        parsed = ScriptQuantities.FindUnit(T.Units, unit) is { } bare && ScriptQuantities.TryParse(text, T.Units, bare, out value);
        return T.FromBase(parsed ? value : 0d);
    }
}
