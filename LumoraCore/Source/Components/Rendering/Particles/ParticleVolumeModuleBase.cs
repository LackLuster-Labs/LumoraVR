// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Assets;
using Lumora.Core.Math;
using Lumora.Script;
using Lumora.Simulation.Particles.Modules;

namespace Lumora.Core.Components;

// Size defines a centered box in slot space. Legacy Columns x Rows slice sheets remain readable while Texture is empty; new sheets use SlicedVolumeTexture.
[ComponentCategory("Rendering/Particles")]
public abstract class ParticleVolumeModuleBase : ParticleModuleBase
{
    public readonly AssetRef<VolumeTextureAsset> Texture = new();

    public readonly Sync<VolumeFilter> Filter = new();

    [Group("Box")]
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float3> Size = new();

    public readonly Sync<ParticleImageWrap> Wrap = new();

    [HideInInspector]
    public readonly AssetRef<TextureAsset> Volume = new();

    [HideInInspector]
    public readonly Sync<int> Columns = new();

    [HideInInspector]
    public readonly Sync<int> Rows = new();

    // 0 = every tile
    [HideInInspector]
    public readonly Sync<int> Slices = new();

    private readonly VolumeSheetReader _sheet = new();

    public override void OnInit()
    {
        base.OnInit();
        Columns.Value = 8;
        Rows.Value = 8;
        Slices.Value = 0;
        Size.Value = float3.One;
        Wrap.Value = ParticleImageWrap.Clamp;
    }

    protected void PushVolume(VolumeModuleBase module)
    {
        if (Texture.Target != null)
        {
            _sheet.Forget();
            module.Volume = Texture.Asset?.Texels;
        }
        else
        {
            module.Volume = _sheet.Read(Volume.Asset, Columns.Value, Rows.Value, Slices.Value);
        }
        module.Wrap = Wrap.Value;
        module.Filter = Filter.Value;

        var size = Size.Value;
        var box = float4x4.TRS(float3.Zero, floatQ.Identity, new float3(Safe(size.x), Safe(size.y), Safe(size.z)));
        module.VolumeToSimulation = module.Simulation.WorldToSimulation * Slot.LocalToWorld * box;
    }

    private static float Safe(float extent) => global::System.MathF.Abs(extent) > 1e-6f ? extent : 1e-6f;
}
