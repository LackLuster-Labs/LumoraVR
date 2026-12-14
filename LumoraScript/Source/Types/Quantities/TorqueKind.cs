// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

public readonly struct TorqueKind : IScriptQuantityKind
{
    public static string Name => "torque";
    public static ScriptUnit[] Units { get; } =
    {
        new("N·m", 1d, "N m", "Nm", "N*m", "newton metre", "newton metres", "newton meter", "newton meters") { Name = "newton metre", Plural = "newton metres", AnyCase = true },
        new("kN·m", 1e3, "kN m", "kNm", "kN*m", "kilonewton metre", "kilonewton metres") { Name = "kilonewton metre", Plural = "kilonewton metres" },
        new("lb·ft", 1.3558179483314004d, "lb ft", "lbft", "lbf·ft", "lbf ft", "ft·lb", "ft lb", "ft-lb", "pound foot", "pound feet") { Name = "pound-foot", Plural = "pound-feet", AnyCase = true, Imperial = true },
        new("lb·in", 0.1129848290276167d, "lb in", "lbin", "lbf·in", "in·lb", "in lb", "in-lb", "pound inch", "pound inches") { Name = "pound-inch", Plural = "pound-inches", AnyCase = true },
    };
}
