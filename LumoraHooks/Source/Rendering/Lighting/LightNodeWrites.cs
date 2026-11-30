// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Runtime.CompilerServices;
using Godot;

namespace Lumora.Godot.Hooks;

// LightHook and ShadowBudget version their writes so mirror copies avoid reading every property each frame - xlinka
// untracked nodes return -1 and copy each frame, main thread only - xlinka
internal static class LightNodeWrites
{
    internal sealed class Counter
    {
        public int Version { get; private set; }

        public void Bump() => Version = (Version + 1) & int.MaxValue;
    }

    private static readonly ConditionalWeakTable<Light3D, Counter> Counters = new();

    public static Counter For(Light3D node) => Counters.GetValue(node, static _ => new Counter());

    public static void Touch(Light3D node) => For(node).Bump();

    public static int VersionOf(Light3D node) => Counters.TryGetValue(node, out var counter) ? counter.Version : -1;
}
