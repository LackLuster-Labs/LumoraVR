// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

internal sealed class DashDockLayout
{
    public Rect Bounds { get; private init; }
    public Rect[] Plates { get; private init; } = Array.Empty<Rect>();
    public float[] SeparatorCenters { get; private init; } = Array.Empty<float>();
    public float Scale { get; private init; }
    public bool Vertical { get; private init; }

    private static Rect Available(float2 canvas) => new(Dashboard.Outer,
        Dashboard.IslandTop + Dashboard.IslandHeight + Dashboard.DeskTopGap,
        MathF.Max(1f, canvas.x - Dashboard.Outer * 2f),
        MathF.Max(1f, canvas.y - Dashboard.IslandTop - Dashboard.IslandHeight - Dashboard.DeskTopGap - Dashboard.Outer));

    public static Rect DeskRect(float2 canvas, EngineSettings.HotbarEdge edge)
    {
        var rect = Available(canvas);
        float reserve = DashDock.Width + Dashboard.DockGap;
        switch (edge)
        {
            case EngineSettings.HotbarEdge.Right:
                rect.width -= reserve;
                break;
            case EngineSettings.HotbarEdge.Top:
                rect.y += reserve;
                rect.height -= reserve;
                break;
            case EngineSettings.HotbarEdge.Bottom:
                rect.height -= reserve;
                break;
            default:
                rect.x += reserve;
                rect.width -= reserve;
                break;
        }
        rect.width = MathF.Max(1f, rect.width);
        rect.height = MathF.Max(1f, rect.height);
        return rect;
    }

    public static DashDockLayout Calculate(float2 canvas, EngineSettings.HotbarEdge edge,
        EngineSettings.HotbarAlignment alignment, float spacing, ReadOnlySpan<int> groups)
    {
        var available = Available(canvas);
        bool vertical = edge is EngineSettings.HotbarEdge.Left or EngineSettings.HotbarEdge.Right;
        spacing = float.IsFinite(spacing) ? System.Math.Clamp(spacing, 0f, 24f) : DashDock.Gap;
        float naturalLength = DashDock.Pad * 2f + groups.Length * DashDock.Plate;
        for (int i = 1; i < groups.Length; i++)
            naturalLength += spacing + (groups[i] != groups[i - 1] ? 5f : 0f);
        float availableLength = vertical ? available.height : available.width;
        float scale = MathF.Min(1f, availableLength / naturalLength);
        float length = naturalLength * scale;
        float along = alignment switch
        {
            EngineSettings.HotbarAlignment.Start => 0f,
            EngineSettings.HotbarAlignment.End => availableLength - length,
            _ => (availableLength - length) * 0.5f,
        };
        var bounds = vertical
            ? new Rect(edge == EngineSettings.HotbarEdge.Right ? available.xMax - DashDock.Width : available.x,
                available.y + along, DashDock.Width, length)
            : new Rect(available.x + along,
                edge == EngineSettings.HotbarEdge.Bottom ? available.yMax - DashDock.Width : available.y,
                length, DashDock.Width);
        var plates = new Rect[groups.Length];
        var separators = new List<float>();
        float plate = DashDock.Plate * scale;
        float cursor = DashDock.Pad * scale;
        float cross = (DashDock.Width - plate) * 0.5f;
        for (int i = 0; i < groups.Length; i++)
        {
            if (i > 0)
            {
                bool separator = groups[i] != groups[i - 1];
                float gap = (spacing + (separator ? 5f : 0f)) * scale;
                if (separator)
                    separators.Add(cursor + gap * 0.5f);
                cursor += gap;
            }
            plates[i] = vertical ? new Rect(cross, cursor, plate, plate) : new Rect(cursor, cross, plate, plate);
            cursor += plate;
        }
        return new DashDockLayout
        {
            Bounds = bounds,
            Plates = plates,
            SeparatorCenters = separators.ToArray(),
            Scale = scale,
            Vertical = vertical,
        };
    }

    public static Rect TipRect(float2 canvas, EngineSettings.HotbarEdge edge, Rect dock, Rect plate, float width)
    {
        float availableWidth = edge switch
        {
            EngineSettings.HotbarEdge.Left => canvas.x - Dashboard.Outer - dock.xMax - 8f,
            EngineSettings.HotbarEdge.Right => dock.x - 8f - Dashboard.Outer,
            _ => canvas.x - Dashboard.Outer * 2f,
        };
        width = MathF.Min(MathF.Max(1f, availableWidth), MathF.Max(80f, width));
        float left, top;
        switch (edge)
        {
            case EngineSettings.HotbarEdge.Right:
                left = dock.x - 8f - width;
                top = plate.Center.y - 16f;
                break;
            case EngineSettings.HotbarEdge.Top:
                left = plate.Center.x - width * 0.5f;
                top = dock.yMax + 8f;
                break;
            case EngineSettings.HotbarEdge.Bottom:
                left = plate.Center.x - width * 0.5f;
                top = dock.y - 8f - 32f;
                break;
            default:
                left = dock.xMax + 8f;
                top = plate.Center.y - 16f;
                break;
        }
        left = MathF.Max(Dashboard.Outer, MathF.Min(left, canvas.x - Dashboard.Outer - width));
        top = MathF.Max(Dashboard.Outer, MathF.Min(top, canvas.y - Dashboard.Outer - 32f));
        return new Rect(left, top, width, 32f);
    }
}
