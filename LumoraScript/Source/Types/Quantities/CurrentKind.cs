// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

public readonly struct CurrentKind : IScriptQuantityKind
{
    public static string Name => "current";
    public static ScriptUnit[] Units { get; } =
    {
        new("A", 1d, "amp", "amps", "ampere", "amperes") { Name = "ampere", Plural = "amperes", Auto = true, AnyCase = true },
        new("kA", 1e3, "kiloampere", "kiloamperes") { Name = "kiloampere", Plural = "kiloamperes", Auto = true },
        new("mA", 1e-3, "milliamp", "milliamps", "milliampere", "milliamperes") { Name = "milliampere", Plural = "milliamperes", Auto = true },
        new("uA", 1e-6, "µA", "μA", "microamp", "microamps", "microampere", "microamperes") { Name = "microampere", Plural = "microamperes", Auto = true },
    };
}
