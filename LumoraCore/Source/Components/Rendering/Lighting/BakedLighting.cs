// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Linq;
using Helio.UI;
using Lumora.Core.Assets;
using Lumora.Core.Math;
using Lumora.Core.Security;

namespace Lumora.Core.Components;

[ComponentCategory("Rendering/Lighting")]
public sealed class BakedLighting : ImplementableComponent, ICustomInspectorUI, IInspectorActionHandler
{
    public readonly SyncRef<Slot> Scope;
    public readonly AssetRef<LightmapAsset> Data;
    public readonly Sync<LightmapQuality> Quality;
    public readonly Sync<float> TexelSize;
    public readonly Sync<int> Bounces;
    public readonly Sync<int> MaxAtlasSize;
    public readonly Sync<bool> Directional;
    public readonly Sync<bool> Interior;
    public readonly Sync<color> EnvironmentColor;
    public readonly Sync<float> EnvironmentEnergy;

    // imported atlases stay shared; the renderer converts their lighting convention - xlinka
    public readonly AssetRef<TextureAsset> ImportedColor;
    public readonly AssetRef<TextureAsset> ImportedDirection;
    public readonly AssetRef<TextureAsset> ImportedShadowMask;
    public readonly AssetRef<LightProbeAsset> ImportedProbes;
    public readonly Sync<LightmapEncoding> ImportedEncoding;
    public readonly Sync<bool> ImportedSrgb;
    public readonly Sync<float> DecodeMultiplier;
    public readonly Sync<float> DecodeExponent;
    public readonly Sync<int> ShadowMaskChannel;
    [HideInInspector] public readonly SyncRef<Slot> GeneratedAssets;

    public bool IsReady { get; private set; }
    public bool BakeRequested { get; private set; }
    public bool CancelRequested { get; private set; }
    public bool IsBaking { get; set; }
    public string Status { get; set; } = "No bake";
    public float Progress { get; set; }
    public Slot BakeScope => Scope.Target ?? Slot;

    public BakedLighting()
    {
        Scope = new(this);
        Data = new(this);
        Quality = new(this, LightmapQuality.Medium);
        TexelSize = new(this, 0.2f);
        Bounces = new(this, 3);
        MaxAtlasSize = new(this, 2048);
        Directional = new(this, true);
        Interior = new(this, false);
        EnvironmentColor = new(this, color.White);
        EnvironmentEnergy = new(this, 0.1f);
        ImportedColor = new(this);
        ImportedDirection = new(this);
        ImportedShadowMask = new(this);
        ImportedProbes = new(this);
        ImportedEncoding = new(this, LightmapEncoding.Linear);
        ImportedSrgb = new(this, false);
        DecodeMultiplier = new(this, 1f);
        DecodeExponent = new(this, 1f);
        ShadowMaskChannel = new(this, -1);
        GeneratedAssets = new(this);
    }

    public void RequestBake()
    {
        if (World?.IsAuthority != true || IsBaking || BakeRequested) return;
        if (!BakeScope.GetComponentsInChildren<LightmapReceiver>().Any(r => r.Lighting.Target == this)) MarkStaticScope();
        CancelRequested = false;
        BakeRequested = true;
        Status = "Waiting for renderer";
        RunApplyChanges();
    }

    public bool TakeBakeRequest()
    {
        bool requested = BakeRequested;
        BakeRequested = false;
        return requested;
    }

    public void MarkStaticScope()
    {
        if (World?.IsAuthority != true || IsBaking) return;
        foreach (var renderer in BakeScope.GetComponentsInChildren<MeshRenderer>().ToArray())
        {
            if (!CanMark(renderer)) continue;
            var receiver = LightmapReceiver.For(renderer);
            if (receiver?.Lighting.Target != null && receiver.Lighting.Target != this) continue;
            receiver ??= renderer.Slot.AttachComponent<LightmapReceiver>();
            receiver.Renderer.Target = renderer;
            receiver.Lighting.Target = this;
        }
        foreach (var light in BakeScope.GetComponentsInChildren<Light>().ToArray())
        {
            if (!CanMark(light)) continue;
            var baked = BakedLight.For(light);
            if (baked?.Lighting.Target != null && baked.Lighting.Target != this) continue;
            baked ??= light.Slot.AttachComponent<BakedLight>();
            baked.Light.Target = light;
            baked.Lighting.Target = this;
        }
    }

