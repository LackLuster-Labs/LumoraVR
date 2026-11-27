// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Simulation.Particles;
using Lumora.Simulation.Particles.Modules;

namespace Lumora.Core.Components;

// stops are parallel lists Times and Colors, a colour with no matching time is ignored
[ComponentCategory("Rendering/Particles")]
public sealed class ParticleColorGradient : ParticleModuleBase
{
    // 0 at birth to 1 at death
    public readonly SyncFieldList<float> Times = new();

    // one per Times entry
    public readonly SyncFieldList<colorHDR> Colors = new();

    private readonly ColorGradient _gradient = new();
    private int _lastRevision = -1;

    internal override ParticleSimModule CreateSimModule() => new ColorOverLifetimeGradient();

    internal override void PushParameters(ParticleSimModule module)
    {
        ParticleCurveHelper.RebuildGradient(Times, Colors, _gradient, ref _lastRevision);
        ((ColorOverLifetimeGradient)module).Gradient = _gradient;
    }
}
