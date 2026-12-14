// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;
using Lumora.Core.Components.Utility;
using Lumora.Script;

namespace Lumora.Core.Components.Variables;

// one reference anywhere inside the sphere, a ZoneReferenceDriver of the same name picks it up. refs dont blend so the
// blend distance only decides which of two overlapping zones of one priority wins, the deeper one
[ComponentCategory("Data/Variables")]
[ComponentGenericTypes(GenericTypeGroup.WorldElements)]
public class SphereReferenceZone<T> : ValueZone<T> where T : class, IWorldElement
{
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> Radius;

    // how far inside the edge a point has to be for full weight
    public readonly Sync<float> BlendDistance;

    public readonly Sync<ZoneBlendMode> BlendMode;

    public readonly SyncRef<T> Reference;

    public SphereReferenceZone()
    {
        Radius = new Sync<float>(this, 0.5f);
        BlendDistance = new Sync<float>(this, 0f);
        BlendMode = new Sync<ZoneBlendMode>(this, ZoneBlendMode.Ratio);
        Reference = new SyncRef<T>(this);
    }

    protected override bool SampleLocal(in float3 localPoint, out T value, out float weight)
    {
        float radius = MathF.Abs(Radius.Value);
        float distance = localPoint.Length;
        if (!(distance <= radius))
        {
            value = null!;
            weight = 0f;
            return false;
        }

        float normalized = radius > 0f ? distance / radius : 0f;
        weight = BlendMode.Value == ZoneBlendMode.Absolute
            ? Weight(radius - distance, BlendDistance.Value)
            : Weight(1f - normalized, BlendDistance.Value);
        value = Reference.Target;
        return true;
    }
}
