// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Godot;
using Lumora.Core;
using Lumora.Core.Components;
using GodotProbe = Godot.ReflectionProbe;
using LumoraProbe = Lumora.Core.Components.ReflectionProbe;

namespace Lumora.Godot.Hooks;

// Rebake non-Always probes by enabling Always for one frame; counters preserve requests while unfocused. - xlinka
// Automatic scene rebakes wait for assets to settle for 3 s, up to four local bakes during the first five minutes. Seeded probes do not use this settling pass. - xlinka
// FromCubemap seeds from its cubemap through SyncSeed. - xlinka
[ImplementableHook(typeof(LumoraProbe))]
public sealed class ReflectionProbeHook : NodeBackedComponentHook<LumoraProbe, GodotProbe>
{
    private int _lastBakeGeneration;
    private bool _rebaking;
    private bool _frameHooked;
    private bool _settled;
    private bool _settleHooked;
    private double _watchSince = -1;
    private double _stableSince = -1;
    private int _lastLoading = -1;
    private bool _changedSinceBake = true;
    private int _settleBakes;
    private const double StableSeconds = 3;
    private const double WatchSeconds = 300;
    private const int MaxSettleBakes = 4;
    private MeshInstance3D? _debugBounds;
    private ImmediateMesh? _debugMesh;
    private StandardMaterial3D? _debugMaterial;
    private bool _seeded;
    private MeshInstance3D? _seed;
    private global::Godot.ShaderMaterial? _seedMaterial;
    private static global::Godot.Shader? _seedShader;
    private static global::Godot.BoxMesh? _seedBox;
    private static readonly StringName SeedPicture = "picture";

    // leave room under the configured per-view probe limit, overflow can hit index -1 and kill the fucking game - xlinka
    // pick the nearest probes again twice a second - xlinka
    private static readonly int MaxProbesShown = System.Math.Max(8,
        (int)ProjectSettings.GetSetting("rendering/reflections/reflection_atlas/reflection_count", 32) - 8);
    private const double BudgetEverySeconds = 0.5;
    private static readonly List<ReflectionProbeHook> Live = new();
    private static readonly List<(float Distance, ReflectionProbeHook Hook)> Ranked = new();
    private static bool _budgetHooked;
    private static double _nextBudget;
    private static bool _capLogged;
    private static bool _lightStartedThisPass;

    // the capture's near plane is 1 cm, a box under 5 cm on a side or a slot scaled to nothing leaves no depth behind it
    private const float MinRoom = 0.05f;

    private static bool HasRoom(Lumora.Core.Math.float3 size, Slot? slot)
    {
        if (!(size.x >= MinRoom && size.y >= MinRoom && size.z >= MinRoom))
            return false;
        if (slot == null)
            return true;
        var scale = slot.GlobalScale;
        return MathF.Abs(scale.x) >= 1e-3f && MathF.Abs(scale.y) >= 1e-3f && MathF.Abs(scale.z) >= 1e-3f;
    }
    private bool _wanted;
    private bool _withinBudget = true;

    public static IHook<LumoraProbe> Constructor() => new ReflectionProbeHook();

    public GodotProbe GodotReflectionProbe => PlatformNode;

    protected override GodotProbe CreatePlatformNode() => new GodotProbe { Name = "ReflectionProbe" };

    protected override void OnAfterAttach()
    {
        _lastBakeGeneration = Owner.BakeGeneration.Value;
        EngineSettings.Changed += OnSettingsChanged;
    }

