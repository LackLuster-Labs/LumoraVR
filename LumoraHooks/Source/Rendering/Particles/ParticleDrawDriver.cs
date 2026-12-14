// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Godot;
using Lumora.Godot.Hooks.Particles;
using Lumora.Simulation.Particles;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Godot.Hooks;

// a node per system costs a managed call each a frame plus all the packing on main, near half the frame with
// 300 of them. a system only pulls while godot would process its node so a background world stays put - xlinka
internal sealed partial class ParticleDrawDriver : Node
{
    private static readonly object Gate = new();
    private static readonly List<ParticleSystemHook> Hooks = new();
    private static ParticleSystemHook[] _pulling = Array.Empty<ParticleSystemHook>();
    private static int _pullingCount;
    private static bool _stale = true;
    private static ParticleDrawDriver? _driver;
    private static bool _adding;
    // the caches below are only good while a pass runs - xlinka
    private static bool _inPass;

    private static readonly List<ParticleRendererDraw> Packs = new();
    private static readonly Action<int> PackOne = static i => Packs[i].PackCpu();
    private static bool _packFailureLogged;
    private static bool _pullFailureLogged;

    public static void Add(ParticleSystemHook hook)
    {
        lock (Gate)
        {
            Hooks.Add(hook);
            _stale = true;
        }
        Ensure();
    }

    public static void Remove(ParticleSystemHook hook)
    {
        lock (Gate)
        {
            Hooks.Remove(hook);
            _stale = true;
        }
    }

    public static void QueuePack(ParticleRendererDraw draw) => Packs.Add(draw);

    // read once a pass not once a system - xlinka
    private static readonly List<(Viewport Viewport, ParticleView View)> Views = new();

    public static ParticleView ViewOf(Viewport? viewport)
    {
        if (viewport == null)
            return ParticleView.None;
        if (!_inPass)
            return ParticleSystemHook.ReadView(viewport);
        for (int i = 0; i < Views.Count; i++)
        {
            if (ReferenceEquals(Views[i].Viewport, viewport))
                return Views[i].View;
        }
        var view = ParticleSystemHook.ReadView(viewport);
        Views.Add((viewport, view));
        return view;
    }

    // same deal, one read a pass for every system in that world - xlinka
    private static readonly List<(Node3D Root, Transform3D Transform)> Roots = new();

    public static Transform3D RootTransform(Node3D root)
    {
        if (!_inPass)
            return root.IsInsideTree() ? root.GlobalTransform : Transform3D.Identity;
        for (int i = 0; i < Roots.Count; i++)
        {
            if (ReferenceEquals(Roots[i].Root, root))
                return Roots[i].Transform;
        }
        var transform = root.IsInsideTree() ? root.GlobalTransform : Transform3D.Identity;
        Roots.Add((root, transform));
        return transform;
    }

    private static void Ensure()
    {
        if (_adding || (_driver != null && IsInstanceValid(_driver)))
            return;
        if (global::Godot.Engine.GetMainLoop() is not SceneTree tree || tree.Root == null)
            return;
        _adding = true;
        _driver = new ParticleDrawDriver { Name = "ParticleDrawDriver" };
        tree.Root.CallDeferred(Node.MethodName.AddChild, _driver);
    }

    public override void _EnterTree() => _adding = false;

    public override void _ExitTree()
    {
        if (ReferenceEquals(_driver, this))
            _driver = null;
    }

    public override void _Process(double delta)
    {
        using var godotSideCost = GodotSideCost.Time("ParticleSystemHook");
        // pool steps have to land before anything reads what they publish - xlinka
        Lumora.Core.Components.ParticleSystem.SettleSteps();
        if (_stale)
        {
            lock (Gate)
            {
                _stale = false;
                if (_pulling.Length < Hooks.Count)
                    _pulling = new ParticleSystemHook[System.Math.Max(16, Hooks.Count * 2)];
                int was = _pullingCount;
                Hooks.CopyTo(_pulling);
                _pullingCount = Hooks.Count;
                if (was > _pullingCount)
                    Array.Clear(_pulling, _pullingCount, was - _pullingCount);
            }
        }

        Views.Clear();
        Roots.Clear();
        _inPass = true;
        float dt = (float)delta;
        try
        {
            for (int i = 0; i < _pullingCount; i++)
            {
                var hook = _pulling[i];
                // one system throwing cant take the rest down with it - xlinka
                try
                {
                    if (hook.Pullable)
                        hook.PullRender(dt);
                    else
                        hook.Prime();
                }
                catch (Exception ex)
                {
                    if (!_pullFailureLogged)
                    {
                        _pullFailureLogged = true;
                        LumoraLogger.Error($"ParticleDrawDriver: a system's pull failed: {ex}");
                    }
                }
            }
        }
        finally
        {
            _inPass = false;
        }
        Flush();
        Views.Clear();
        Roots.Clear();
    }

    private static void Flush()
    {
        int count = Packs.Count;
        if (count == 0)
            return;
        try
        {
            // the sim's own pooled fan, Parallel.For allocated its worker state every bloody frame - xlinka
            if (count == 1)
                Packs[0].PackCpu();
            else
                ParallelJobScheduler.Instance.Schedule(PackOne, count);
        }
        catch (Exception ex)
        {
            if (!_packFailureLogged)
            {
                _packFailureLogged = true;
                LumoraLogger.Error($"ParticleDrawDriver: packing failed: {ex}");
            }
        }
        for (int i = 0; i < count; i++)
            Packs[i].Upload();
        Packs.Clear();
    }
}
