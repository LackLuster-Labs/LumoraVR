// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

[Node("Math/Quantities/From Unit", Description = "A quantity from a number of the named unit: 1.5 in \"km\" is 1500 m.",
    Keywords = "convert units, unit conversion, from unit, percent, percentage, %")]
public sealed class QuantityFromUnit<T> : ValueNode where T : struct, IScriptQuantity<T>
{
    [return: Port("quantity")]
    public static T Run(double value, string? unit) => T.FromBase(QuantityUnitLookup.Find<T>(unit).ToBase(value));
}
