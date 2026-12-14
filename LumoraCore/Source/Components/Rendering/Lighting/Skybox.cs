// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Helio.UI;
using Lumora.Core.Assets;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Components;

[ComponentCategory("Rendering")]
public class Skybox : ImplementableComponent, ICustomInspectorUI
{
    // a sky material wins over Cubemap, any other material is ignored and the cubemap shows
    public readonly AssetRef<MaterialAsset> Material;

    // nothing renders until it is set and loaded
    public readonly AssetRef<CubemapAsset> Cubemap;

    // degrees, for lining a panorama up with the world
    [Range(-180f, 180f, "0.0")]
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> Rotation;

    // 1 draws the cubemap as authored
    [Range(0f, 8f, "0.00")]
    public readonly Sync<float> Exposure;

    // higher wins, ties go to the lower RefID
    public readonly Sync<int> Priority;

    // off uses AmbientColor, cheaper and more predictable for interiors
    [Group("Ambient")]
    public readonly Sync<bool> AmbientFromSky;

    // used when AmbientFromSky is off
    public readonly Sync<color> AmbientColor;

    [Range(0f, 4f, "0.00")]
    public readonly Sync<float> AmbientEnergy;

    [Group("Reflections")]
    public readonly Sync<bool> ReflectionsFromSky;

    // fog drawn under this sky. off leaves it out entirely
    [Group("Fog")]
    public readonly Sync<bool> Fog;

    public readonly Sync<color> FogColor;

    // how thick it gets with distance, used when FogByDistance is off
    [Range(0f, 1f, "0.000")]
    public readonly Sync<float> FogDensity;

    // on, fog fills in from FogStart to FogEnd instead of thickening by density
    public readonly Sync<bool> FogByDistance;

    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> FogStart;

    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> FogEnd;

    private static readonly Dictionary<World, List<Skybox>> _registry = new();
    private static readonly object _registryLock = new();

    private bool _isActive;
    private bool _registered;

    public bool IsActiveSkybox => _isActive;

    public ISkyboxMaterial? SkyMaterial => Material.Target as ISkyboxMaterial;

    public Skybox()
    {
        Material = new AssetRef<MaterialAsset>(this);
        Cubemap = new AssetRef<CubemapAsset>(this);
        Rotation = new Sync<float>(this, 0f);
        Exposure = new Sync<float>(this, 1f);
        Priority = new Sync<int>(this, 0);
        AmbientFromSky = new Sync<bool>(this, true);
        AmbientColor = new Sync<color>(this, new color(0.32f, 0.36f, 0.42f, 1f));
        AmbientEnergy = new Sync<float>(this, 1f);
        ReflectionsFromSky = new Sync<bool>(this, true);
        Fog = new Sync<bool>(this, false);
        FogColor = new Sync<color>(this, new color(0.5f, 0.5f, 0.5f, 1f));
        FogDensity = new Sync<float>(this, 0.01f);
        FogByDistance = new Sync<bool>(this, false);
        FogStart = new Sync<float>(this, 0f);
        FogEnd = new Sync<float>(this, 300f);
    }

    public override void OnStart()
    {
        base.OnStart();
        Register();
    }

    public override void OnDestroy()
    {
        Unregister();
        base.OnDestroy();
    }

    public override void OnChanges()
    {
        base.OnChanges();
        Resolve(World);
    }

    [SyncMethod]
    public void MakeActive()
    {
        int highest = int.MinValue;
        foreach (var other in Snapshot(World))
        {
            if (other != this && other.Priority.Value > highest)
                highest = other.Priority.Value;
        }

        if (highest != int.MinValue && Priority.Value <= highest)
            Priority.Value = highest + 1;

        Resolve(World);
    }

    private void Register()
    {
        var world = World;
        if (world == null || _registered)
            return;

        lock (_registryLock)
        {
            if (!_registry.TryGetValue(world, out var list))
                _registry[world] = list = new List<Skybox>();
            list.Add(this);
        }
        _registered = true;
        Resolve(world);
    }

