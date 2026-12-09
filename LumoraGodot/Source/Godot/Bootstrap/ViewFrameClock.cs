// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Diagnostics;
using Godot;

namespace Lumora.Source.Godot.Bootstrap;

// exclude runtime pacing and frame-cap waits from view cost - xlinka
// with the draw on its own thread post draw lands on main a flush later and means nothing, main's frame ends where it
// hands the frame over instead, in the last pre draw handler. what follows till the next frame's first work is
// the compositor's wait (xrWaitFrame at the top of the next iteration) or a frame cap, the same wait the post draw
// mark measures with the draw on main - xlinka
internal sealed class ViewFrameClock
{
    private long _drawn;
    private long _resumed;
    private bool _attached;
    private bool _separate;

    public bool Valid => _attached;

    public void Attach(SceneTree tree)
    {
        if (_attached || tree == null)
            return;
        _attached = true;
        _separate = RenderThreadModel.Separate;
        if (_separate)
            RenderingServer.FramePreDraw += OnHandedOver;
        else
            RenderingServer.FramePostDraw += OnDrawn;
        tree.PhysicsFrame += OnResumed;
        tree.ProcessFrame += OnResumed;
    }

    public void Detach(SceneTree? tree)
    {
        if (!_attached)
            return;
        _attached = false;
        if (_separate)
            RenderingServer.FramePreDraw -= OnHandedOver;
        else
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

    // connected again each frame so it stays the last pre draw handler, the latch and the glide before it are view
    // work, not wait
    private void OnHandedOver()
    {
        _drawn = Stopwatch.GetTimestamp();
        _resumed = 0;
        RenderingServer.FramePreDraw -= OnHandedOver;
        RenderingServer.FramePreDraw += OnHandedOver;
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