    protected override void SyncProperties()
    {
        var probe = PlatformNode;
        if (probe == null)
            return;
        SyncDebugBounds();

        // quality toggle is a hard off, an invisible probe isnt captured so reflections off removes the cost instead
        // of just dimming it
        // a probe with no room inside reaches nothing, and its capture faces put the far plane at or before the near
        // one, a frustum the renderer's light culler refused on every face - xlinka
        bool enabled = Owner.Enabled && EngineSettings.ReflectionsEnabled && HasRoom(Owner.Size.Value, Owner.Slot);
        _wanted = enabled;
        if (!Live.Contains(this))
            Live.Add(this);
        if (!_budgetHooked)
        {
            _budgetHooked = true;
            RenderingServer.FramePreDraw += Budget;
        }
        probe.Visible = enabled && _withinBudget;

        var size = Owner.Size.Value;
        probe.Size = new Vector3(size.x, size.y, size.z);

        var offset = Owner.OriginOffset.Value;
        probe.OriginOffset = new Vector3(offset.x, offset.y, offset.z);

        probe.Intensity = Owner.Intensity.Value;
        probe.BoxProjection = Owner.BoxProjection.Value;
        probe.Interior = Owner.Interior.Value;
        probe.BlendDistance = Owner.BlendDistance.Value;
        probe.MaxDistance = Owner.MaxDistance.Value;

        var picture = Owner.UpdateMode.Value == ProbeUpdateMode.FromCubemap
            ? (Owner.Cubemap.Asset?.Hook as CubemapAssetHook)?.GodotCubemap : null;
        _seeded = picture != null && GodotObject.IsInstanceValid(picture);
        SyncSeed(probe, _seeded ? picture : null);
        probe.EnableShadows = Owner.CaptureShadows.Value && !_seeded;

        int cullMask = Owner.CullMask.Value;
        probe.CullMask = _seeded ? (uint)Helpers.RenderHelper.HIDDEN_LAYER
            : Owner.SkyOnly.Value ? 0u
            : Helpers.RenderHelper.WithoutFilmedAlone((uint)((cullMask != 0 ? cullMask : Helpers.RenderHelper.PUBLIC_RENDER_MASK)
            & ~Helpers.RenderHelper.EYES_ONLY_LAYER & ~Helpers.RenderHelper.FREECAM_INDICATOR_LAYER
            & ~Helpers.RenderHelper.MIRROR_LAYER & ~Helpers.RenderHelper.TEMP_LAYER
            & ~Helpers.RenderHelper.OVERLAY_LAYER & ~Helpers.RenderHelper.HIDDEN_LAYER
            & ~Helpers.RenderHelper.VIEW_ONLY_LAYERS | Helpers.RenderHelper.PROBE_VIEW_LAYER));

        probe.AmbientMode = Owner.AmbientMode.Value switch
        {
            ProbeAmbientMode.Disabled => GodotProbe.AmbientModeEnum.Disabled,
            ProbeAmbientMode.Color => GodotProbe.AmbientModeEnum.Color,
            _ => GodotProbe.AmbientModeEnum.Environment,
        };
        var ambient = Owner.AmbientColor.Value;
        probe.AmbientColor = new Color(ambient.r, ambient.g, ambient.b, ambient.a);
        probe.AmbientColorEnergy = Owner.AmbientEnergy.Value;

        // only consume the generation once armed, the gate drops requests while disabled or reflections off
        // settings-changed re-marks the component dirty so a parked request replays when the gate opens -xlinka
        int generation = Owner.BakeGeneration.Value;
        bool rebakeRequested = generation != _lastBakeGeneration;

        if (rebakeRequested && enabled && Owner.UpdateMode.Value != ProbeUpdateMode.Always)
        {
            _lastBakeGeneration = generation;
            BeginRebake(probe);
        }
        else if (!_rebaking)
            probe.UpdateMode = Owner.UpdateMode.Value == ProbeUpdateMode.Always
                ? GodotProbe.UpdateModeEnum.Always
                : GodotProbe.UpdateModeEnum.Once;

        if (!_settled && !_settleHooked && enabled && CapturesSceneOnce)
        {
            _settleHooked = true;
            _watchSince = -1;
            _stableSince = -1;
            _lastLoading = -1;
            _changedSinceBake = true;
            _settleBakes = 0;
            RenderingServer.FramePostDraw += WatchSettle;
        }
    }

    // only a Once probe capturing the scene, not seeded, goes stale as the world settles
    private bool CapturesSceneOnce => !_seeded && Owner.UpdateMode.Value != ProbeUpdateMode.Always;

