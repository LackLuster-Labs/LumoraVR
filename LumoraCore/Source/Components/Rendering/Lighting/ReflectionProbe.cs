// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Lumora.Core.Math;
using Lumora.Core.Components.Meshes;
using Lumora.Script;

namespace Lumora.Core.Components;

// a bake is six scene renders so Always is six EVERY FRAME on top of the ordinary one, expensive as fuck
// a capture is lit by this machines current lighting so a far room comes out dark. FromCubemap renders no scene
// -xlinka
[ComponentCategory("Rendering")]
public class ReflectionProbe : ImplementableComponent, ICustomInspectorUI, IInspectorActionHandler
{
    // local units, centred on the slot
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float3> Size;

    // moves the capture point away from the box centre without moving the box
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float3> OriginOffset;

    // see ProbeUpdateMode before reaching for Always
    public readonly Sync<ProbeUpdateMode> UpdateMode;

    [Range(0f, 4f, "0.00")]
    public readonly Sync<float> Intensity;

    // reprojects the cubemap onto the box so reflections land where the wall is, not at infinity
    // right for rooms and corridors, wrong for open ground
    public readonly Sync<bool> BoxProjection;

    // treats the box as an enclosed space, the sky stops leaking in and AmbientMode takes over ambient light inside
    // it
    public readonly Sync<bool> Interior;

    [Range(0f, 10f, "0.00")]
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> BlendDistance;

    // smaller is cheaper
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> MaxDistance;

    // 0 keeps the renderer default
    public readonly Sync<int> CullMask;

    // captures the sky and nothing in the world, a fallback for everything outside the room probes
    public readonly Sync<bool> SkyOnly;

    // roughly doubles what a bake costs
    public readonly Sync<bool> CaptureShadows;

    // only meaningful with Interior set
    [Group("Interior ambient")]
    public readonly Sync<ProbeAmbientMode> AmbientMode;

    public readonly Sync<color> AmbientColor;

    [Range(0f, 4f, "0.00")]
    public readonly Sync<float> AmbientEnergy;

    [HideInInspector]
    public readonly Sync<int> BakeGeneration;

    // chrome ball at the capture point, shows whether the probe caught the room, the sky or grey nothing
    // local, never saved or sent
    public readonly Sync<bool> DebugVisual;

    // for FromCubemap. unset or still loading, the probe captures the scene once so it's never empty
    public readonly Lumora.Core.Assets.AssetRef<Lumora.Core.Assets.CubemapAsset> Cubemap;

    // a Once probe rebakes when these change, changes close together make one bake a second
    [OldName("ChangesSources")]
    public readonly SyncRefList<IWorldElement> RebakeOnChange;

    private const float ChangeBakeSpacing = 1f;
    private readonly System.Collections.Generic.List<IChangeable> _watched = new();
    private System.Action<IChangeable>? _sourceChanged;
    private bool _rebakeAsked;
    private bool _rebakeQueued;
    private double _rebakedAt = double.NegativeInfinity;

    // local capture point radiance, only refreshed while something asked for it recently and never saved or synced
    private sealed class CapturedLight
    {
        public readonly SphericalHarmonicsL2 Radiance;

        public CapturedLight(in SphericalHarmonicsL2 radiance) => Radiance = radiance;
    }

    private const long LightAskLastsMs = 5000;
    private CapturedLight? _capturedLight;
    private long _lightAskedAt;

    public SphericalHarmonicsL2? CapturedRadiance => System.Threading.Volatile.Read(ref _capturedLight)?.Radiance;

    public bool CapturedLightWanted
    {
        get
        {
            long asked = System.Threading.Volatile.Read(ref _lightAskedAt);
            return asked > 0 && System.Environment.TickCount64 - asked < LightAskLastsMs;
        }
    }

    public void AskForCapturedLight() => System.Threading.Volatile.Write(ref _lightAskedAt, System.Math.Max(1L, System.Environment.TickCount64));

    // any thread
    public void SetCapturedRadiance(in SphericalHarmonicsL2 radiance)
        => System.Threading.Volatile.Write(ref _capturedLight, new CapturedLight(radiance));

