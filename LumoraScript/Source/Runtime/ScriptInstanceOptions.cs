// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

public sealed class ScriptInstanceOptions
{
    public static readonly ScriptInstanceOptions Default = new();

    // fuel still measures work done, by default nothing runs out
    public long FuelPerCall { get; init; } = long.MaxValue;

    // hard stop, game frozen that long. the only stop on script runtime, anything shorter only warns
    public int MaxCallMilliseconds { get; init; } = 10_000;

    public int MaxCallDepth { get; init; } = 512;

    // all WebAssembly can address. a graph's module requests its stack and text size, fixed at start, never grows
    public uint MaxMemoryPages { get; init; } = 65536;

    // pending Delays and in-flight await work past which the script is warned
    public int WarnDelays { get; init; } = 1024;

    public int WarnAwaits { get; init; } = 64;
}
