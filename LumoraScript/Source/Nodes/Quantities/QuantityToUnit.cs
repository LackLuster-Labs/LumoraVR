// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

[Node("Math/Quantities/To Unit", Description = "The quantity as a number of the named unit: 1500 m in \"km\" is 1.5.",
    Keywords = "convert units, unit conversion, metres to feet, in unit, percent, percentage, %")]
public sealed class QuantityToUnit<T> : ValueNode where T : struct, IScriptQuantity<T>
{
    [return: Port("value")]
    public static double Run(T quantity, string? unit) => QuantityUnitLookup.Find<T>(unit).FromBase(quantity.BaseValue);
}
