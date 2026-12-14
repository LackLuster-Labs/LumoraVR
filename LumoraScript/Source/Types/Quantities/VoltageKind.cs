// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

public readonly struct VoltageKind : IScriptQuantityKind
{
    public static string Name => "voltage";
    public static ScriptUnit[] Units { get; } =
    {
        new("V", 1d, "volt", "volts") { Name = "volt", Plural = "volts", Auto = true, AnyCase = true },
        new("kV", 1e3, "kilovolt", "kilovolts") { Name = "kilovolt", Plural = "kilovolts", Auto = true },
        new("MV", 1e6, "megavolt", "megavolts") { Name = "megavolt", Plural = "megavolts", Auto = true },
        new("mV", 1e-3, "millivolt", "millivolts") { Name = "millivolt", Plural = "millivolts", Auto = true },
        new("uV", 1e-6, "µV", "μV", "microvolt", "microvolts") { Name = "microvolt", Plural = "microvolts", Auto = true },
    };
}
