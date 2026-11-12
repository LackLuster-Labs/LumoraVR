// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

// Store durations in seconds. Exclude months and years because their lengths vary; calendar intervals use timespan. - xlinka
public readonly struct TimeKind : IScriptQuantityKind
{
    public static string Name => "time";
    public static ScriptUnit[] Units { get; } =
    {
        new("s", 1d, "sec", "secs", "second", "seconds") { Name = "second", Plural = "seconds", Auto = true, AnyCase = true },
        new("min", 60d, "m", "mins", "minute", "minutes") { Name = "minute", Plural = "minutes", Auto = true, AnyCase = true },
        new("h", 3600d, "hr", "hrs", "hour", "hours") { Name = "hour", Plural = "hours", Auto = true, AnyCase = true },
        new("d", 86400d, "day", "days") { Name = "day", Plural = "days", Auto = true, AnyCase = true },
        new("ms", 1e-3, "msec", "millisecond", "milliseconds") { Name = "millisecond", Plural = "milliseconds", Auto = true },
        new("us", 1e-6, "µs", "μs", "microsecond", "microseconds") { Name = "microsecond", Plural = "microseconds", Auto = true },
        new("ns", 1e-9, "nanosecond", "nanoseconds") { Name = "nanosecond", Plural = "nanoseconds", Auto = true },
        new("wk", 604800d, "week", "weeks") { Name = "week", Plural = "weeks", AnyCase = true },
    };
}
