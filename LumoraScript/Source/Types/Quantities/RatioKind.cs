// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

// held as the plain fraction, 0.25 writes as 25%. the fraction has no symbol so it writes bare and a bare number
// reads as one
// auto picks percent -xlinka
public readonly struct RatioKind : IScriptQuantityKind
{
    public static string Name => "ratio";
    public static ScriptUnit[] Units { get; } =
    {
        new("", 1d, "fraction", "ratio") { AnyCase = true },
        new("%", 0.01d, "pct", "percent", "per cent") { Name = "percent", Plural = "percent", Auto = true },
        new("‰", 0.001d, "permille", "per mille", "per mil") { Name = "per mille", Plural = "per mille" },
        new("‱", 1e-4, "bp", "permyriad", "basis point", "basis points") { Name = "basis point", Plural = "basis points" },
        new("ppm", 1e-6, "parts per million") { Name = "part per million", Plural = "parts per million", AnyCase = true },
        new("ppb", 1e-9, "parts per billion") { Name = "part per billion", Plural = "parts per billion", AnyCase = true },
    };
}
