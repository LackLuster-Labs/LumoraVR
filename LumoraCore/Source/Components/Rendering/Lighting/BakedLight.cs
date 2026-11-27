// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Components;

[ComponentCategory("Rendering/Lighting")]
public sealed class BakedLight : Component
{
    public static BakedLight? For(Light light)
    {
        foreach (var baked in light.Slot.GetComponents<BakedLight>())
            if (!baked.IsDestroyed && (baked.Light.Target ?? baked.Slot.GetComponent<Light>()) == light) return baked;
        return null;
    }

    public readonly SyncRef<Light> Light;
    public readonly SyncRef<BakedLighting> Lighting;
    public readonly Sync<BakedLightMode> Mode;
    public readonly Sync<bool> DynamicShadows;
    public readonly SyncRefList<BakedLighting> RequiredLighting;
    public bool HasBake
    {
        get
        {
            if (!Enabled.Value) return false;
            if (Lighting.Target is { IsReady: true }) return true;
            foreach (var volume in RequiredLighting) if (volume is { IsReady: true }) return true;
            return false;
        }
    }
    public bool AllMapsReady
    {
        get
        {
            if (!HasBake) return false;
            foreach (var volume in RequiredLighting) if (volume is not { IsReady: true }) return false;
            return true;
        }
    }

    public BakedLight()
    {
        Light = new(this);
        Lighting = new(this);
        Mode = new(this, BakedLightMode.Static);
        DynamicShadows = new(this, false);
        RequiredLighting = new(this);
    }

    public void Refresh() => (Light.Target ?? Slot.GetComponent<Light>())?.RunApplyChanges();
    public override void OnChanges() { base.OnChanges(); Refresh(); }
    public override void OnDestroy() { base.OnDestroy(); Refresh(); }
}
