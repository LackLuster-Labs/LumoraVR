// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Simulation.Particles;
using Lumora.Simulation.Particles.Modules;

namespace Lumora.Core.Components;

// leaves the colour alone
[ComponentCategory("Rendering/Particles")]
public sealed class ParticleAlphaOverLifetime : ParticleModuleBase
{
    // 0 at birth to 1 at death
    public readonly SyncFieldList<float> Times = new();

    // alpha multiplier per key, one per Times entry
    public readonly SyncFieldList<float> Values = new();

    private readonly FloatCurve _curve = new();
    private int _lastRevision = -1;

    internal override ParticleSimModule CreateSimModule() => new AlphaOverLifetimeCurve();

    internal override void PushParameters(ParticleSimModule module)
    {
        ParticleCurveHelper.Rebuild(Times, Values, _curve, ref _lastRevision);
        ((AlphaOverLifetimeCurve)module).Curve = _curve;
    }
}
