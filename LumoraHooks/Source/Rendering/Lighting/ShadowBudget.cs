// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Godot;
using Lumora.Core;
using Lumora.Core.Components;
using Lumora.Godot.Helpers;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Godot.Hooks;

internal static class ShadowBudget
{
    public sealed class Entry
    {
        internal Light3D? Node;
        internal bool Wants;
        internal bool Visible;
        internal float Opacity;
        internal float Range;
        internal float Brightness;
        internal bool Tracked;
        // still in _entries, an untracked one stays till the next tick sweeps it
        internal bool Listed;
        internal bool Granted;
        internal float Fade;
        internal double GrantedAt;
        internal Light3D? AppliedNode;
        internal bool AppliedEnabled;
        internal float AppliedOpacity = -1f;
        internal int Band;
        internal uint AppliedMask;
    }

    private const double PlanInterval = 0.25;
    private const float FadeSeconds = 0.3f;

    private static readonly object _lock = new();
    private static readonly List<Entry> _entries = new();
    private static ShadowCandidate[] _candidates = new ShadowCandidate[32];
    private static bool _ticking;
    private static volatile bool _replan = true;
    private static bool _unswept;
    private static double _lastPlan = double.NegativeInfinity;
    private static double _lastTick = double.NaN;

    internal static int Budget { get; private set; }
    private static int _loggedBudget = -1;
    private static ulong _atlasViewport;
    private static int _atlasSubdiv = -1;

    // mirror or camera filming the wearer's own body, and when one last did
    private const double HeadHoldSeconds = 1.0;
    private static bool _headFilmed;
    private static double _headFilmedAt = double.NegativeInfinity;
    private static readonly List<SubViewport> _films = new();

    public static void Update(Entry entry, Light3D node, bool wants, bool visible, float opacity, float range, float brightness)
    {
        lock (_lock)
        {
            if (entry.Wants != wants || entry.Visible != visible || !ReferenceEquals(entry.Node, node))
                _replan = true;
            entry.Node = node;
            entry.Wants = wants;
            entry.Visible = visible;
            entry.Opacity = opacity;
            entry.Range = range;
            entry.Brightness = brightness;

            if (wants && !entry.Tracked)
            {
                entry.Tracked = true;
                entry.Granted = false;
                entry.Fade = 0f;
                // back before its sweep, goes to the end like a fresh one so the order stays what it always was
                if (entry.Listed)
                    _entries.Remove(entry);
                entry.Listed = true;
                _entries.Add(entry);
            }
            else if (!wants && entry.Tracked)
            {
                Untrack(entry);
            }
            Apply(entry);
        }

        EnsureTicking();
    }

    public static void Remove(Entry entry)
    {
        lock (_lock)
        {
            if (entry.Tracked)
                Untrack(entry);
            entry.Node = null;
            entry.AppliedNode = null;
        }
    }

    // left listed for the next tick to sweep, removing each one shifted the whole list and a 5000 light tree took
    // 44 ms to delete newest first -xlinka
    private static void Untrack(Entry entry)
    {
        entry.Tracked = false;
        entry.Granted = false;
        entry.Fade = 0f;
        _replan = true;
        _unswept = true;
    }

    // keeps the order, the planner breaks ties by it
    private static void Sweep()
    {
        _unswept = false;
        int kept = 0;
        for (int i = 0; i < _entries.Count; i++)
        {
            var entry = _entries[i];
            if (!entry.Tracked)
            {
                entry.Listed = false;
                continue;
            }
            _entries[kept++] = entry;
        }
        _entries.RemoveRange(kept, _entries.Count - kept);
    }

    // shadow opacity = authored opacity times the handover fade, no shadow pass while the fade is zero
    // compared against the last write, toggling a lights shadow bumps its version and re-renders the map even at the
    // same value, cheers godot
    private static void Apply(Entry entry)
    {
        var node = entry.Node;
        if (node == null || !GodotObject.IsInstanceValid(node))
            return;

        bool enabled = entry.Wants && entry.Fade > 0f;
        float opacity = enabled ? entry.Opacity * entry.Fade : entry.Opacity;

        if (!ReferenceEquals(entry.AppliedNode, node))
        {
            entry.AppliedNode = node;
            entry.AppliedEnabled = !enabled;
            entry.AppliedOpacity = -1f;
            entry.AppliedMask = 0;
        }
        bool wrote = false;
        if (entry.AppliedEnabled != enabled)
        {
            node.ShadowEnabled = enabled;
            entry.AppliedEnabled = enabled;
            wrote = true;
        }
        if (entry.AppliedOpacity != opacity)
        {
            node.ShadowOpacity = opacity;
            entry.AppliedOpacity = opacity;
            wrote = true;
        }
        uint mask = MaskFor(entry, enabled);
        if (entry.AppliedMask != mask)
        {
            node.LightCullMask = mask;
            node.ShadowCasterMask = mask;
            entry.AppliedMask = mask;
            wrote = true;
        }
        if (wrote)
            LightNodeWrites.Touch(node);
    }

