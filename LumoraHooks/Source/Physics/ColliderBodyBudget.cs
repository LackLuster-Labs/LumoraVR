// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Diagnostics;
using Lumora.Core;

namespace Lumora.Godot.Hooks;

// foreground worlds get separate turns, background worlds share a turn so loading cannot starve active floors - xlinka
// loading worlds use a time budget instead of a fixed body count - xlinka
internal static class ColliderBodyBudget
{
    private const int FrontPerFrame = 24;
    private const int BehindPerFrame = 24;
    private const double ArrivingMs = 8.0;
    private const double ArrivalSeconds = 20.0;

    private static readonly long ArrivingTicks = (long)(ArrivingMs * Stopwatch.Frequency / 1000.0);
    private static readonly long VrArrivingTicks = Stopwatch.Frequency / 500; // 2 ms

    private static ulong _behindFrame = ulong.MaxValue;
    private static int _behindMade;

    private static ulong _looseFrame = ulong.MaxValue;
    private static int _looseMade;

    public static bool TakeTurn(WorldHook? hook)
    {
        ulong frame = global::Godot.Engine.GetProcessFrames();
        var world = hook?.Owner;
        if (hook == null || world == null)
        {
            if (frame != _looseFrame)
            {
                _looseFrame = frame;
                _looseMade = 0;
            }
            return _looseMade++ < FrontPerFrame;
        }
        // the world being opened waits behind till its settled, its the one the user is going to
        bool opening = ReferenceEquals(world.WorldManager?.PendingFocusWorld, world);
        if (world.Focus == World.WorldFocus.Background && !opening)
        {
            if (frame != _behindFrame)
            {
                _behindFrame = frame;
                _behindMade = 0;
            }
            return _behindMade++ < BehindPerFrame;
        }
        if (frame != hook.BodyFrame)
        {
            hook.BodyFrame = frame;
            hook.BodiesMade = 0;
            hook.BodyTicks = 0;
        }
        if (opening || Arriving(hook, world))
        {
            if (Engine.PaceVrLoads)
                return hook.BodiesMade++ == 0 || hook.BodyTicks < VrArrivingTicks;
            return hook.BodiesMade++ < FrontPerFrame || hook.BodyTicks < ArrivingTicks;
        }
        return hook.BodiesMade++ < FrontPerFrame;
    }

    // what making the body cost, counted against the world's slice
    public static void Spent(WorldHook? hook, long ticks)
    {
        if (hook != null)
            hook.BodyTicks += ticks;
    }

    private static bool Arriving(WorldHook hook, World world)
        => world.IsLoading || world.IsDrainingArrival || hook.GroundHeld
            || Stopwatch.GetElapsedTime(hook.StartedAt).TotalSeconds < ArrivalSeconds;
}