    public ReflectionProbe()
    {
        Size = new Sync<float3>(this, new float3(10f, 10f, 10f));
        OriginOffset = new Sync<float3>(this, float3.Zero);
        UpdateMode = new Sync<ProbeUpdateMode>(this, ProbeUpdateMode.Once);
        Intensity = new Sync<float>(this, 1f);
        BoxProjection = new Sync<bool>(this, false);
        Interior = new Sync<bool>(this, false);
        BlendDistance = new Sync<float>(this, 1f);
        MaxDistance = new Sync<float>(this, 0f);
        CullMask = new Sync<int>(this, 0);
        SkyOnly = new Sync<bool>(this, false);
        CaptureShadows = new Sync<bool>(this, false);
        AmbientMode = new Sync<ProbeAmbientMode>(this, ProbeAmbientMode.Environment);
        AmbientColor = new Sync<color>(this, new color(0f, 0f, 0f, 1f));
        AmbientEnergy = new Sync<float>(this, 1f);
        BakeGeneration = new Sync<int>(this, 0);
        DebugVisual = new Sync<bool>(this, false);
        Cubemap = new Lumora.Core.Assets.AssetRef<Lumora.Core.Assets.CubemapAsset>(this);
        RebakeOnChange = new SyncRefList<IWorldElement>(this);
    }

    private const string DebugSphereName = "ProbeDebugSphere";

    public override void OnChanges()
    {
        base.OnChanges();
        SyncDebugVisual();
        WatchRebakeSources();
        RebakeIfAsked();
    }

    private void WatchRebakeSources()
    {
        _sourceChanged ??= _ =>
        {
            _rebakeAsked = true;
            MarkChangeDirty();
        };
        for (int i = _watched.Count - 1; i >= 0; i--)
        {
            var watched = _watched[i];
            if (watched.IsDestroyed || !Lists(watched))
            {
                watched.Changed -= _sourceChanged;
                _watched.RemoveAt(i);
            }
        }
        foreach (var entry in RebakeOnChange)
        {
            if (entry is IChangeable source && !source.IsDestroyed && !ReferenceEquals(source, this) && !_watched.Contains(source))
            {
                source.Changed += _sourceChanged;
                _watched.Add(source);
            }
        }
    }

    private bool Lists(IChangeable source)
    {
        foreach (var entry in RebakeOnChange)
        {
            if (ReferenceEquals(entry, source))
                return true;
        }
        return false;
    }

    // only the authority counts bakes, so a change seen on every peer bakes once
    private void RebakeIfAsked()
    {
        if (!_rebakeAsked || World is not { IsAuthority: true } world || UpdateMode.Value != ProbeUpdateMode.Once)
        {
            _rebakeAsked = false;
            return;
        }
        double wait = _rebakedAt + ChangeBakeSpacing - world.TotalTime;
        if (wait > 0)
        {
            if (!_rebakeQueued)
            {
                _rebakeQueued = true;
                RunInSeconds((float)wait, () =>
                {
                    _rebakeQueued = false;
                    if (!IsDestroyed)
                        MarkChangeDirty();
                });
            }
            return;
        }
        _rebakeAsked = false;
        _rebakedAt = world.TotalTime;
        Rebake();
    }

    private void SyncDebugVisual()
    {
        if (Slot == null || Slot.IsDestroyed)
            return;
        var existing = Slot.FindChild(DebugSphereName, recursive: false);
        if (!DebugVisual.Value)
        {
            existing?.Destroy();
            return;
        }
        if (existing == null || existing.IsDestroyed)
        {
            existing = Slot.AddLocalSlot(DebugSphereName);
            var mesh = existing.AttachComponent<SphereMesh>();
            mesh.Radius.Value = 0.15f;
            mesh.Segments.Value = 64;
            mesh.Rings.Value = 32;
            // fully metallic and smooth so it shows only what the probe captured
            var material = existing.AttachComponent<Lumora.Core.Assets.LitMaterial>();
            material.BaseColor.Value = colorHDR.White;
            material.Metallic.Value = 1f;
            material.Smoothness.Value = 1f;
            var renderer = existing.AttachComponent<MeshRenderer>();
            renderer.Mesh.Target = mesh;
            renderer.Material.Target = material;
            renderer.ShadowCastMode.Value = ShadowCastMode.Off;
            // preview takes probe lighting but must never show up in a capture
            existing.AttachComponent<RenderLayerOverride>().Layer.Value = 1 << 2;
        }
        existing.LocalPosition.Value = OriginOffset.Value;
    }

