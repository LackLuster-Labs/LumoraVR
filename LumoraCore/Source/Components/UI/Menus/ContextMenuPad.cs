// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// 2D position on a square, x right y up, each -1..1, set by dragging a dot
// two-axis mode gives the position, four-way gives reach up/right/down/left, each 0..1 -xlinka
public sealed class ContextMenuPad
{
    // within this of the centre line an axis snaps to it, within EdgeSnap of an edge it snaps to the edge
    public const float CentreSnap = 0.04f;
    public const float EdgeSnap = 0.03f;

    public Func<float2>? Read { get; set; }

    public Action<float2>? Write { get; set; }

    public bool FourWay { get; set; }

    // up, right, down, left. null or empty names nothing
    public string?[] Labels { get; set; } = new string?[4];

    // dot limits, a way with nothing behind it blocks the dot going that way
    public float2 Min { get; set; } = new(-1f, -1f);

    public float2 Max { get; set; } = new(1f, 1f);

    public float2 Clamp(in float2 at)
        => new(System.Math.Clamp(Finite(at.x), Min.x, Max.x), System.Math.Clamp(Finite(at.y), Min.y, Max.y));

    public float2 Snap(in float2 at) => Clamp(new float2(SnapAxis(at.x), SnapAxis(at.y)));

    public static float SnapAxis(float value)
    {
        value = System.Math.Clamp(Finite(value), -1f, 1f);
        float size = MathF.Abs(value);
        if (size <= CentreSnap)
            return 0f;
        if (size >= 1f - EdgeSnap)
            return MathF.Sign(value);
        return value;
    }

    // reach along one way, up right down left
    public static float Way(in float2 at, int way) => way switch
    {
        0 => MathF.Max(0f, at.y),
        1 => MathF.Max(0f, at.x),
        2 => MathF.Max(0f, -at.y),
        _ => MathF.Max(0f, -at.x),
    };

    private static readonly Localization.LocaleText[] WayNames =
    {
        Localization.LocaleText.Keyed("ContextMenu.Pad.Up", "Up"),
        Localization.LocaleText.Keyed("ContextMenu.Pad.Right", "Right"),
        Localization.LocaleText.Keyed("ContextMenu.Pad.Down", "Down"),
        Localization.LocaleText.Keyed("ContextMenu.Pad.Left", "Left"),
    };

    public string WayName(int way) => Labels.Length > way && Labels[way] is { Length: > 0 } named ? named : WayNames[way].Resolve();

    // brief fits the rings hub, two axes read X and Y, four ways go by first letter
    public string Describe(in float2 at, bool brief)
    {
        var parts = new List<string>(2);
        if (!FourWay)
        {
            if (Max.x > Min.x)
                parts.Add("X " + Percent(at.x));
            if (Max.y > Min.y)
                parts.Add("Y " + Percent(at.y));
            return string.Join("  ", parts);
        }
        for (int way = 0; way < 4; way++)
        {
            float reach = Way(at, way);
            if (reach < 0.005f)
                continue;
            parts.Add((brief ? WayNames[way].Resolve()[..1] : WayName(way)) + " " + Percent(reach));
        }
        return parts.Count == 0 ? Localization.LocaleText.Keyed("ContextMenu.Pad.Center", "Center").Resolve() : string.Join("  ", parts);
    }

    public static string Percent(float value)
    {
        float percent = MathF.Round(System.Math.Clamp(Finite(value), -1f, 1f) * 100f);
        // a rounded -0 prints its sign
        if (percent == 0f)
            percent = 0f;
        return $"{percent:0}%";
    }

    private static float Finite(float value) => float.IsFinite(value) ? value : 0f;
}
