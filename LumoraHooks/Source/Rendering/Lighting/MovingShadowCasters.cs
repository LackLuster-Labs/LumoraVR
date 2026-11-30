// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Godot;
using Lumora.Core;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Godot.Hooks;

// SHADOWS OF THINGS THAT NEVER STOP MOVING
// a movers shadow goes to a shadow-only copy at the users moving-shadow rate, lights stay on cache between
// a light re-renders over two frames after any move, the second in full, so the two bands step half a period apart
// rigid meshes only since a skin or blend shapes would need a deformed copy, never under a user. main thread only -xlinka
internal static class MovingShadowCasters
{
    private sealed class Mover
    {
        public SlotHook Hook = null!;
        public uint History;
        public ulong LastFrame;
        public ulong LastMoved;
        public bool Active;
        public bool TooBig;
        public double NextScan;
        public readonly List<Proxy> Proxies = new();
    }

    private sealed class Proxy
    {
        public MeshInstance3D Source = null!;
        public readonly MeshInstance3D[] Shadows = new MeshInstance3D[2];
        public readonly Transform3D[] Applied = new Transform3D[2];
        public GeometryInstance3D.ShadowCastingSetting Original;
        public int Users;
        public bool Visible;

        public bool Alive => GodotObject.IsInstanceValid(Shadows[0]) && GodotObject.IsInstanceValid(Shadows[1]);

        public void Free()
        {
            foreach (var shadow in Shadows)
            {
                if (GodotObject.IsInstanceValid(shadow))
                    shadow.QueueFree();
            }
        }
    }

    // moved on at least this many of the last 24 frames, sustained motion not a nudge
    private const int ActivateFrames = 8;
    private const uint HistoryMask = 0xFFFFFFu;

    // still for this many frames, the object casts its own shadow again
    private const ulong ReleaseFrames = 45;

    // more casters than this under a mover means a vehicle or building, not a fan
    private const int MaxCastersPerMover = 24;

    // copies are for a few fans and turntables. a thousand falling props at two copies each tripled draw calls,
    // fucking hell, so past this many movers cast for themselves
    private const int MaxActiveMovers = 64;
    private static int _activeMovers;

    private const double RescanSeconds = 2.0;

    private static readonly Dictionary<SlotHook, Mover> _movers = new();
    private static readonly Dictionary<MeshInstance3D, Proxy> _proxies = new();
    private static readonly List<SlotHook> _drop = new();
    private static readonly List<MeshInstance3D> _dropProxies = new();
    private static bool _ticking;
    private static double _nextTick;
    private static int _turn;
    private static bool _countChanged;
    private static double _nextLog;

    public static int ActiveProxies => _proxies.Count;

    // no point or spot shadows on standalone headsets or phones, nothing to save
    private static readonly bool Standalone = OS.HasFeature("android");

    private static int Rate => EngineSettings.MovingShadowRate;

    // called by SlotHook only when it wrote a new transform to the slot's node
    public static void NoteMoved(SlotHook hook)
    {
        if (Standalone || Rate <= 0 || hook.Owner == null || hook.Owner.ActiveUserRoot != null)
            return;
        ulong frame = global::Godot.Engine.GetProcessFrames();
        if (!_movers.TryGetValue(hook, out var mover))
        {
            mover = new Mover { Hook = hook, LastFrame = frame };
            _movers[hook] = mover;
        }
        Advance(mover, frame);
        mover.History |= 1u;
        mover.LastMoved = frame;
        EnsureTicking();
    }

    public static void Forget(SlotHook hook)
    {
        if (!_movers.Remove(hook, out var mover))
            return;
        Deactivate(mover);
    }

    private static void Advance(Mover mover, ulong frame)
    {
        ulong gap = frame - mover.LastFrame;
        if (gap == 0)
            return;
        mover.History = gap >= 32 ? 0u : mover.History << (int)gap;
        mover.LastFrame = frame;
    }

    private static void EnsureTicking()
    {
        if (_ticking || global::Godot.Engine.GetMainLoop() is not SceneTree tree)
            return;
        _ticking = true;
        tree.ProcessFrame += Tick;
    }

