// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Godot;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Source.Godot.Input.Drivers;

// log sudden tracker movement against the head once per second to detect external calibration loss - xlinka
internal static class TrackerSpaceWatch
{
    private const string HeadTracker = "head";
    private const string DefaultPose = "default";
    private const double EverySeconds = 1.0;
    private const float JumpMetres = 1f;
    private const int MostLines = 40;

    private static readonly Dictionary<string, Vector3> Offsets = new();
    private static double _wait;
    private static int _lines;
    private static ulong _recenteredMs;

    public static void NoteRecenter()
    {
        _recenteredMs = Time.GetTicksMsec();
        Say($"OpenXR: pose recentered; {Describe()}");
    }

    public static void Update(double delta)
    {
        _wait -= delta;
        if (_wait > 0.0 || _lines >= MostLines)
            return;
        _wait = EverySeconds;
        if (!TryHead(out var head))
            return;
        foreach (var (name, tracker) in Positional())
        {
            var offset = tracker.Origin - head;
            if (Offsets.TryGetValue(name, out var last))
            {
                float moved = (offset - last).Length();
                if (moved >= JumpMetres)
                    Say($"OpenXR: '{name}' moved {moved:0.00} m against the head in a second, {SinceRecenter()}");
            }
            Offsets[name] = offset;
        }
    }

    private static string SinceRecenter()
        => _recenteredMs == 0 ? "no recenter this run" : $"last recenter {(Time.GetTicksMsec() - _recenteredMs) / 1000} s ago";

    private static string Describe()
    {
        if (!TryHead(out var head))
            return "no head pose";
        var parts = new List<string> { $"head {head:0.00}" };
        foreach (var (name, tracker) in Positional())
            parts.Add($"'{name}' off the head {tracker.Origin - head:0.00}");
        return string.Join(", ", parts);
    }

    private static void Say(string line)
    {
        if (_lines++ < MostLines)
            LumoraLogger.Log(line);
    }

    private static bool TryHead(out Vector3 at)
    {
        at = default;
        if (XRServer.GetTracker(HeadTracker) is not XRPositionalTracker tracker)
            return false;
        var pose = tracker.GetPose(DefaultPose);
        if (pose == null || !pose.HasTrackingData)
            return false;
        at = pose.Transform.Origin;
        return true;
    }

    private static IEnumerable<(string Name, Transform3D Tracker)> Positional()
    {
        var all = XRServer.GetTrackers((int)XRServer.TrackerType.Any);
        foreach (var pair in all)
        {
            string name = pair.Key.AsString();
            if (name == HeadTracker || pair.Value.AsGodotObject() is not XRPositionalTracker tracker)
                continue;
            var pose = tracker.GetPose(DefaultPose);
            if (pose != null && pose.HasTrackingData)
                yield return (name, pose.Transform);
        }
    }
}
