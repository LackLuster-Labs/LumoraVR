// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Assets;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Components;

// Binding any renderer disables the built-in draw. Each renderer adds an instanced draw; particles remain in system space.
[ComponentCategory("Rendering/Particles/Renderers")]
public abstract class ParticleRendererBase : Component
{
    public readonly SyncRef<ParticleSystem> System = new();

    [Group("Look")]
    // draws with this material as it is and skips the built-in shader, so Texture, Blend, Lit and the shapes do
    // nothing. particle colour reaches it as vertex colour
    public readonly AssetRef<MaterialAsset> Material = new();

    public readonly AssetRef<TextureAsset> Texture = new();

    public readonly Sync<ParticleBlendMode> Blend = new();

    public readonly Sync<bool> Lit = new();

    // multiplies every particle colour, alpha too
    public readonly Sync<colorHDR> Tint = new();

    // lit only, share of the colour that glows on top of the light
    public readonly Sync<float> Emission = new();

    // reads the system's flipbook frames when it has a ParticleFlipbook and this has a texture
    public readonly Sync<bool> UseFlipbook = new();

    [Group("Size")]
    public readonly Sync<float> SizeScale = new();

    // System = sizes in the system slot's units, scaled and squashed with it. World = metres, the slot's scale only
    // spreads the particles out, so a slot squashed flat never squashes what it draws -xlinka
    public readonly Sync<ParticleAxisSpace> SizeSpace = new();

    [Group("Order")]
    public readonly Sync<ParticleSortMode> Sort = new();

    // added to the system's RenderQueue. renderers on one system draw lowest first
    public readonly Sync<int> OrderOffset = new();

    public readonly Sync<bool> CastShadows = new();

    [Group("Screen Size")]
    // fractions of the view's height a particle is kept between however near or far it is, 0 = no bound. built-in
    // shader only, an authored material draws particles at their own size
    [Quantity(typeof(RatioKind))]
    public readonly Sync<float> MinScreenSize = new();

    [Quantity(typeof(RatioKind))]
    public readonly Sync<float> MaxScreenSize = new();

    private ParticleSystem? _registered;

    // bumped on any change, the hook reads settings again only when it moves
    public int Version { get; private set; }

    public override void OnInit()
    {
        base.OnInit();
        Tint.Value = colorHDR.White;
        SizeScale.Value = 1f;
        SizeSpace.Value = ParticleAxisSpace.System;
        UseFlipbook.Value = true;
    }

    public override void OnStart()
    {
        base.OnStart();
        Version++;
        Reregister();
    }

    public override void OnChanges()
    {
        base.OnChanges();
        Version++;
        Reregister();
    }

    private void Reregister()
    {
        var target = System.Target;
        if (ReferenceEquals(target, _registered))
            return;
        _registered?.UnregisterRenderer(this);
        _registered = target;
        _registered?.RegisterRenderer(this);
    }

    public override void OnDestroy()
    {
        _registered?.UnregisterRenderer(this);
        _registered = null;
        base.OnDestroy();
    }
}