    public void HandleInspectorAction(string argument)
    {
        switch (argument)
        {
            case "rebake":
                Rebake();
                break;
            case "debug":
                DebugVisual.Value = !DebugVisual.Value;
                break;
            case "live":
                UpdateMode.Value = UpdateMode.Value == ProbeUpdateMode.Always
                    ? ProbeUpdateMode.Once : ProbeUpdateMode.Always;
                break;
        }
    }

    public override void OnDestroy()
    {
        foreach (var watched in _watched)
            watched.Changed -= _sourceChanged;
        _watched.Clear();
        Slot?.FindChild(DebugSphereName, recursive: false)?.Destroy();
        base.OnDestroy();
    }

    // a Once probe holds its first bake so anything that changes the room has to call this
    [SyncMethod]
    public void Rebake()
    {
        BakeGeneration.Value++;
    }

    public static ReflectionProbe? CreateForBounds(Slot slot, float padding = 0.5f)
    {
        if (slot == null || slot.IsDestroyed)
            return null;
        if (!SlotBoundsHelper.TryComputeWorldBounds(slot, out var bounds))
            return null;

        var probeSlot = slot.AddSlot("ReflectionProbe");
        probeSlot.GlobalPosition = bounds.Center;
        probeSlot.GlobalRotation = floatQ.Identity;

        var probe = probeSlot.AttachComponent<ReflectionProbe>();

        // box is in the probe slot's local space, a scaled parent would stretch it otherwise
        var scale = probeSlot.GlobalScale;
        var size = bounds.Size + new float3(padding * 2f, padding * 2f, padding * 2f);
        probe.Size.Value = new float3(
            size.x / SafeScale(scale.x),
            size.y / SafeScale(scale.y),
            size.z / SafeScale(scale.z));
        return probe;
    }

    private static float SafeScale(float value)
    {
        float magnitude = value < 0f ? -value : value;
        return magnitude < 1e-4f ? 1f : magnitude;
    }

    public void BuildInspectorBody(UIBuilder ui)
    {
        InspectorStats.AddRow(ui, RenderingLocale.ProbeRow, EngineSettings.ReflectionsEnabled
            ? RenderingLocale.ProbeOn
            : RenderingLocale.ProbeOffInSettings);
        InspectorStats.AddRow(ui, RenderingLocale.ProbeFaceSize, RenderingLocale.ProbeFaceSizeFixed);
        InspectorStats.AddRow(ui, RenderingLocale.ProbeCost, UpdateMode.Value switch
        {
            ProbeUpdateMode.Always => RenderingLocale.ProbeCostAlways,
            ProbeUpdateMode.FromCubemap => RenderingLocale.ProbeCostCubemap(BakeGeneration.Value),
            _ => RenderingLocale.ProbeCostBake(BakeGeneration.Value),
        });
        if (UpdateMode.Value == ProbeUpdateMode.FromCubemap)
            InspectorStats.AddRow(ui, RenderingLocale.ProbeCubemap, Cubemap.Target == null
                ? RenderingLocale.ProbeNoCubemap
                : Cubemap.Asset is { FaceSize: > 0 } asset
                    ? asset.IsHdr ? RenderingLocale.ProbeFacesHdr(asset.FaceSize) : RenderingLocale.ProbeFaces(asset.FaceSize)
                    : RenderingLocale.ProbeCubemapLoading);
        InspectorUI.RelayButton(ui, this, "rebake", RenderingLocale.ProbeRebake, 0f);
        InspectorUI.RelayButton(ui, this, "live", UpdateMode.Value == ProbeUpdateMode.Always
            ? RenderingLocale.ProbeLiveOn : RenderingLocale.ProbeLiveOff, 0f);
        InspectorUI.RelayButton(ui, this, "debug", DebugVisual.Value ? RenderingLocale.ProbeHideBall : RenderingLocale.ProbeShowBall, 0f);
    }
}
