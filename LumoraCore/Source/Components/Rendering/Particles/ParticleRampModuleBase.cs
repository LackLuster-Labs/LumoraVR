// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Assets;
using Lumora.Simulation.Particles.Modules;

namespace Lumora.Core.Components;

// RandomRow chooses a ramp row per particle; each row is sampled left-to-right.
[ComponentCategory("Rendering/Particles")]
public abstract class ParticleRampModuleBase : ParticleModuleBase
{
    public readonly AssetRef<TextureAsset> Ramp = new();

    // row read, 0 = top, 1 = bottom
    [Range(0f, 1f)]
    public readonly Sync<float> Row = new();

    // each particle reads one random row picked at birth
    public readonly Sync<bool> RandomRow = new();

    private readonly ParticleImageReader _reader = new();

    public override void OnInit()
    {
        base.OnInit();
        Row.Value = 0.5f;
    }

    // until the picture has decoded the module passes the look through untouched
    protected void PushRamp(RampModuleBase module)
    {
        module.Ramp = _reader.Read(Ramp.Asset);
        module.Row = Row.Value;
        module.RandomRow = RandomRow.Value;
    }
}
