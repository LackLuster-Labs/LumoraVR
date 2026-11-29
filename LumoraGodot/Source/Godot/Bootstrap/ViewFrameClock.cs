// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Diagnostics;
using Godot;

namespace Lumora.Source.Godot.Bootstrap;

// exclude runtime pacing and frame-cap waits from view cost - xlinka
// separate rendering has no matching main-thread draw endpoint - xlinka
internal sealed class ViewFrameClock
{
    private long _drawn;
    private long _resumed;
    private bool _attached;

    public bool Valid => _attached && !RenderThreadModel.Separate;

    public void Attach(SceneTree tree)
    {
        if (_attached || tree == null)
            return;
        _attached = true;
        RenderingServer.FramePostDraw += OnDrawn;
        tree.PhysicsFrame += OnResumed;
        tree.ProcessFrame += OnResumed;
    }

    public void Detach(SceneTree? tree)
    {
        if (!_attached)
            return;
        _attached = false;
        RenderingServer.FramePostDraw -= OnDrawn;
        if (tree != null)
        {
            tree.PhysicsFrame -= OnResumed;
            tree.ProcessFrame -= OnResumed;
        }
    }

    private void OnDrawn()
    {
        _drawn = Stopwatch.GetTimestamp();
        _resumed = 0;
    }

    // the first physics step or the process pass after the draw, whichever comes first
    private void OnResumed()
    {
        if (_drawn != 0 && _resumed == 0)
            _resumed = Stopwatch.GetTimestamp();
    }

    // top of the frame, the wait before it in ms or -1. each wait is read once
    public double TakeIdleMs()
    {
        if (!Valid || _drawn == 0 || _resumed == 0 || _resumed < _drawn)
            return -1.0;
        double ms = (_resumed - _drawn) * 1000.0 / Stopwatch.Frequency;
        _drawn = 0;
        _resumed = 0;
        return ms;
    }
}
