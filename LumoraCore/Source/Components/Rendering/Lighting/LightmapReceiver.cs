// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Components;

// static geometry only, UV2 and the atlas rectangle save with the world
// LitByProbes still blocks and bounces light in the bake, it just gets no atlas space of its own - xlinka
[ComponentCategory("Rendering/Lighting")]
public sealed class LightmapReceiver : Component
{
    public readonly SyncRef<MeshRenderer> Renderer;
    public readonly SyncRef<BakedLighting> Lighting;
    public readonly Sync<int> AtlasSlice;
    public readonly Sync<float4> UVScaleOffset;
    public readonly SyncRef<Component> OriginalMesh;
    public readonly Sync<bool> LitByProbes;
    public readonly Sync<float> TexelScale;
    public readonly Sync<bool> UseMeshUV2;
    // probe light is taken where this slot stands, every piece of a split terrain shares one or they step - xlinka
    public readonly SyncRef<Slot> ProbePoint;
    // probes off, the environment's light alone when it has no lightmap - xlinka
    public readonly Sync<bool> IgnoreProbes;
    private MeshRenderer? _previous;

    public MeshRenderer? TargetRenderer => Renderer.Target ?? Slot.GetComponent<MeshRenderer>();

    // texel scale 0 is how the author asks for probes too - xlinka
    public bool ProbesOnly => LitByProbes.Value || !(TexelScale.Value > 0f);

    public float EffectiveScale => TexelScale.Value is > 0f and < 1000f ? TexelScale.Value : 1f;

    // OriginalMesh set means an earlier bake swapped in its unwrap, so the drawn mesh isnt the own uv2 one - xlinka
    public bool BakesOnOwnUV2 => UseMeshUV2.Value && OriginalMesh.Target == null;

    // the renderer hook asks on every pass, and every renderer passes each frame while a world loads. through
    // GetComponents that was two objects a call, 155 MB of garbage in one load of a 1143 renderer world -xlinka
    public static LightmapReceiver? For(MeshRenderer renderer)
    {
        var components = renderer.Slot.Components;
        for (int i = 0; i < components.Count; i++)
        {
            if (components[i] is LightmapReceiver receiver && !receiver.IsDestroyed && receiver.TargetRenderer == renderer)
                return receiver;
        }
        return null;
    }

    public LightmapReceiver()
    {
        Renderer = new(this);
        Lighting = new(this);
        AtlasSlice = new(this, 0);
        UVScaleOffset = new(this, new float4(1f, 1f, 0f, 0f));
        OriginalMesh = new(this);
        LitByProbes = new(this, false);
        TexelScale = new(this, 1f);
        UseMeshUV2 = new(this, false);
        ProbePoint = new(this);
        IgnoreProbes = new(this, false);
    }

    public void Refresh()
    {
        _previous?.RunApplyChanges();
        _previous = TargetRenderer;
        _previous?.RunApplyChanges();
    }

    public override void OnChanges() { base.OnChanges(); Refresh(); }
    public override void OnDestroy() { base.OnDestroy(); _previous?.RunApplyChanges(); }
}
