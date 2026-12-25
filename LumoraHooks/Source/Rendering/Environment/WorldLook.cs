// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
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
        public readonly PostLutSlot Lut = new();
        public Texture3D? AppliedLut;
        // a dirt or mask picture that loads after its look was applied changes nothing in the look itself
        public Texture2D? AppliedMap;
        public Texture2D? AppliedMask;
    }

    private static readonly Dictionary<World, State> _worlds = new();
    private static readonly List<PostLookResolver.Zone> _reach = new();
    private static readonly PostLook _look = new();
    private static readonly List<World> _landed = new();
    private static Ticker? _ticker;
    private static int _rulesSeen = -1;
    private static bool _postSeen = true;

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

    // null when nothing in that world grades the spot or the viewer has world post off, the camera then draws plain.
    // the camera's own slot holds its colour table
    public static SkyEnvironment.WorldGrade? GradeAt(World? world, Vector3 point, PostLutSlot lut)
    {
        if (world == null || !SkyEnvironment.WorldPostAllowed || !_worlds.TryGetValue(world, out var state))
            return null;
        return Resolve(state, point, _look) ? GradeOf(_look, lut.For(_look), PostGlowMap.Of(_look), MaskOf(_look)) : null;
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
            var lut = state.Lut.For(_look);
            var map = PostGlowMap.Of(_look);
            var mask = MaskOf(_look);
            if (!state.Claimed || !state.Applied.SameAs(_look) || !ReferenceEquals(state.AppliedLut, lut)
                || !ReferenceEquals(state.AppliedMap, map.Picture) || !ReferenceEquals(state.AppliedMask, mask))
            {
                var node = anyNodeInTree ?? _ticker;
                if (node == null || !GodotObject.IsInstanceValid(node))
                    return;
                SkyEnvironment.GradeClaimed(state.ClaimKey, world, GradeOf(_look, lut, map, mask), node);
                state.Applied.CopyFrom(_look);
                state.AppliedLut = lut;
                state.AppliedMap = map.Picture;
                state.AppliedMask = mask;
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
            // in 64ths, a grade crossing a zone edge bakes a colour table per step rather than per frame
            float influence = MathF.Round(zone.InfluenceAt(at) * 64f) / 64f;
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

    // a Vignette's mask picture once the renderer has it
    private static Texture2D? MaskOf(PostLook look)
        => look.VignetteMask?.Hook is IGodotTexture { IsValid: true } hook && hook.GodotTexture2D is { } picture
            && GodotObject.IsInstanceValid(picture) ? picture : null;

    private static SkyEnvironment.WorldGrade GradeOf(PostLook look, Texture3D? lut, PostGlowMap.Map map, Texture2D? mask) => new()
    {
        Tonemap = look.Tonemap switch
        {
            TonemapCurve.Reinhard => global::Godot.Environment.ToneMapper.Reinhardt,
            TonemapCurve.Filmic => global::Godot.Environment.ToneMapper.Filmic,
            TonemapCurve.Aces => global::Godot.Environment.ToneMapper.Aces,
            TonemapCurve.AgX => global::Godot.Environment.ToneMapper.Agx,
            _ => global::Godot.Environment.ToneMapper.Linear,
        },
        Exposure = look.ExposureEV == 0f ? look.Exposure : System.Math.Clamp(look.Exposure * MathF.Pow(2f, look.ExposureEV), 0f, 64f),
        White = look.WhitePoint,
        Brightness = look.Brightness,
        Contrast = look.Contrast,
        Saturation = look.Saturation,
        Lut = lut,
        BloomIntensity = look.BloomIntensity,
        BloomThreshold = look.BloomThreshold,
        BloomSoftness = look.BloomSoftness,
        BloomClamp = look.BloomClamp,
        BloomLevels = look.BloomLevels,
        BloomBlend = look.BloomBlend switch
        {
            BloomBlend.Additive => global::Godot.Environment.GlowBlendModeEnum.Additive,
            BloomBlend.SoftLight => global::Godot.Environment.GlowBlendModeEnum.Softlight,
            _ => global::Godot.Environment.GlowBlendModeEnum.Screen,
        },
        BloomMap = map.Picture,
        BloomMapStrength = map.Strength,
        BloomGain = map.Gain,
        OcclusionScale = look.OcclusionIntensity,
        OcclusionRadius = look.OcclusionRadius,
        AutoExposure = look.AutoExposure > 0f,
        // the renderer reads sensitivity, light / 0.00125 at its ISO 100
        ExposureMinSensitivity = look.AdaptMinLight * 800f,
        ExposureMaxSensitivity = look.AdaptMaxLight * 800f,
        ExposureSpeed = look.ExposureSpeed,
        ExposureScale = look.AdaptTarget,
        DepthOfField = look.BlursDepth,
        NearBlur = look.NearBlur,
        FarBlur = look.FarBlur,
        FarBlurStart = look.FarBlurStart,
        FarBlurRamp = look.FocusFalloff,
        NearBlurStart = look.NearBlurStart,
        NearBlurRamp = look.NearBlurRamp,
        BlurAmount = look.DepthBlur,
        VignetteReach = look.VignetteIntensity,
        VignetteSoftness = look.VignetteSmoothness,
        VignetteRoundness = look.VignetteRoundness,
        VignetteRounded = look.VignetteRounded,
        VignetteCenter = new Vector2(look.VignetteCenter.x, look.VignetteCenter.y),
        VignetteColor = new Vector3(look.VignetteColor.x, look.VignetteColor.y, look.VignetteColor.z),
        VignetteMask = mask,
        VignetteMasked = look.VignetteMasked,
        VignetteOpacity = look.VignetteOpacity,
        GrainAmount = look.GrainIntensity,
        GrainSize = look.GrainSize,
        GrainColored = look.GrainColored,
        Aberration = look.Aberration,
    };

    // things that follow the world switch without a PostProcessing in the world, screen filter boxes and items, start
    // the tick themselves
    public static void Wake(Node? anyNodeInTree)
        => EnsureTicker(anyNodeInTree is { } node && GodotObject.IsInstanceValid(node) && node.IsInsideTree()
            ? node : (global::Godot.Engine.GetMainLoop() as SceneTree)?.Root);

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
            ItemPasses.Flipped();
            foreach (var state in _worlds.Values)
            {
                foreach (var zone in state.Zones)
                    zone.Recheck();
            }
            Version++;
        }

        bool post = SkyEnvironment.WorldPostAllowed;
        if (post != _postSeen)
        {
            _postSeen = post;
            ItemPasses.Flipped();
        }
        ItemPasses.Tick();

        // a colour table landed, whoever waited on it takes it
        if (PostLutCache.Pump())
        {
            _landed.Clear();
            _landed.AddRange(_worlds.Keys);
            foreach (var world in _landed)
            {
                if (_worlds.TryGetValue(world, out var waiting))
                    Refresh(world, waiting, null);
            }
            Version++;
        }

        // a lens dirt or vignette mask picture reaches the renderer after its asset says it loaded, or swaps for a
        // sharper one later
        _landed.Clear();
        foreach (var (world, state) in _worlds)
        {
            if (state.Claimed && ((state.Applied.BloomDirt != null
                    && !ReferenceEquals(PostGlowMap.Of(state.Applied).Picture, state.AppliedMap))
                || (state.Applied.VignetteMask != null && !ReferenceEquals(MaskOf(state.Applied), state.AppliedMask))))
                _landed.Add(world);
        }
        if (_landed.Count > 0)
        {
            foreach (var world in _landed)
            {
                if (_worlds.TryGetValue(world, out var waiting))
                    Refresh(world, waiting, null);
            }
            Version++;
        }

        var focused = Lumora.Core.Engine.Current?.FocusManager?.FocusedWorld;
        if (focused != null && _worlds.TryGetValue(focused, out var current) && current.Zones.Count > 0)
            Refresh(focused, current, null);

        SkyEnvironment.TendEye();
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
