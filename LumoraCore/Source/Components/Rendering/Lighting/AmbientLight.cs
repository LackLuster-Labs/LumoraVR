// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Helio.UI;
using Lumora.Core.Assets;
using Lumora.Core.Math;

namespace Lumora.Core.Components;

// nine SH coefficients of linear RGB. as the worlds ambient its a flat light of the coefficients average -xlinka
[ComponentCategory("Rendering")]
public class AmbientLight : ImplementableComponent, ICustomInspectorUI
{
    public readonly Sync<SphericalHarmonicsL2> Harmonics;

    [Range(0f, 4f, "0.00")]
    public readonly Sync<float> Intensity;

    // higher wins, ties go to the lower RefID
    public readonly Sync<int> Priority;

    private static readonly Dictionary<World, List<AmbientLight>> _registry = new();
    private static readonly object _registryLock = new();

    private bool _isActive;
    private bool _registered;

    public bool IsActiveAmbient => _isActive;

    public AmbientLight()
    {
        Harmonics = new Sync<SphericalHarmonicsL2>(this, default);
        Intensity = new Sync<float>(this, 1f);
        Priority = new Sync<int>(this, 0);
    }

    // linear RGB, never negative
    public float3 AverageLight
    {
        get
        {
            var average = CubemapHarmonics.Average(Harmonics.Value) * Intensity.Value;
            return new float3(System.Math.Max(average.x, 0f), System.Math.Max(average.y, 0f), System.Math.Max(average.z, 0f));
        }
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
                _registry[world] = list = new List<AmbientLight>();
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
            Resolve(world);
        }
    }

    // the one this world shows, for a bake reading the world's ambient - xlinka
    public static AmbientLight? ActiveIn(World? world)
    {
        foreach (var candidate in Snapshot(world))
            if (candidate._isActive && !candidate.IsDestroyed)
                return candidate;
        return null;
    }

    private static AmbientLight[] Snapshot(World? world)
    {
        if (world == null)
            return System.Array.Empty<AmbientLight>();
        lock (_registryLock)
            return _registry.TryGetValue(world, out var list) ? list.ToArray() : System.Array.Empty<AmbientLight>();
    }

    // notify only those whose state flipped, or this spins through the change queue
    private static void Resolve(World? world)
    {
        var all = Snapshot(world);
        AmbientLight? winner = null;
        foreach (var candidate in all)
        {
            if (candidate.IsDestroyed || !candidate.Enabled || candidate.Slot == null || !candidate.Slot.IsActive)
                continue;
            if (winner == null || candidate.Priority.Value > winner.Priority.Value
                || (candidate.Priority.Value == winner.Priority.Value && candidate.ReferenceID < winner.ReferenceID))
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

    public void BuildInspectorBody(UIBuilder ui)
    {
        var light = AverageLight;
        InspectorStats.AddRow(ui, RenderingLocale.AmbientActive, _isActive ? RenderingLocale.Yes : RenderingLocale.AmbientOutranked);
        InspectorStats.AddRow(ui, RenderingLocale.AverageLight,
            RenderingLocale.Linear(light.x.ToString("0.000"), light.y.ToString("0.000"), light.z.ToString("0.000")));
    }
}