    // own band only, MovingShadowCasters steps bands half a period apart so a step re-renders half the lights
    // LOCAL_HEAD_LAYER re-renders shadows every bloody bone move and eyes skip it, left out unless a mirror or camera
    // films it -xlinka
    private static uint MaskFor(Entry entry, bool enabled)
    {
        if (!enabled)
            return ~(uint)RenderHelper.SHADOW_BANDS;
        uint mask = ~(uint)(entry.Band == 1 ? RenderHelper.SHADOW_BAND_0 : RenderHelper.SHADOW_BAND_1);
        if (!_headFilmed)
            mask &= ~(uint)RenderHelper.LOCAL_HEAD_LAYER;
        return mask;
    }

    // called by a mirror or camera about to film the wearer, so the body is in the lights that same frame
    public static void FilmLocalHead()
    {
        double now = Lumora.Core.Engine.Current?.TotalTime ?? 0.0;
        lock (_lock)
        {
            _headFilmedAt = now;
            if (!_headFilmed)
                SetHeadFilmed(true);
        }
    }

    private static void SetHeadFilmed(bool filmed)
    {
        _headFilmed = filmed;
        for (int i = 0; i < _entries.Count; i++)
        {
            if (_entries[i].Tracked)
                Apply(_entries[i]);
        }
    }

    private static bool AnyFilmOnHead()
    {
        _films.Clear();
        RenderTextureHook.CollectLiveViewports(_films);
        CameraPortalHook.CollectLiveViewports(_films);
        for (int i = 0; i < _films.Count; i++)
        {
            var viewport = _films[i];
            if (viewport.RenderTargetUpdateMode != SubViewport.UpdateMode.Always)
                continue;
            var camera = viewport.GetCamera3D();
            if (camera != null && (camera.CullMask & (uint)RenderHelper.LOCAL_HEAD_LAYER) != 0)
                return true;
        }
        return false;
    }

    private static void EnsureTicking()
    {
        if (_ticking || global::Godot.Engine.GetMainLoop() is not SceneTree tree)
            return;
        _ticking = true;
        tree.ProcessFrame += Tick;
        EngineSettings.Changed += () => _replan = true;
    }

    private static void Tick()
    {
        using var godotSideCost = global::Lumora.Godot.Hooks.GodotSideCost.Time("ShadowBudget");
        var engine = Lumora.Core.Engine.Current;
        if (engine == null)
            return;
        double now = engine.TotalTime;
        float dt = double.IsNaN(_lastTick) ? 0f : (float)System.Math.Clamp(now - _lastTick, 0.0, 0.1);
        _lastTick = now;
        bool filming = _entries.Count > 0 && AnyFilmOnHead();

        lock (_lock)
        {
            if (_unswept)
                Sweep();
            if (_entries.Count == 0)
                return;

            if (filming)
                _headFilmedAt = now;
            bool filmed = now - _headFilmedAt < HeadHoldSeconds;
            if (filmed != _headFilmed)
                SetHeadFilmed(filmed);

            if (_replan || now - _lastPlan >= PlanInterval)
            {
                _replan = false;
                _lastPlan = now;
                Plan(now);
            }

            float step = dt / FadeSeconds;
            for (int i = 0; i < _entries.Count; i++)
            {
                var entry = _entries[i];
                float target = entry.Granted ? 1f : 0f;
                if (entry.Fade == target)
                    continue;
                entry.Fade = entry.Fade < target
                    ? System.Math.Min(target, entry.Fade + step)
                    : System.Math.Max(target, entry.Fade - step);
                Apply(entry);
            }
        }
    }

