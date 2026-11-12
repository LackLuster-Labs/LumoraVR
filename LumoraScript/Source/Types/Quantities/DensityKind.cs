// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

public readonly struct DensityKind : IScriptQuantityKind
{
    public static string Name => "density";
    public static ScriptUnit[] Units { get; } =
    {
        new("kg/m3", 1d, "kg/m³") { Name = "kilogram per cubic metre", Plural = "kilograms per cubic metre", AnyCase = true },
        new("g/cm3", 1000d, "g/cm³", "g/cc", "g/ml", "g/mL") { Name = "gram per cubic centimetre", Plural = "grams per cubic centimetre", AnyCase = true },
        new("g/l", 1d, "g/L") { Name = "gram per litre", Plural = "grams per litre" },
        new("lb/ft3", 16.018463373960138d, "lb/ft³") { Name = "pound per cubic foot", Plural = "pounds per cubic foot", AnyCase = true, Imperial = true },
        new("lb/in3", 27679.904710203122d, "lb/in³") { Name = "pound per cubic inch", Plural = "pounds per cubic inch", AnyCase = true },
    };
}
