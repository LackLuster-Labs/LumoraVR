// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Assets;
using Lumora.Core.Math;
using Lumora.Core.Persistence;
using Lumora.Script;

namespace Lumora.Core.Components;

[ComponentCategory("Rendering")]
public class PlanarView : ImplementableComponent
{
    public enum ViewKind
    {
        Mirror,
        Portal
    }

    public readonly SyncRef<MeshRenderer> Renderer;

    [OldName("ReflectionTexture")]
    public readonly AssetRef<RenderTexture> ViewTexture;

    [Quantity(typeof(DistanceKind))]
    [OldName("PlaneOffset")]
    public readonly Sync<float> SurfaceOffset;
    [OldName("PlaneNormal")]
    public readonly Sync<float3> SurfaceNormal;

    [OldName("RenderMode")]
    public readonly Sync<ViewKind> Kind;

    // portal only, renders what the viewer would see standing at the target the way they stand at this one
    [OldName("PortalTarget")]
    public readonly SyncRef<Slot> Destination;

    // flag + value because a nullable enum has no save path here. off = the world's own sky
    [OldName("OverrideClear")]
    public readonly Sync<bool> OwnBackground;
    [OldName("Clear")]
    public readonly Sync<ClearMode> Background;
    [OldName("ClearColor")]
    public readonly Sync<color> BackgroundColor;

    // authored defaults, the panel overrides below are per viewer
    [OldName("DisablePerPixelLights")]
    public readonly Sync<bool> LightsOff;
    [OldName("DisableShadows")]
    public readonly Sync<bool> ShadowsOff;
    // shows the people in the room and nothing else, the panel's own choice wins on this machine
    public readonly Sync<bool> UsersOnly;

    [OldName("OverrideFarClip")]
    public readonly Sync<float?> FarClip;
    [OldName("OverrideNearClip")]
    public readonly Sync<float?> NearClip;

    // glass rect for the out-of-view skip. zero for any other shape, which renders whenever active and in range
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float2> SurfaceSize;
    // metres, 0 = any distance. a creator sets one on purpose
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> ActivationDistance;

    // per viewer panel settings, the synced fields above are the shared defaults
    public bool LocalRenderingEnabled { get; set; } = true;
    public int LocalResolution { get; set; }
    public float? LocalRenderDistance { get; set; }
    public bool? LocalDisableShadows { get; set; }
    public bool? LocalDisableLights { get; set; }
    private bool? _localUsersOnly;
    public bool LocalUsersOnly { get => _localUsersOnly ?? UsersOnly.Value; set => _localUsersOnly = value; }
    public bool ShadowsDisabled => LocalDisableShadows ?? ShadowsOff.Value;
    public bool LightsDisabled => LocalDisableLights ?? LightsOff.Value;
    // real backing size set by the renderer, zero while stopped
    public int2 LocalRenderedResolution { get; set; }
    public int LocalRenderedViews { get; set; }

    public PlanarView()
    {
        Renderer = new SyncRef<MeshRenderer>(this);
        ViewTexture = new AssetRef<RenderTexture>(this);
        SurfaceOffset = new Sync<float>(this, 0.001f);
        SurfaceNormal = new Sync<float3>(this, float3.Backward);
        Kind = new Sync<ViewKind>(this, ViewKind.Mirror);
        Destination = new SyncRef<Slot>(this);
        OwnBackground = new Sync<bool>(this, false);
        Background = new Sync<ClearMode>(this, ClearMode.Skybox);
        BackgroundColor = new Sync<color>(this, new color(0f, 0f, 0f, 1f));
        LightsOff = new Sync<bool>(this, false);
        ShadowsOff = new Sync<bool>(this, false);
        UsersOnly = new Sync<bool>(this, false);
        FarClip = new Sync<float?>(this, null);
        NearClip = new Sync<float?>(this, 0.01f);
        SurfaceSize = new Sync<float2>(this, float2.Zero);
        ActivationDistance = new Sync<float>(this, 0f);
    }

    // the old default cut a mirror to a dark slab past this, nobody chose it
    internal const float OldActivationDistance = 15f;

    // a save from before UsersOnly existed holds the old cut, it goes. a creator who set exactly 15 loses it, the value
    // alone cannot tell the two apart -xlinka
    public override void Load(DataTreeNode node, LoadControl control)
    {
        base.Load(node, control);
        if (!UsersOnly.ValueCameFromData && ActivationDistance.Value == OldActivationDistance)
            ActivationDistance.Value = 0f;
    }

    // world-space plane for gizmos and the panel, the hook reads the same plane off its node
    public void GetPlane(out float3 position, out float3 normal)
    {
        var n = SurfaceNormal.Value;
        if (n.LengthSquared < 1e-8f)
            n = float3.Backward;
        normal = Slot.LocalDirectionToGlobal(n).Normalized;
        position = Slot.GlobalPosition + normal * SurfaceOffset.Value;
    }

    public override void OnChanges()
    {
        base.OnChanges();
        KeepMaterialSamplingInStep();
    }

    // glass-aligned captures already match the quad UVs. screen-projected mirror captures need a horizontal flip,
    // portals don't. applies to restored materials too
    private void KeepMaterialSamplingInStep()
    {
        var renderer = Renderer.Target;
        if (renderer == null || renderer.IsDestroyed)
            return;

        bool mirror = Kind.Value == ViewKind.Mirror;
        bool surfaceSampling = mirror && this is Mirror;
        for (int i = 0; i < renderer.Materials.Count; i++)
        {
            if (renderer.Materials.GetElement(i).Target is MirrorMaterial material)
            {
                // runs on every peer, only a machine allowed to write these sets them and it replicates from there
                if (material.MirrorSampling.Value != (mirror && !surfaceSampling) && material.MirrorSampling.IsWriteAllowedQuietly())
                    material.MirrorSampling.Value = mirror && !surfaceSampling;
                if (material.SurfaceUVSampling.Value != surfaceSampling && material.SurfaceUVSampling.IsWriteAllowedQuietly())
                    material.SurfaceUVSampling.Value = surfaceSampling;
            }
        }
    }
}
