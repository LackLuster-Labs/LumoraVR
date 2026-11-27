// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Assets;

namespace Lumora.Core.Components;

[ComponentCategory("Rendering/Particles/Renderers")]
public sealed class ParticleMeshRenderer : ParticleRendererBase
{
    [Group("Mesh")]
    // a mesh asset or a procedural mesh component, drawn at its own size times the particle size. empty draws balls
    public readonly SyncRef<Component> Mesh = new();

    public readonly Sync<ParticleMeshAlignment> Alignment = new();

    public readonly Sync<bool> DoubleSided = new();

    // a provider decodes fuck all at zero references and a SyncRef counts none, so this one holds it -xlinka
    private sealed class MeshPin : IAssetRef
    {
        public IAssetProvider Target { get; set; } = null!;
        public ParticleMeshRenderer? Owner;

        public void AssetUpdated() => Owner?.MeshArrived();
    }

    private MeshPin? _pin;

    public override void OnInit()
    {
        base.OnInit();
        Blend.Value = ParticleBlendMode.Opaque;
        Lit.Value = true;
        Alignment.Value = ParticleMeshAlignment.Rotation;
    }

    public override void OnStart()
    {
        base.OnStart();
        Pin();
    }

    public override void OnChanges()
    {
        base.OnChanges();
        Pin();
    }

    public override void OnDestroy()
    {
        Release();
        base.OnDestroy();
    }

    internal int MeshVersion { get; private set; }

    private void MeshArrived() => MeshVersion++;

    private void Pin()
    {
        var provider = Mesh.Target as IAssetProvider;
        if (ReferenceEquals(provider, _pin?.Target))
            return;
        Release();
        if (provider == null)
            return;
        _pin = new MeshPin { Target = provider, Owner = this };
        provider.ReferenceSet(_pin);
    }

    private void Release()
    {
        if (_pin == null)
            return;
        if (_pin.Target is Component { IsDestroyed: false })
            _pin.Target.ReferenceFreed(_pin);
        _pin.Owner = null;
        _pin = null;
    }
}
