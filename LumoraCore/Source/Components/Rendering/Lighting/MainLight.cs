// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Lumora.Core.Math;

namespace Lumora.Core.Components;

// brightest directional light per world for a vertex stage, godot only hands lights to light() - xlinka
public static class MainLight
{
    private sealed class WorldLights
    {
        public readonly List<Light> All = new();
        public ulong PickedAt = ulong.MaxValue;
        public bool Found;
        public float3 Toward;
        public float Strength;
    }

    private static readonly ConditionalWeakTable<World, WorldLights> ByWorld = new();

    internal static void Track(Light light)
    {
        if (light.World is not { } world)
            return;
        var lights = ByWorld.GetOrCreateValue(world);
        lock (lights)
        {
            if (!lights.All.Contains(light))
                lights.All.Add(light);
            lights.PickedAt = ulong.MaxValue;
        }
    }

    internal static void Untrack(Light light)
    {
        if (light.World is not { } world || !ByWorld.TryGetValue(world, out var lights))
            return;
        lock (lights)
        {
            lights.All.Remove(light);
            lights.PickedAt = ulong.MaxValue;
        }
    }

    // world space toward the light, false when the world has no directional light that is on
    public static bool TryToward(World? world, out float3 toward) => TryToward(world, out toward, out _);

    // strength is its intensity times the linear luminance of its colour
    public static bool TryToward(World? world, out float3 toward, out float strength)
    {
        toward = float3.Zero;
        strength = 0f;
        if (world == null || !ByWorld.TryGetValue(world, out var lights))
            return false;
        ulong now = world.Time.UpdateIndex;
        lock (lights)
        {
            if (lights.PickedAt != now)
            {
                lights.PickedAt = now;
                lights.Found = Pick(lights.All, out lights.Toward, out lights.Strength);
            }
            toward = lights.Toward;
            strength = lights.Strength;
            return lights.Found;
        }
    }

    private static bool Pick(List<Light> all, out float3 toward, out float linear)
    {
        toward = float3.Zero;
        linear = 0f;
        float best = 0f;
        for (int i = all.Count - 1; i >= 0; i--)
        {
            var light = all[i];
            if (light.IsDestroyed)
            {
                all.RemoveAt(i);
                continue;
            }
            if (light.Type.Value != LightType.Directional || !light.Enabled.Value || light.Slot is not { IsActive: true } slot)
                continue;
            var c = light.LightColor.Value;
            float strength = light.Intensity.Value * (0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b);
            if (!(strength > best))
                continue;
            best = strength;
            linear = light.Intensity.Value * (0.2126f * ColorSpace.GammaToLinear(c.r) + 0.7152f * ColorSpace.GammaToLinear(c.g)
                + 0.0722f * ColorSpace.GammaToLinear(c.b));
            // shines down its slots -Z with the offset applied so the light sits along +Z
            toward = slot.GlobalRotation * light.RotationOffset.Value * float3.Forward;
        }
        return best > 0f;
    }
}