    private void WatchSettle()
    {
        using var godotSideCost = global::Lumora.Godot.Hooks.GodotSideCost.Time("ReflectionProbeHook.WatchSettle");
        var probe = PlatformNode;
        var owner = Owner;
        if (probe == null || !GodotObject.IsInstanceValid(probe) || owner == null || owner.IsDestroyed
            || !CapturesSceneOnce)
        {
            UnhookSettle();
            return;
        }
        if (!probe.IsVisibleInTree() || owner.World is not { } world)
            return;
        double now = world.TotalTime;
        if (_watchSince < 0)
            _watchSince = now;
        int loading = Lumora.Core.Assets.Asset.LoadingCount;
        if (loading != _lastLoading)
        {
            _lastLoading = loading;
            _stableSince = now;
            _changedSinceBake = true;
        }
        if (_changedSinceBake && now - _stableSince >= StableSeconds && !_rebaking)
        {
            _changedSinceBake = false;
            _settleBakes++;
            BeginRebake(probe);
        }
        if (_settleBakes >= MaxSettleBakes || now - _watchSince >= WatchSeconds)
        {
            _settled = true;
            UnhookSettle();
        }
    }

    private void UnhookSettle()
    {
        if (!_settleHooked)
            return;
        _settleHooked = false;
        RenderingServer.FramePostDraw -= WatchSettle;
    }

    private void SyncDebugBounds()
    {
        if (!Owner.DebugVisual.Value)
        {
            if (_debugBounds != null) _debugBounds.Visible = false;
            return;
        }
        if (_debugBounds == null)
        {
            _debugMaterial = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                AlbedoColor = new Color(0.25f, 0.8f, 0.95f),
                DisableFog = true,
            };
            _debugMesh = new ImmediateMesh();
            _debugBounds = new MeshInstance3D
            {
                Name = "Probe influence bounds",
                Mesh = _debugMesh,
                Layers = Helpers.RenderHelper.TEMP_LAYER,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            attachedNode.AddChild(_debugBounds);
        }
        _debugBounds.Visible = true;
        var wire = new Lumora.Core.Components.Gizmos.GizmoWireBuilder();
        wire.Box(Lumora.Core.Math.float3.Zero, Owner.Size.Value);
        if (Owner.OriginOffset.Value.LengthSquared > 0.001f)
            wire.Line(Lumora.Core.Math.float3.Zero, Owner.OriginOffset.Value);
        _debugMesh!.ClearSurfaces();
        _debugMesh.SurfaceBegin(Mesh.PrimitiveType.Lines, _debugMaterial);
        foreach (var point in wire.Vertices)
            _debugMesh.SurfaceAddVertex(new Vector3(point.x, point.y, point.z));
        _debugMesh.SurfaceEnd();
    }

    // Godot probes cannot accept cubemaps directly. Capture a cubemap-painted box on a hidden layer and retain it for later recaptures; fold it away from other views. - xlinka
    private void SyncSeed(GodotProbe probe, global::Godot.Cubemap? picture)
    {
        if (picture == null)
        {
            if (_seed != null && GodotObject.IsInstanceValid(_seed))
                _seed.Visible = false;
            return;
        }
        if (_seed == null || !GodotObject.IsInstanceValid(_seed))
        {
            _seedShader ??= new global::Godot.Shader { Code = SeedShaderCode };
            _seedBox ??= new global::Godot.BoxMesh { Size = new Vector3(2f, 2f, 2f) };
            _seedMaterial = new global::Godot.ShaderMaterial { Shader = _seedShader };
            _seed = new MeshInstance3D
            {
                Name = "Probe cubemap",
                Mesh = _seedBox,
                MaterialOverride = _seedMaterial,
                Layers = Helpers.RenderHelper.HIDDEN_LAYER,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                GIMode = GeometryInstance3D.GIModeEnum.Disabled,
            };
            probe.AddChild(_seed);
        }
        _seedMaterial!.SetShaderParameter(SeedPicture, picture);
        var offset = Owner.OriginOffset.Value;
        _seed.Position = new Vector3(offset.x, offset.y, offset.z);
        float half = SeedHalfSize(Owner.Slot);
        _seed.Scale = new Vector3(half, half, half);
        _seed.Visible = true;
    }

