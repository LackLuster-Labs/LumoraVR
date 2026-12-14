// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using Godot;

namespace Lumora.Godot.Helpers;

// The skip_ubershader_above_kb engine patch leaves heavy shaders invisible until their pipelines are ready. - xlinka
// Keep a stand-in with the real material as its next pass until every pipeline for the active window or eye view has drawn. - xlinka
// Switching between window and VR needs new pipelines. Other views retain stock ubershaders and do not count toward readiness. - xlinka
// Stock Godot has no readiness query, so it never holds materials. - xlinka
public sealed class PipelineHold
{
    private const string ReadyCall = "instance_geometry_get_pipelines_ready";
    private const string SkipSetting = "rendering/rendering_device/shaders/skip_ubershader_above_kb";

    private static int _on = -1;

    public static bool On
    {
        get
        {
            if (_on < 0)
                _on = RenderingServer.Singleton.HasMethod(ReadyCall) && ProjectSettings.GetSetting(SkipSetting, 0).AsInt32() > 0 ? 1 : 0;
            return _on == 1;
        }
    }

    private sealed class Held
    {
        public Material? StandIn;
        public Material? Material;
    }

    // one per real material, shared by every surface using it
    private static readonly ConditionalWeakTable<Material, Held> HeldByReal = new();

    private static Material HeldMaterial(Material standIn, Material real)
    {
        var held = HeldByReal.GetValue(real, _ => new Held());
        if (held.Material == null || !ReferenceEquals(held.StandIn, standIn) || !GodotObject.IsInstanceValid(held.Material))
        {
            var material = (Material)standIn.Duplicate();
            material.NextPass = real;
            held.StandIn = standIn;
            held.Material = material;
        }
        return held.Material;
    }

    // released holds, a view change sends them back to their material pass
    private static readonly List<WeakReference<PipelineHold>> LetGo = new();
    private static int _view;
    private static long _viewFrame;

    // screen or eyes started drawing, a body that dropped its stand-in but never drew in that view goes back on hold
    public static void ViewChanged(bool eyes)
    {
        int view = eyes ? 1 : 0;
        if (!On || view == _view)
            return;
        _view = view;
        _viewFrame = (long)global::Godot.Engine.GetFramesDrawn();
        for (int i = LetGo.Count - 1; i >= 0; i--)
        {
            if (!LetGo[i].TryGetTarget(out var hold))
                LetGo.RemoveAt(i);
            else if ((hold._drawnIn & (1 << _view)) == 0)
                hold._rehold();
        }
    }

    // the ready query goes through the render thread, so poll every few frames, not every frame
    private const int AskEveryFrames = 4;

    // Queue readiness queries on the render thread and read them later; direct queries can wait for queued shader builds. With main-thread rendering, the query completes immediately. - xlinka
    private const int NoAnswer = -1;
    private const int No = 0;
    private const int Yes = 1;
    private int _answer = NoAnswer;
    private bool _asking;
    private long _askedAt;

    private readonly Action _rehold;
    private long _since;
    private long _nextAsk;
    private int _drawnIn;
    private bool _holding;
    private bool _release;
    private bool _again;
    private bool _listed;

    // rehold = callback that puts the hook back into its material pass from outside
    public PipelineHold(Action rehold) => _rehold = rehold;

    // start of a material pass, can the holds from last pass go. the renderer drops its ready state whenever the
    // bodys materials change so only query two frames after the last surface went on hold
    public void BeginPass(GeometryInstance3D? body, GeometryInstance3D? copy = null)
    {
        _release = _holding && Drawn(body, copy);
        if (_release)
        {
            _drawnIn |= 1 << _view;
            if (!_listed)
                LetGo.Add(new WeakReference<PipelineHold>(this));
            _listed = true;
        }
        _again = _listed && (_drawnIn & (1 << _view)) == 0;
        _holding = false;
    }

    private bool Drawn(GeometryInstance3D? body, GeometryInstance3D? copy)
    {
        long now = (long)global::Godot.Engine.GetFramesDrawn();
        long since = Math.Max(_since, _viewFrame);
        if (Answered(since))
            return true;
        if (_asking || now - since < 2 || now < _nextAsk)
            return false;
        _nextAsk = now + AskEveryFrames;
        Ask(body, copy, now);
        return Answered(since);
    }

    // only a result queried two frames after the last change counts, the renderer drops older ones
    private bool Answered(long since)
    {
        int answer = Interlocked.Exchange(ref _answer, NoAnswer);
        if (answer == NoAnswer)
            return false;
        _asking = false;
        return answer == Yes && _askedAt - since >= 2;
    }

    private void Ask(GeometryInstance3D? body, GeometryInstance3D? copy, long now)
    {
        var first = InstanceOf(body);
        var second = InstanceOf(copy);
        if (!first.IsValid && !second.IsValid)
            return;
        _asking = true;
        _askedAt = now;
        // always set a result, a failed query would leave the body on its stand-in for good
        RenderThread.Run(() =>
        {
            bool ready = false;
            try
            {
                ready = Ready(first) || Ready(second);
            }
            finally
            {
                Volatile.Write(ref _answer, ready ? Yes : No);
            }
        });
    }

    private static Rid InstanceOf(GeometryInstance3D? instance) =>
        instance != null && GodotObject.IsInstanceValid(instance) ? instance.GetInstance() : default;

    private static bool Ready(Rid instance) =>
        instance.IsValid && RenderingServer.Singleton.Call(ReadyCall, instance).AsBool();

    // material for a surface, null = its real material, else the holding stand-in. a surface already on its real
    // material keeps it unless this body never drew in the current view
    public Material? Wear(Material? current, Material standIn, Material real)
    {
        if (!On || (ReferenceEquals(current, real) && !_again))
            return null;
        var held = HeldMaterial(standIn, real);
        if (ReferenceEquals(current, held))
        {
            if (_release)
                return null;
        }
        else
        {
            _since = (long)global::Godot.Engine.GetFramesDrawn();
        }
        _holding = true;
        return held;
    }
}
