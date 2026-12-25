// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Helio.UI;

namespace Lumora.Core.Components;

// a world's own grade over everything its visitors see, the curve, exposure and colour. the defaults change nothing,
// one per world draws (highest Priority, ties to the lower RefID, someone's own only while the world allows people's
// effects), zones go on top of it and a viewer can turn world post processing off in the graphics settings - xlinka
[ComponentCategory("Rendering/Post Processing")]
public class PostProcessing : ImplementableComponent, ICustomInspectorUI
{
    public readonly Sync<TonemapCurve> Tonemap;

    // scales the light before the curve, 1 leaves it
    [Range(0f, 4f, "0.00")]
    public readonly Sync<float> Exposure;

    // the light that lands on full white, Reinhard, Filmic and Aces only, AgX keeps its own
    [Range(1f, 16f, "0.0")]
    public readonly Sync<float> WhitePoint;

    // after the curve, 1 leaves each one alone and 0 saturation is greyscale
    [Range(0f, 2f, "0.00")]
    public readonly Sync<float> Brightness;
    [Range(0f, 2f, "0.00")]
    public readonly Sync<float> Contrast;
    [Range(0f, 2f, "0.00")]
    public readonly Sync<float> Saturation;

    public readonly Sync<int> Priority;

    private static readonly Dictionary<World, List<PostProcessing>> _registry = new();
    private static readonly object _registryLock = new();

    private bool _isActive;
    private bool _registered;

    public bool IsActivePost => _isActive;

    public PostProcessing()
    {
        Tonemap = new Sync<TonemapCurve>(this, TonemapCurve.Linear);
        Exposure = new Sync<float>(this, 1f);
        WhitePoint = new Sync<float>(this, 1f);
        Brightness = new Sync<float>(this, 1f);
        Contrast = new Sync<float>(this, 1f);
        Saturation = new Sync<float>(this, 1f);
        Priority = new Sync<int>(this, 0);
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
                _registry[world] = list = new List<PostProcessing>();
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

    // its own values whole, then the effect components beside it
    public void Contribute(PostLookLayer layer)
    {
        layer.Tonemap = Tonemap.Value;
        layer.Exposure = Exposure.Value;
        layer.WhitePoint = WhitePoint.Value;
        layer.Brightness = Brightness.Value;
        layer.Contrast = Contrast.Value;
        layer.Saturation = Saturation.Value;
        PostLookResolver.CollectEffects(Slot, layer);
    }

    // the world's switch for people's own effects moved
    public static void Refresh(World? world) => Resolve(world);

    public static PostProcessing? ActiveIn(World? world)
    {
        foreach (var candidate in Snapshot(world))
            if (candidate._isActive && !candidate.IsDestroyed)
                return candidate;
        return null;
    }

    private static PostProcessing[] Snapshot(World? world)
    {
        if (world == null)
            return System.Array.Empty<PostProcessing>();
        lock (_registryLock)
            return _registry.TryGetValue(world, out var list) ? list.ToArray() : System.Array.Empty<PostProcessing>();
    }

    // only the ones whose state flipped get told, or this spins through the change queue
    private static void Resolve(World? world)
    {
        var all = Snapshot(world);
        PostProcessing? winner = null;
        foreach (var candidate in all)
        {
            if (candidate.IsDestroyed || !candidate.Enabled || candidate.Slot == null || !candidate.Slot.IsActive
                || !WorldEffectRules.Draws(candidate))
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
        InspectorStats.AddRow(ui, RenderingLocale.AmbientActive, !_isActive ? RenderingLocale.PostOutranked
            : EngineSettings.WorldPostProcessing ? RenderingLocale.Yes : RenderingLocale.PostOffInSettings);
    }
}
