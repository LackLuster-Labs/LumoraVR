// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

public readonly struct LuminanceKind : IScriptQuantityKind
{
    public static string Name => "luminance";
    public static ScriptUnit[] Units { get; } =
    {
        new("cd/m2", 1d, "cd/m²") { Name = "candela per square metre", Plural = "candelas per square metre", AnyCase = true },
        new("nt", 1d, "nit", "nits") { Name = "nit", Plural = "nits", AnyCase = true },
        new("fL", 3.4262590996353905d, "footlambert", "footlamberts", "foot lambert", "foot lamberts") { Name = "foot-lambert", Plural = "foot-lamberts", AnyCase = true },
    };
}
