// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components;

// One vertex per particle. Lit, Emission, CastShadows and particle roll have no effect.
[ComponentCategory("Rendering/Particles/Renderers")]
public sealed class ParticlePointRenderer : ParticleRendererBase
{
    [Group("Shape")]
    // only without a texture
    public readonly Sync<ParticlePointShape> Shape = new();

    public override void OnInit()
    {
        base.OnInit();
        Blend.Value = ParticleBlendMode.Additive;
        Shape.Value = ParticlePointShape.SoftDot;
    }
}