    // 10 cm across in world, never inside the capture's near plane at 0.01 units in probe space
    private static float SeedHalfSize(Slot? slot)
    {
        if (slot == null)
            return 0.05f;
        var scale = slot.GlobalScale;
        float largest = System.MathF.Max(System.MathF.Abs(scale.x), System.MathF.Max(System.MathF.Abs(scale.y), System.MathF.Abs(scale.z)));
        return largest > 1e-6f ? System.MathF.Max(0.05f / largest, 0.02f) : 0.05f;
    }

    private const string SeedShaderCode = @"shader_type spatial;
render_mode unshaded, cull_disabled, fog_disabled;

uniform samplerCube picture : source_color, filter_linear_mipmap;

varying vec3 ray;

void vertex() {
	vec3 eye = (inverse(MODEL_MATRIX) * vec4(CAMERA_POSITION_WORLD, 1.0)).xyz;
	if (any(greaterThan(abs(eye), vec3(1.0)))) {
		VERTEX = vec3(0.0);
	}
	ray = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz - CAMERA_POSITION_WORLD;
}

void fragment() {
	ALBEDO = texture(picture, ray).rgb;
}
";

    // a rebake draws all six faces in one frame, a world's probes settling together or a settings change turning them
    // on drew every one of them in the same frame. they queue and one starts a frame - xlinka
    private static readonly Queue<ReflectionProbeHook> Rebakes = new();
    private bool _rebakeQueued;

    private void BeginRebake(GodotProbe probe)
    {
        if (_rebaking)
        {
            probe.UpdateMode = GodotProbe.UpdateModeEnum.Always;
            return;
        }
        if (_rebakeQueued)
            return;
        _rebakeQueued = true;
        Rebakes.Enqueue(this);
    }

    // pre-draw, the frame about to draw counts as the capture frame
    private static void StartQueuedRebake()
    {
        while (Rebakes.Count > 0)
        {
            var hook = Rebakes.Dequeue();
            hook._rebakeQueued = false;
            var probe = hook.PlatformNode;
            if (probe == null || !GodotObject.IsInstanceValid(probe) || hook.Owner is not { IsDestroyed: false } || hook._rebaking)
                continue;
            hook.StartRebake(probe, true);
            return;
        }
    }

    private void StartRebake(GodotProbe probe, bool inPreDraw)
    {
        probe.UpdateMode = GodotProbe.UpdateModeEnum.Always;
        _rebaking = true;
        var tree = probe.GetTree();
        if (tree == null)
        {
            // no tree to wait a frame on. leaving it in Always turns a Once probe into the expensive kind, so set
            // Once back now
            _rebaking = false;
            probe.UpdateMode = GodotProbe.UpdateModeEnum.Once;
            return;
        }

        // the first draw after the switch captures in Always, the next gets Once back. counted at pre-draw, with the
        // renderer on its own thread a post-draw can be the frame before the switch and the capture never ran, sneaky -xlinka
        // started inside pre-draw the hook joins from the next one, so this frame's draw is already counted
        _rebakeDraws = inPreDraw ? 1 : 0;
        _frameHooked = true;
        RenderingServer.FramePreDraw += EndRebake;
    }

    private int _rebakeDraws;

    // LIGHT FOR ProbeHarmonics, only while one asked in the last few seconds. once per bake, every few seconds for a
    // probe that captures every frame
    private const double LiveLightEverySeconds = 2.0;
    private ProbeLightCapture? _lightCapture;
    private int _bakes;
    private int _bakesLit = -1;
    private double _litAt = double.NegativeInfinity;

