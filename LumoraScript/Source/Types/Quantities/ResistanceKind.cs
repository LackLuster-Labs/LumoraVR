// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

public readonly struct ResistanceKind : IScriptQuantityKind
{
    public static string Name => "resistance";
    public static ScriptUnit[] Units { get; } =
    {
        new("Ω", 1d, "Ω", "ohm", "ohms") { Name = "ohm", Plural = "ohms", Auto = true },
        new("kΩ", 1e3, "kΩ", "kohm", "kohms", "kiloohm", "kiloohms", "kilohm", "kilohms") { Name = "kiloohm", Plural = "kiloohms", Auto = true },
        new("MΩ", 1e6, "MΩ", "Mohm", "Mohms", "megaohm", "megaohms", "megohm", "megohms") { Name = "megaohm", Plural = "megaohms", Auto = true },
        new("mΩ", 1e-3, "mΩ", "mohm", "mohms", "milliohm", "milliohms") { Name = "milliohm", Plural = "milliohms", Auto = true },
    };
}
