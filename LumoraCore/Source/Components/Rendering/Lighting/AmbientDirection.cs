// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Runtime.CompilerServices;
using Lumora.Core.Math;

namespace Lumora.Core.Components;

// which way the worlds ambient leans, weighed like a sun, godot gives a vertex stage no ambient harmonics - xlinka
public static class AmbientDirection
{
    // a sky picture or a probe capture lands without telling anyone, so it is read again after this many updates
    private const ulong ReadEvery = 30;

    // the linear band as light on a surface facing that way, 2/3 for the cosine lobe times the bands 0.4886
    private const float LinearBand = 0.3257350f;

    private sealed class Reading
    {
        public ulong ReadAt;
        public bool Read;
        public float3 Lean;
    }

    private static readonly ConditionalWeakTable<World, Reading> ByWorld = new();

    public static float3 Lean(World? world)
    {
        if (world == null)
            return float3.Zero;
        var reading = ByWorld.GetOrCreateValue(world);
        ulong now = world.Time.UpdateIndex;
        lock (reading)
        {
            if (!reading.Read || now - reading.ReadAt >= ReadEvery || now < reading.ReadAt)
            {
                reading.Read = true;
                reading.ReadAt = now;
                reading.Lean = Measure(world);
            }
            return reading.Lean;
        }
    }

    // an ambient lights own harmonics count though it lights flat, a flat ambient colour leans nowhere
    private static float3 Measure(World world)
    {
        if (AmbientLight.ActiveIn(world) is { } ambient && ambient.Harmonics.Value != default)
            return Linear(ambient.Harmonics.Value) * ambient.Intensity.Value;
        if (Skybox.ActiveIn(world) is { } sky && sky.AmbientFromSky.Value && sky.Radiance() is { } radiance)
            return Linear(radiance) * sky.AmbientEnergy.Value;
        return float3.Zero;
    }

    // coefficient 1 runs along y, 2 along z, 3 along x, the three channels averaged
    private static float3 Linear(in SphericalHarmonicsL2 sh)
    {
        float x = (sh.sh3.x + sh.sh3.y + sh.sh3.z) / 3f;
        float y = (sh.sh1.x + sh.sh1.y + sh.sh1.z) / 3f;
        float z = (sh.sh2.x + sh.sh2.y + sh.sh2.z) / 3f;
        var lean = new float3(x, y, z) * LinearBand;
        return float.IsFinite(lean.x) && float.IsFinite(lean.y) && float.IsFinite(lean.z) ? lean : float3.Zero;
    }
}