    private void TickLight(double now)
    {
        var owner = Owner;
        var probe = PlatformNode;
        if (_lightCapture != null)
        {
            if (!_lightCapture.Done)
                return;
            if (_lightCapture.Result is { } radiance && owner is { IsDestroyed: false })
                owner.SetCapturedRadiance(radiance);
            _lightCapture = null;
            return;
        }
        if (owner == null || owner.IsDestroyed || probe == null || !GodotObject.IsInstanceValid(probe) || !probe.IsInsideTree())
            return;
        if (!owner.CapturedLightWanted || !owner.Enabled || owner.SkyOnly.Value || _seeded || _rebaking)
            return;
        bool live = owner.UpdateMode.Value == ProbeUpdateMode.Always;
        if (owner.CapturedRadiance != null && _bakesLit == _bakes && !(live && now - _litAt >= LiveLightEverySeconds))
            return;
        // six small views of the world each, one probe starts a capture each budget pass so a world's worth never
        // draws in the same frame - xlinka
        if (_lightStartedThisPass)
            return;
        _lightStartedThisPass = true;
        _bakesLit = _bakes;
        _litAt = now;
        _lightCapture = new ProbeLightCapture(probe);
    }

    private void EndRebake()
    {
        using var godotSideCost = global::Lumora.Godot.Hooks.GodotSideCost.Time("ReflectionProbeHook.EndRebake");
        if (_rebakeDraws++ == 0)
            return;
        var probe = PlatformNode;
        UnhookFrame(probe);
        _rebaking = false;
        _bakes++;

        if (probe != null && GodotObject.IsInstanceValid(probe) && Owner is { IsDestroyed: false }
            && Owner.UpdateMode.Value != ProbeUpdateMode.Always)
        {
            probe.UpdateMode = GodotProbe.UpdateModeEnum.Once;
        }
    }

    private void UnhookFrame(GodotProbe? probe)
    {
        if (!_frameHooked)
            return;
        _frameHooked = false;
        RenderingServer.FramePreDraw -= EndRebake;
    }

    // settings screen writes from its own world's thread, so run the re-apply on ours
    private void OnSettingsChanged()
    {
        var owner = Owner;
        var world = owner?.World;
        if (owner == null || world == null || owner.IsDestroyed)
            return;
        world.RunSynchronously(() =>
        {
            if (!owner.IsDestroyed)
                owner.MarkChangeDirty();
        });
    }

    // turns on the probes nearest the drawing camera, only in shown worlds, measured to each probe's box edge
    // so a big room probe you stand in always wins
    private static void Budget()
    {
        using var godotSideCost = global::Lumora.Godot.Hooks.GodotSideCost.Time("ReflectionProbeHook.Budget");
        StartQueuedRebake();
        double now = Time.GetTicksMsec() / 1000.0;
        if (now < _nextBudget)
            return;
        _nextBudget = now + BudgetEverySeconds;
        _lightStartedThisPass = false;
        foreach (var hook in Live)
            hook.TickLight(now);

        var camera = (global::Godot.Engine.GetMainLoop() as SceneTree)?.Root?.GetCamera3D();
        if (camera == null || !GodotObject.IsInstanceValid(camera))
            return;
        var eye = camera.GlobalPosition;

        Ranked.Clear();
        foreach (var hook in Live)
        {
            var probe = hook.PlatformNode;
            if (!hook._wanted || probe == null || !GodotObject.IsInstanceValid(probe)
                || probe.GetParentNode3D() is not { } parent || !parent.IsVisibleInTree())
                continue;
            float reach = probe.Size.Length() * 0.5f;
            Ranked.Add((MathF.Max(0f, eye.DistanceTo(probe.GlobalPosition) - reach), hook));
        }
        if (Ranked.Count > MaxProbesShown)
        {
            Ranked.Sort((a, b) => a.Distance.CompareTo(b.Distance));
            if (!_capLogged)
            {
                _capLogged = true;
                Lumora.Core.Logging.Logger.Log($"ReflectionProbes: {Ranked.Count} in shown worlds, the nearest {MaxProbesShown} kept on (the renderer holds {MaxProbesShown + 8} per view)");
            }
        }
        FitAtlases(now, System.Math.Min(Ranked.Count, MaxProbesShown));
        for (int i = 0; i < Ranked.Count; i++)
        {
            var hook = Ranked[i].Hook;
            bool within = i < MaxProbesShown;
            if (hook._withinBudget == within)
                continue;
            hook._withinBudget = within;
            if (hook.PlatformNode is { } probe && GodotObject.IsInstanceValid(probe))
                probe.Visible = hook._wanted && within;
        }
    }

