// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Components;

// static geometry only; UV2 and the atlas rectangle persist with the world - xlinka
[ComponentCategory("Rendering/Lighting")]
public sealed class LightmapReceiver : Component
{
    public readonly SyncRef<MeshRenderer> Renderer;
    public readonly SyncRef<BakedLighting> Lighting;
    public readonly Sync<int> AtlasSlice;
    public readonly Sync<float4> UVScaleOffset;
    public readonly SyncRef<Component> OriginalMesh;
    private MeshRenderer? _previous;

    public MeshRenderer? TargetRenderer => Renderer.Target ?? Slot.GetComponent<MeshRenderer>();

    public static LightmapReceiver? For(MeshRenderer renderer)
    {
        foreach (var receiver in renderer.Slot.GetComponents<LightmapReceiver>())
            if (!receiver.IsDestroyed && receiver.TargetRenderer == renderer) return receiver;
        return null;
    }

    public LightmapReceiver()
    {
        Renderer = new(this);
        Lighting = new(this);
        AtlasSlice = new(this, 0);
        UVScaleOffset = new(this, new float4(1f, 1f, 0f, 0f));
        OriginalMesh = new(this);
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