    private static void Tick()
    {
        using var godotSideCost = global::Lumora.Godot.Hooks.GodotSideCost.Time("MovingShadowCasters");
        if (_movers.Count == 0 && _proxies.Count == 0)
            return;

        if (Rate <= 0)
        {
            foreach (var mover in _movers.Values)
                Deactivate(mover);
            _movers.Clear();
            return;
        }

        ulong frame = global::Godot.Engine.GetProcessFrames();
        double now = Lumora.Core.Engine.Current?.TotalTime ?? 0.0;

        _drop.Clear();
        foreach (var (hook, mover) in _movers)
        {
            Advance(mover, frame);
            ulong still = frame - mover.LastMoved;
            if (!mover.Active)
            {
                if (System.Numerics.BitOperations.PopCount(mover.History & HistoryMask) >= ActivateFrames
                    && _activeMovers < MaxActiveMovers)
                    Activate(mover, now);
                else if (still > 240)
                    _drop.Add(hook);
            }
            else if (still > ReleaseFrames)
            {
                Deactivate(mover);
                _drop.Add(hook);
            }
            else if (!mover.TooBig && now >= mover.NextScan)
            {
                Scan(mover, now);
            }
        }
        foreach (var hook in _drop)
            _movers.Remove(hook);

        // bands alternate half a period apart. visibility follows the object every frame so a copy never casts for
        // something switched off
        int band = -1;
        if (now >= _nextTick)
        {
            band = _turn;
            _turn ^= 1;
            _nextTick = now + 0.5 / Rate;
        }
        _dropProxies.Clear();
        foreach (var (source, proxy) in _proxies)
        {
            if (!GodotObject.IsInstanceValid(source) || !proxy.Alive)
            {
                _dropProxies.Add(source);
                continue;
            }
            bool visible = source.IsVisibleInTree();
            if (visible != proxy.Visible)
            {
                proxy.Visible = visible;
                proxy.Shadows[0].Visible = visible;
                proxy.Shadows[1].Visible = visible;
            }
            if (band >= 0 && !Follow(proxy, band))
                _dropProxies.Add(source);
        }
        foreach (var source in _dropProxies)
        {
            if (_proxies.Remove(source, out var proxy))
            {
                if (GodotObject.IsInstanceValid(source) && source.CastShadow == GeometryInstance3D.ShadowCastingSetting.Off)
                    source.CastShadow = proxy.Original;
                proxy.Free();
            }
            _countChanged = true;
        }

        if (_countChanged && now >= _nextLog)
        {
            _countChanged = false;
            _nextLog = now + 2.0;
            int active = 0;
            foreach (var mover in _movers.Values)
                if (mover.Active && mover.Proxies.Count > 0) active++;
            LumoraLogger.Debug($"Moving shadows: {_proxies.Count} casters on {active} moving objects cast through shadow copies at {Rate} Hz");
        }
    }

    // only writes changes, every write rerenders the surrounding lights
    // false when the object casts in a way no copy can and has to cast for itself
    private static bool Follow(Proxy proxy, int band)
    {
        var source = proxy.Source;
        var shadow = proxy.Shadows[band];

        // renderer set its cast mode again, store it as the new original and keep the object's own cast off
        if (source.CastShadow != GeometryInstance3D.ShadowCastingSetting.Off)
        {
            proxy.Original = source.CastShadow;
            source.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        }
        if (!CopyCastsAlike(source, proxy.Original))
            return false;

        if (!ReferenceEquals(shadow.Mesh, source.Mesh))
            shadow.Mesh = source.Mesh;
        if (!ReferenceEquals(shadow.MaterialOverride, source.MaterialOverride))
            shadow.MaterialOverride = source.MaterialOverride;
        int surfaces = source.GetSurfaceOverrideMaterialCount();
        for (int i = 0; i < surfaces && i < shadow.GetSurfaceOverrideMaterialCount(); i++)
        {
            var material = source.GetSurfaceOverrideMaterial(i);
            if (!ReferenceEquals(shadow.GetSurfaceOverrideMaterial(i), material))
                shadow.SetSurfaceOverrideMaterial(i, material);
        }

        var xf = source.GlobalTransform;
        if (xf != proxy.Applied[band])
        {
            proxy.Applied[band] = xf;
            shadow.GlobalTransform = xf;
        }
        return true;
    }

    // godot has no shadow-only AND double-sided setting, ffs, so a shadow-only copy casts with its materials culling
    // same shadow for everything except a DoubleSided caster with a culling material, its far side would vanish once
    // it moved -xlinka
    private static bool CopyCastsAlike(MeshInstance3D mesh, GeometryInstance3D.ShadowCastingSetting cast)
    {
        if (cast != GeometryInstance3D.ShadowCastingSetting.DoubleSided)
            return true;
        int surfaces = mesh.Mesh?.GetSurfaceCount() ?? 0;
        for (int i = 0; i < surfaces; i++)
        {
            if (!DrawsBothSides(mesh.GetActiveMaterial(i)))
                return false;
        }
        return true;
    }

    // culling is a render_mode in the shader source, read once per shader
    private static readonly ConditionalWeakTable<Shader, StrongBox<bool>> _bothSides = new();

    private static bool DrawsBothSides(Material? material)
    {
        if (material is BaseMaterial3D native)
            return native.CullMode == BaseMaterial3D.CullModeEnum.Disabled;
        if (material is not ShaderMaterial { Shader: { } shader })
            return false;
        if (!_bothSides.TryGetValue(shader, out var known))
        {
            known = new StrongBox<bool>(RendersBothSides(shader.Code));
            _bothSides.AddOrUpdate(shader, known);
        }
        return known.Value;
    }