    // atlas memory is allocated per slot, size for visible probes plus headroom - xlinka
    // grow before enabling extra probes, wait 30 s to shrink because resizing redraws every probe - xlinka
    private const int AtlasHeadroom = 8;
    private const int AtlasFewestSlots = 16;
    private const double AtlasShrinkAfterSeconds = 30.0;
    private static readonly int AtlasMostSlots = MaxProbesShown + AtlasHeadroom;
    private static readonly int AtlasSize = (int)ProjectSettings.GetSetting("rendering/reflections/reflection_atlas/reflection_size", 128);
    private static readonly Dictionary<Rid, (int Slots, double FewerSince)> Atlases = new();
    // our engine build adds the call in patch 60, without it every atlas keeps the projects full count
    private static readonly StringName AtlasSizeCall = "scenario_set_reflection_atlas_size";
    private static int _atlasCall;

    private static void FitAtlases(double now, int shown)
    {
        if (_atlasCall == 0)
        {
            bool has = RenderingServer.Singleton.HasMethod(AtlasSizeCall);
            _atlasCall = has ? 1 : -1;
            Lumora.Core.Logging.Logger.Log(has
                ? "ReflectionProbes: the atlas follows the probes shown"
                : "ReflectionProbes: this renderer can't resize the atlas, it keeps every slot");
        }
        if (_atlasCall < 0)
            return;
        int wanted = AtlasFewestSlots;
        while (wanted < shown + AtlasHeadroom && wanted < AtlasMostSlots)
            wanted *= 2;
        wanted = System.Math.Min(wanted, AtlasMostSlots);

        var tree = global::Godot.Engine.GetMainLoop() as SceneTree;
        var scenario = tree?.Root?.World3D?.Scenario ?? default;
        if (!scenario.IsValid)
            return;
        if (!Atlases.TryGetValue(scenario, out var atlas))
            atlas = (-1, -1d);

        if (atlas.Slots < 0 || wanted > atlas.Slots)
            atlas = (wanted, -1d);
        else if (wanted == atlas.Slots)
            atlas.FewerSince = -1d;
        else if (atlas.FewerSince < 0d)
            atlas.FewerSince = now;
        else if (now - atlas.FewerSince >= AtlasShrinkAfterSeconds)
            atlas = (wanted, -1d);

        if (!Atlases.TryGetValue(scenario, out var was) || was.Slots != atlas.Slots)
        {
            RenderingServer.Singleton.Call(AtlasSizeCall, scenario, AtlasSize, atlas.Slots);
            Lumora.Core.Logging.Logger.Log($"ReflectionProbes: {shown} shown, the atlas holds {atlas.Slots} at {AtlasSize} px (about {(long)atlas.Slots * AtlasSize * AtlasSize * 224 >> 20} MB)");
        }
        Atlases[scenario] = atlas;
    }

    public override void Destroy(bool destroyingWorld)
    {
        Live.Remove(this);
        _lightCapture?.Dispose();
        _lightCapture = null;
        EngineSettings.Changed -= OnSettingsChanged;
        UnhookFrame(PlatformNode);
        UnhookSettle();
        if (_debugBounds != null && GodotObject.IsInstanceValid(_debugBounds)) _debugBounds.QueueFree();
        _debugBounds = null;
        if (_seed != null && GodotObject.IsInstanceValid(_seed)) _seed.QueueFree();
        _seed = null;
        _seedMaterial?.Dispose();
        _seedMaterial = null;
        _debugMesh?.Dispose();
        _debugMaterial?.Dispose();
        base.Destroy(destroyingWorld);
    }
}