    // the wizard count and bake selection must use the same filter - xlinka
    public static bool CanMark(Component component)
    {
        if (component.IsDestroyed || !component.Enabled.Value || !component.Slot.IsActive) return false;
        if (component is MeshRenderer renderer && (renderer.GetType() != typeof(MeshRenderer) || renderer.PerSurfaceOrdering)) return false;
        var slot = component.Slot;
        return !WizardReach.Hidden(slot) && slot.GetComponentInParents<UserRoot>() == null
            && slot.GetComponentInParents<RigidBody>() == null && slot.GetComponentInParents<Canvas>() == null
            && WizardReach.Judge(slot, WizardReach.Of(slot), slot.World.LocalUser, ItemSeals.CountIn(slot.World) > 0,
                ItemSeals.AccountOf(slot.World.LocalUser), out _) == WizardSkip.None;
    }

    public void CancelBake()
    {
        if (World?.IsAuthority != true) return;
        CancelRequested = true;
        if (BakeRequested && !IsBaking)
        {
            BakeRequested = false;
            Status = "Bake cancelled; previous lighting retained";
        }
    }

    // world thread; readiness is local so downloading peers keep their real-time lights - xlinka
    public void SetReady(bool ready)
    {
        if (IsReady == ready) return;
        IsReady = ready;
        foreach (var receiver in BakeScope.GetComponentsInChildren<LightmapReceiver>())
            if (receiver.Lighting.Target == this) receiver.Refresh();
        foreach (var light in BakeScope.GetComponentsInChildren<BakedLight>())
            light.Refresh();
    }

    public void ClearBake()
    {
        if (World?.IsAuthority != true || IsBaking || BakeRequested) return;
        Data.Target = null;
        ImportedColor.Target = null;
        ImportedDirection.Target = null;
        ImportedShadowMask.Target = null;
        ImportedProbes.Target = null!;
        var generated = GeneratedAssets.Target;
        GeneratedAssets.Target = null;
        foreach (var receiver in BakeScope.GetComponentsInChildren<LightmapReceiver>())
        {
            if (receiver.Lighting.Target != this || receiver.OriginalMesh.Target == null) continue;
            var renderer = receiver.TargetRenderer;
            if (renderer?.Mesh.Target?.Slot == generated) renderer.Mesh.Target = receiver.OriginalMesh.Target;
            receiver.OriginalMesh.Target = null;
        }
        if (generated != null && !generated.IsDestroyed && generated.Parent == Slot)
            generated.DestroyPreservingAssets(Slot);
        SetReady(false);
        Status = "No bake";
        RunApplyChanges();
    }

    public void HandleInspectorAction(string argument)
    {
        if (argument == "bake") RequestBake();
        else if (argument == "mark") MarkStaticScope();
        else if (argument == "clear") ClearBake();
        else if (argument == "cancel") CancelBake();
        else if (argument == "wizard") LightBakingWizard.Spawn(World, lighting: this);
    }

    public void BuildInspectorBody(UIBuilder ui)
    {
        InspectorStats.AddRow(ui, "Baked lighting", Status);
        InspectorStats.AddRow(ui, "Bake scope", BakeScope.Name.Value);
        if (IsBaking) InspectorStats.AddRow(ui, "Progress", $"{Progress:P0}");
        InspectorUI.RelayButton(ui, this, "bake", "Bake static lighting", 0f);
        InspectorUI.RelayButton(ui, this, "wizard", "Open baking wizard", 0f);
        InspectorUI.RelayButton(ui, this, "mark", "Mark static geometry and lights in scope", 0f);
        InspectorUI.RelayButton(ui, this, "cancel", "Cancel bake", 0f);
        InspectorUI.RelayButton(ui, this, "clear", "Clear bake", 0f);
    }

    public override void OnDestroy()
    {
        CancelRequested = true;
        SetReady(false);
        base.OnDestroy();
    }
}