    private static bool RendersBothSides(string? code)
    {
        if (string.IsNullOrEmpty(code))
            return false;
        for (int at = code.IndexOf("render_mode", System.StringComparison.Ordinal); at >= 0;
             at = code.IndexOf("render_mode", at + 11, System.StringComparison.Ordinal))
        {
            int line = code.LastIndexOf('\n', at) + 1;
            if (code.IndexOf("//", line, at - line, System.StringComparison.Ordinal) >= 0)
                continue;
            int end = code.IndexOf(';', at);
            if (end < 0)
                return false;
            if (code.IndexOf("cull_disabled", at, end - at, System.StringComparison.Ordinal) >= 0)
                return true;
        }
        return false;
    }

    private static void Activate(Mover mover, double now)
    {
        mover.Active = true;
        _activeMovers++;
        Scan(mover, now);
    }

    private static void Scan(Mover mover, double now)
    {
        mover.NextScan = now + RescanSeconds;
        var node = mover.Hook.GeneratedNode3D;
        var root = mover.Hook.Owner?.World?.GodotSceneRoot as Node3D;
        if (node == null || !GodotObject.IsInstanceValid(node) || root == null || !GodotObject.IsInstanceValid(root))
            return;

        var found = node.FindChildren("*", "MeshInstance3D", true, false);
        var casters = new List<MeshInstance3D>();
        foreach (var n in found)
        {
            if (n is not MeshInstance3D mesh)
                continue;
            if (_proxies.TryGetValue(mesh, out var existing))
            {
                if (!mover.Proxies.Contains(existing))
                    casters.Add(mesh);
                continue;
            }
            if (mesh.CastShadow == GeometryInstance3D.ShadowCastingSetting.Off || mesh.Mesh == null || mesh.Skin != null)
                continue;
            if (!CopyCastsAlike(mesh, mesh.CastShadow))
                continue;
            // plain world geometry only, every camera sees the bands so anything on a narrower layer casts itself
            if (mesh.Layers != (uint)Helpers.RenderHelper.PUBLIC_LAYER)
                continue;
            if (mesh.Mesh is ArrayMesh arrayMesh && arrayMesh.GetBlendShapeCount() > 0)
                continue;
            casters.Add(mesh);
        }

        if (mover.Proxies.Count + casters.Count > MaxCastersPerMover)
        {
            mover.TooBig = true;
            return;
        }

        foreach (var mesh in casters)
        {
            if (!_proxies.TryGetValue(mesh, out var proxy))
            {
                proxy = CreateProxy(mesh, root);
                _proxies[mesh] = proxy;
                _countChanged = true;
            }
            proxy.Users++;
            mover.Proxies.Add(proxy);
        }
    }

    private static Proxy CreateProxy(MeshInstance3D source, Node3D root)
    {
        var xf = source.GlobalTransform;
        bool visible = source.IsVisibleInTree();
        var proxy = new Proxy
        {
            Source = source,
            Original = source.CastShadow,
            Visible = visible,
        };
        int surfaces = source.GetSurfaceOverrideMaterialCount();
        for (int band = 0; band < 2; band++)
        {
            var shadow = new MeshInstance3D
            {
                Name = "ShadowCopy",
                Mesh = source.Mesh,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.ShadowsOnly,
                Layers = (uint)(band == 0 ? Helpers.RenderHelper.SHADOW_BAND_0 : Helpers.RenderHelper.SHADOW_BAND_1),
                GIMode = GeometryInstance3D.GIModeEnum.Disabled,
                MaterialOverride = source.MaterialOverride,
                ExtraCullMargin = source.ExtraCullMargin,
                LodBias = source.LodBias,
                VisibilityRangeBegin = source.VisibilityRangeBegin,
                VisibilityRangeBeginMargin = source.VisibilityRangeBeginMargin,
                VisibilityRangeEnd = source.VisibilityRangeEnd,
                VisibilityRangeEndMargin = source.VisibilityRangeEndMargin,
                VisibilityRangeFadeMode = source.VisibilityRangeFadeMode,
            };
            root.AddChild(shadow);
            for (int i = 0; i < surfaces; i++)
                shadow.SetSurfaceOverrideMaterial(i, source.GetSurfaceOverrideMaterial(i));
            shadow.GlobalTransform = xf;
            shadow.Visible = visible;
            proxy.Shadows[band] = shadow;
            proxy.Applied[band] = xf;
        }
        source.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        return proxy;
    }

    private static void Deactivate(Mover mover)
    {
        if (mover.Active)
            _activeMovers--;
        mover.Active = false;
        mover.TooBig = false;
        foreach (var proxy in mover.Proxies)
        {
            if (--proxy.Users > 0)
                continue;
            // a copy already released by Follow may have been replaced since, only the live one controls the objects cast setting
            if (_proxies.TryGetValue(proxy.Source, out var live) && ReferenceEquals(live, proxy))
            {
                _proxies.Remove(proxy.Source);
                _countChanged = true;
                if (GodotObject.IsInstanceValid(proxy.Source) && proxy.Source.CastShadow == GeometryInstance3D.ShadowCastingSetting.Off)
                    proxy.Source.CastShadow = proxy.Original;
            }
            proxy.Free();
        }
        mover.Proxies.Clear();
    }
}