    private static void Plan(double now)
    {
        var camera = RenderHelper.ViewerCamera?.Invoke();
        if (camera == null || !GodotObject.IsInstanceValid(camera) || !camera.IsInsideTree())
            camera = (global::Godot.Engine.GetMainLoop() as SceneTree)?.Root?.GetCamera3D();
        bool haveEye = camera != null && GodotObject.IsInstanceValid(camera) && camera.IsInsideTree();
        Vector3 eye = haveEye ? camera!.GlobalPosition : Vector3.Zero;
        bool headset = haveEye && camera is XRCamera3D;

        int budget = headset ? EngineSettings.ShadowedLightsVR : EngineSettings.ShadowedLights;
        Budget = budget;
        float reach = ShadowBudgetPlanner.BaseReach * EngineSettings.ShadowDistanceScale;
        if (haveEye)
            LayOutAtlas(camera!, budget);

        int count = _entries.Count;
        if (_candidates.Length < count)
            _candidates = new ShadowCandidate[System.Math.Max(count, _candidates.Length * 2)];

        for (int i = 0; i < count; i++)
        {
            var entry = _entries[i];
            var node = entry.Node;
            float score = 0f;
            if (entry.Wants && entry.Visible && node != null && GodotObject.IsInstanceValid(node)
                && node.IsInsideTree() && node.IsVisibleInTree())
            {
                // no camera yet, rank by the lights alone as if the viewer stood at each one
                float distance = haveEye ? eye.DistanceTo(node.GlobalPosition) : 0f;
                score = ShadowBudgetPlanner.Score(distance, entry.Range, entry.Brightness, reach);
            }
            _candidates[i] = new ShadowCandidate
            {
                Score = score,
                Granted = entry.Granted,
                HeldSeconds = (float)(now - entry.GrantedAt),
            };
        }

        var span = _candidates.AsSpan(0, count);
        bool handedOver = false;
        if (ShadowBudgetPlanner.Plan(span, budget) > 0)
        {
            for (int i = 0; i < count; i++)
            {
                var entry = _entries[i];
                bool granted = span[i].Granted;
                if (granted == entry.Granted)
                    continue;
                entry.Granted = granted;
                handedOver = true;
                if (granted)
                {
                    entry.GrantedAt = now;
                    entry.Band = QuieterBand(entry);
                }
                else if (span[i].Score <= 0f)
                {
                    // out of view or out of reach, nothing on screen to fade
                    entry.Fade = 0f;
                    Apply(entry);
                }
            }
        }

        if (handedOver || budget != _loggedBudget)
        {
            _loggedBudget = budget;
            LogGrants(budget, headset, haveEye, eye);
        }
    }

    private static int QuieterBand(Entry entry)
    {
        int zero = 0, one = 0;
        for (int i = 0; i < _entries.Count; i++)
        {
            var other = _entries[i];
            if (ReferenceEquals(other, entry) || !other.Granted)
                continue;
            if (other.Band == 1) one++;
            else zero++;
        }
        return one < zero ? 1 : 0;
    }

    // ONE SLOT SIZE IN THE WHOLE ATLAS
    // godot moves shadows between quadrants by screen size, each move a fresh render, and a failed move re-renders
    // every damn frame till one succeeds
    // equal quadrants leave nothing to move to. two slots per point light, budget plus handovers -xlinka
    private static void LayOutAtlas(Camera3D camera, int budget)
    {
        var viewport = camera.GetViewport();
        if (viewport == null)
            return;
        var subdiv = 2 * (budget + 2) <= 16
            ? Viewport.PositionalShadowAtlasQuadrantSubdiv.Subdiv4
            : Viewport.PositionalShadowAtlasQuadrantSubdiv.Subdiv16;
        ulong id = viewport.GetInstanceId();
        if (id == _atlasViewport && (int)subdiv == _atlasSubdiv)
            return;
        _atlasViewport = id;
        _atlasSubdiv = (int)subdiv;
        for (int quadrant = 0; quadrant < 4; quadrant++)
        {
            if (viewport.GetPositionalShadowAtlasQuadrantSubdiv(quadrant) != subdiv)
                viewport.SetPositionalShadowAtlasQuadrantSubdiv(quadrant, subdiv);
        }
    }

    private static void LogGrants(int budget, bool headset, bool haveEye, Vector3 eye)
    {
        var line = new System.Text.StringBuilder();
        line.Append("Shadow budget: ").Append(ShadowBudgetPlanner.LastGranted).Append(" of ")
            .Append(ShadowBudgetPlanner.LastCandidates).Append(" point/spot lights in reach cast (")
            .Append(budget).Append(" allowed, ").Append(headset ? "headset" : "desktop").Append(')');
        string separator = ": ";
        foreach (var entry in _entries)
        {
            var node = entry.Node;
            if (!entry.Granted || node == null || !GodotObject.IsInstanceValid(node))
                continue;
            var slot = SlotHook.GetSlotFromNode(node);
            line.Append(separator);
            // lamps are mostly slots called "Light", useless, identify by parent
            if (slot?.Parent != null)
                line.Append(slot.Parent.SlotName.Value).Append('/');
            line.Append(slot?.SlotName.Value ?? node.Name.ToString());
            if (haveEye && node.IsInsideTree())
                line.Append(' ').Append(eye.DistanceTo(node.GlobalPosition).ToString("0.0")).Append(" m");
            line.Append(" r ").Append(entry.Range.ToString("0.#"));
            separator = ", ";
        }
        LumoraLogger.Debug(line.ToString());
    }
}