    private void Unregister()
    {
        var world = World;
        if (!_registered)
            return;
        _registered = false;

        lock (_registryLock)
        {
            if (world != null && _registry.TryGetValue(world, out var list))
            {
                list.Remove(this);
                if (list.Count == 0)
                    _registry.Remove(world);
            }
        }

        if (_isActive)
        {
            _isActive = false;
            // hook is already tearing down for this one. the successor still must get notified to claim the environment
            Resolve(world);
        }
    }

    public static Skybox? ActiveIn(World? world)
    {
        foreach (var candidate in Snapshot(world))
        {
            if (candidate._isActive && !candidate.IsDestroyed)
                return candidate;
        }
        return null;
    }

    // sky radiance as nine linear RGB SH coefficients, tint and exposure applied
    // null for an atmosphere sky or one whose image hasn't loaded
    public SphericalHarmonicsL2? Radiance()
    {
        CubemapAsset? cube = null;
        float exposure = Exposure.Value;
        var tint = new float3(1f, 1f, 1f);
        switch (SkyMaterial)
        {
            // drawn by a shader with no picture, its light is the same function the shader draws - xlinka
            case SkyGradientMaterial gradient:
                return gradient.Radiance();
            case PanoramaMaterial picture when picture.Cubemap.Target != null:
                cube = picture.Cubemap.Asset;
                exposure *= picture.Exposure.Value;
                var t = picture.Tint.Value;
                tint = new float3(ColorSpace.GammaToLinear(t.r), ColorSpace.GammaToLinear(t.g), ColorSpace.GammaToLinear(t.b));
                break;
            case null:
                cube = Cubemap.Asset;
                break;
        }
        if (cube?.Radiance is not { } radiance)
            return null;
        var scale = tint * exposure;
        for (int i = 0; i < SphericalHarmonicsL2.Count; i++)
            radiance[i] = radiance[i] * scale;
        return radiance;
    }

    private static Skybox[] Snapshot(World? world)
    {
        if (world == null)
            return System.Array.Empty<Skybox>();
        lock (_registryLock)
        {
            return _registry.TryGetValue(world, out var list) ? list.ToArray() : System.Array.Empty<Skybox>();
        }
    }

    // flag only skyboxes whose state flipped, marking every skybox re-enters the change queue and spins
    private static void Resolve(World? world)
    {
        var all = Snapshot(world);
        if (all.Length == 0)
            return;

        Skybox? winner = null;
        foreach (var candidate in all)
        {
            if (candidate.IsDestroyed || !candidate.Enabled || candidate.Slot == null || !candidate.Slot.IsActive)
                continue;
            if (winner == null || Outranks(candidate, winner))
                winner = candidate;
        }

        foreach (var candidate in all)
        {
            bool active = candidate == winner;
            if (candidate._isActive == active)
                continue;
            candidate._isActive = active;
            candidate.MarkChangeDirty();
        }
    }

    private static bool Outranks(Skybox candidate, Skybox current)
    {
        if (candidate.Priority.Value != current.Priority.Value)
            return candidate.Priority.Value > current.Priority.Value;
        return candidate.ReferenceID < current.ReferenceID;
    }

    public void BuildInspectorBody(UIBuilder ui)
    {
        InspectorStats.AddRow(ui, RenderingLocale.SkyActive, _isActive ? RenderingLocale.Yes : RenderingLocale.SkyOutranked);
        InspectorStats.AddRow(ui, RenderingLocale.SkyMaterial, Material.Target == null ? RenderingLocale.SkyNoMaterial
            : SkyMaterial != null ? Material.Target.GetType().Name : RenderingLocale.SkyNotSkyMaterial);

        var asset = Cubemap.Asset;
        InspectorStats.AddRow(ui, RenderingLocale.SkyCubemap, Cubemap.Target == null
            ? RenderingLocale.SkyNoCubemap
            : asset is { FaceSize: > 0 } ? RenderingLocale.SkyFaces(asset.FaceSize) : RenderingLocale.SkyNotLoaded);
        InspectorStats.AddRow(ui, RenderingLocale.SkyAmbient, AmbientFromSky.Value ? RenderingLocale.SkyFromSky : RenderingLocale.SkyFlatColor);
        InspectorStats.AddRow(ui, RenderingLocale.SkyReflections, ReflectionsFromSky.Value ? RenderingLocale.SkyFromSky : RenderingLocale.SkyProbesOnly);
    }
}
