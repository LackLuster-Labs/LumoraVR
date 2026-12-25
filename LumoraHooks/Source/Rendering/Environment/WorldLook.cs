// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Godot;
using Lumora.Core;
using Lumora.Core.Components;
using Lumora.Core.Math;

namespace Lumora.Godot.Hooks;

// each world's look on the renderer, its winning PostProcessing whole and its zones by how far the view is inside
// them, handed to SkyEnvironment as that world's grade. a world without zones only moves when its PostProcessing does,
// with zones the focused one looks again every frame at the eyes. a camera asks GradeAt for its own spot - xlinka
internal static partial class WorldLook
{
    private sealed class State
    {
        public PostProcessingHook? Global;
        public PostLookLayer? GlobalLayer;
        // lowest Priority first, ties to the lower RefID, sorted when one changes
        public readonly List<PostProcessingZoneHook> Zones = new();
        public readonly object ClaimKey = new();
        public bool Claimed;
        public readonly PostLook Applied = new();
    }

    private static readonly Dictionary<World, State> _worlds = new();
    private static readonly List<PostLookResolver.Zone> _reach = new();
    private static readonly PostLook _look = new();
    private static Ticker? _ticker;
    private static int _rulesSeen = -1;

    // bumped when a world's PostProcessing or zones change, not when the eyes move, see RenderTextureHook
    public static int Version { get; private set; }

    public static void SetGlobal(World? world, PostProcessingHook hook, PostLookLayer? layer, Node? anyNodeInTree)
    {
        if (world == null)
            return;
        var state = StateOf(world, layer != null);
        if (state == null)
            return;
        if (layer != null)
        {
            state.Global = hook;
            state.GlobalLayer = layer;
        }
        else if (ReferenceEquals(state.Global, hook))
        {
            state.Global = null;
            state.GlobalLayer = null;
        }
        else
        {
            return;
        }
        Version++;
        EnsureTicker(anyNodeInTree);
        Refresh(world, state, anyNodeInTree);
    }

    public static void ZoneChanged(World? world, PostProcessingZoneHook zone, bool present, Node? anyNodeInTree)
    {
        if (world == null)
            return;
        var state = StateOf(world, present);
        if (state == null)
            return;
        state.Zones.Remove(zone);
        if (present)
        {
            int at = 0;
            while (at < state.Zones.Count && !Before(zone, state.Zones[at]))
                at++;
            state.Zones.Insert(at, zone);
        }
        Version++;
        EnsureTicker(anyNodeInTree);
        Refresh(world, state, anyNodeInTree);
    }

    // null when nothing in that world grades the spot or the viewer has world post off, the camera then draws plain
    public static SkyEnvironment.WorldGrade? GradeAt(World? world, Vector3 point)
    {
        if (world == null || !SkyEnvironment.WorldPostAllowed || !_worlds.TryGetValue(world, out var state))
            return null;
        return Resolve(state, point, _look) ? GradeOf(_look) : null;
    }

    private static State? StateOf(World world, bool create)
    {
        if (_worlds.TryGetValue(world, out var state))
            return state;
        if (!create)
            return null;
        _worlds[world] = state = new State();
        return state;
    }

    private static bool Before(PostProcessingZoneHook a, PostProcessingZoneHook b)
        => a.Priority != b.Priority ? a.Priority < b.Priority : a.Order < b.Order;

    private static void Refresh(World world, State state, Node? anyNodeInTree)
    {
        if (Resolve(state, ViewPoint(), _look))
        {
            if (!state.Claimed || !state.Applied.SameAs(_look))
            {
                var node = anyNodeInTree ?? _ticker;
                if (node == null || !GodotObject.IsInstanceValid(node))
                    return;
                SkyEnvironment.GradeClaimed(state.ClaimKey, world, GradeOf(_look), node);
                state.Applied.CopyFrom(_look);
                state.Claimed = true;
            }
        }
        else if (state.Claimed)
        {
            SkyEnvironment.GradeReleased(state.ClaimKey);
            state.Claimed = false;
        }

        if (!state.Claimed && state.Global == null && state.Zones.Count == 0)
            _worlds.Remove(world);
    }

    // false when no PostProcessing draws there and no zone reaches it
    private static bool Resolve(State state, Vector3 point, PostLook into)
    {
        _reach.Clear();
        var at = new float3(point.X, point.Y, point.Z);
        foreach (var zone in state.Zones)
        {
            if (zone.Layer.IsEmpty)
                continue;
            float influence = zone.InfluenceAt(at);
            if (influence > 0f)
                _reach.Add(new PostLookResolver.Zone { Layer = zone.Layer, Influence = influence, Priority = zone.Priority, Order = zone.Order });
        }
        if (state.GlobalLayer == null && _reach.Count == 0)
            return false;
        PostLookResolver.Resolve(into, state.GlobalLayer, _reach);
        return true;
    }

    private static Vector3 ViewPoint()
    {
        var camera = Helpers.RenderHelper.ViewerCamera?.Invoke();
        return camera != null && GodotObject.IsInstanceValid(camera) && camera.IsInsideTree() ? camera.GlobalPosition : Vector3.Zero;
    }

    private static SkyEnvironment.WorldGrade GradeOf(PostLook look) => new()
    {
        Tonemap = look.Tonemap switch
        {
            TonemapCurve.Reinhard => global::Godot.Environment.ToneMapper.Reinhardt,
            TonemapCurve.Filmic => global::Godot.Environment.ToneMapper.Filmic,
            TonemapCurve.Aces => global::Godot.Environment.ToneMapper.Aces,
            TonemapCurve.AgX => global::Godot.Environment.ToneMapper.Agx,
            _ => global::Godot.Environment.ToneMapper.Linear,
        },
        Exposure = look.Exposure,
        White = look.WhitePoint,
        Brightness = look.Brightness,
        Contrast = look.Contrast,
        Saturation = look.Saturation,
    };

    private static void EnsureTicker(Node? anyNodeInTree)
    {
        if (_ticker != null && GodotObject.IsInstanceValid(_ticker))
            return;
        var root = anyNodeInTree != null && GodotObject.IsInstanceValid(anyNodeInTree) ? anyNodeInTree.GetTree()?.Root : null;
        if (root == null)
            return;
        // always processing, late so the cameras have moved first
        _ticker = new Ticker
        {
            Name = "WorldLook",
            ProcessPriority = 1000,
            ProcessMode = Node.ProcessModeEnum.Always,
        };
        root.AddChild(_ticker);
    }

    private static void Tick()
    {
        int rules = WorldEffectRules.Version;
        if (rules != _rulesSeen)
        {
            _rulesSeen = rules;
            PeopleScreenFilters.Flipped();
            foreach (var state in _worlds.Values)
            {
                foreach (var zone in state.Zones)
                    zone.Recheck();
            }
            Version++;
        }

        var focused = Lumora.Core.Engine.Current?.FocusManager?.FocusedWorld;
        if (focused != null && _worlds.TryGetValue(focused, out var current) && current.Zones.Count > 0)
            Refresh(focused, current, null);
    }

    private sealed partial class Ticker : Node
    {
        public override void _Process(double delta)
        {
            using var godotSideCost = GodotSideCost.Time("WorldLook");
            Tick();
        }
    }
}
