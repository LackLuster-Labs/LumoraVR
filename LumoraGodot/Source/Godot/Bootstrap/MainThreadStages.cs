// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Diagnostics;
using Godot;
using Lumora.Core.Logging;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Source.Godot.Bootstrap;

// with the draw on its own thread post draw lands on main a flush later, so main's part of the draw ends at the hand
// over, the last pre draw handler. what follows on main till the next physics or process pass is the async
// continuations, audio, the window events and the headset's frame wait, and a stuck frame there must not read as
// drawing - xlinka
internal sealed class MainThreadStages : IDisposable
{
    private const double ResizeLogSeconds = 1.0;

    private readonly SceneTree _tree;
    private readonly Window? _root;
    private readonly bool _separate;
    private long _resizeLogged;
    private int _resizesUnlogged;

    // what main does after the world's turn, the other scene callbacks and with the draw on its own thread the wait
    // for the last frame's draw to finish before this one is handed over
    public static string AfterWorldUpdate { get; private set; } = "scene callbacks after the world update";

    public MainThreadStages(SceneTree tree)
    {
        _tree = tree;
        _separate = RenderThreadModel.Separate;
        if (_separate)
            AfterWorldUpdate = "scene callbacks after the world update, or the wait for the render thread to finish the last frame";
        tree.PhysicsFrame += Physics;
        tree.ProcessFrame += Process;
        if (_separate)
        {
            RenderingServer.FramePreDraw += BeforeHandOver;
            RenderingServer.FramePreDraw += HandedOver;
        }
        else
        {
            RenderingServer.FramePreDraw += BeforeDraw;
            RenderingServer.FramePostDraw += AfterDraw;
        }
        _root = tree.Root;
        if (_root != null)
            _root.SizeChanged += Resized;
        RenderWaits.Start();
    }

    private static void Physics() => MainThreadWatch.SetStage("physics callbacks");
    private void Process()
    {
        MainThreadWatch.SetStage("scene callbacks before the world update");
        if (_resizesUnlogged > 0)
            LogSize(false);
        RenderWaits.Poll();
    }

    private static void BeforeDraw() => MainThreadWatch.SetStage("drawing, presentation or pre-draw callbacks");
    private static void AfterDraw() => MainThreadWatch.SetStage("after the draw, async continuations, audio, window events or waiting for the next frame");
    private static void BeforeHandOver() => MainThreadWatch.SetStage("pre-draw callbacks before the hand over to the render thread");

    // connected again each frame so it stays the last pre draw handler, see ViewFrameClock
    private void HandedOver()
    {
        MainThreadWatch.SetStage("frame handed to the render thread, then async continuations, audio, window events or the headset's frame wait");
        RenderingServer.FramePreDraw -= HandedOver;
        RenderingServer.FramePreDraw += HandedOver;
    }

    // the size the window ended on goes to the watch every time. the log gets a line a second at most, a drag resize
    // stays a line or two and the size it settled on still lands
    private void Resized()
    {
        if (_root == null || !GodotObject.IsInstanceValid(_root))
            return;
        var size = _root.Size;
        MainThreadWatch.NoteWindowResize(size.X, size.Y);
        _resizesUnlogged++;
        LogSize(true);
    }

    private void LogSize(bool changed)
    {
        long now = Stopwatch.GetTimestamp();
        if (_resizeLogged != 0 && (now - _resizeLogged) / (double)Stopwatch.Frequency < ResizeLogSeconds)
            return;
        if (_root == null || !GodotObject.IsInstanceValid(_root))
            return;
        var size = _root.Size;
        int skipped = _resizesUnlogged - 1;
        string more = skipped > 0 ? $" ({skipped} more changes since the last line)" : string.Empty;
        _resizeLogged = now;
        _resizesUnlogged = 0;
        LumoraLogger.Log($"Window: {size.X}x{size.Y}{more}{(changed ? string.Empty : ", settled")}");
    }

    public void Dispose()
    {
        _tree.PhysicsFrame -= Physics;
        _tree.ProcessFrame -= Process;
        if (_separate)
        {
            RenderingServer.FramePreDraw -= BeforeHandOver;
            RenderingServer.FramePreDraw -= HandedOver;
        }
        else
        {
            RenderingServer.FramePreDraw -= BeforeDraw;
            RenderingServer.FramePostDraw -= AfterDraw;
        }
        if (_root != null && GodotObject.IsInstanceValid(_root))
            _root.SizeChanged -= Resized;
    }
}
