// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Core.Components;

public static class NoticePlacement
{
    public static Rect Place(in float2 window, in float2 size, bool right, bool top, float margin, float gap,
        ReadOnlySpan<Rect> obstacles)
    {
        float width = MathF.Min(size.x, MathF.Max(0f, window.x - margin * 2f));
        float height = MathF.Min(size.y, MathF.Max(0f, window.y - margin * 2f));
        float maxX = MathF.Max(margin, window.x - margin - width);
        float maxY = MathF.Max(margin, window.y - margin - height);
        float homeX = right ? maxX : margin;
        float homeY = top ? margin : maxY;
        var best = new Rect(homeX, homeY, width, height);
        float leastOverlap = float.PositiveInfinity;
        float nearest = float.PositiveInfinity;
        int positions = 1 + obstacles.Length * 2;
        for (int x = 0; x < positions; x++)
        {
            float left = x == 0 ? homeX : (x % 2 == 1
                ? obstacles[(x - 1) / 2].x - gap - width : obstacles[(x - 1) / 2].xMax + gap);
            left = System.Math.Clamp(left, margin, maxX);
            for (int y = 0; y < positions; y++)
            {
                float upper = y == 0 ? homeY : (y % 2 == 1
                    ? obstacles[(y - 1) / 2].y - gap - height : obstacles[(y - 1) / 2].yMax + gap);
                upper = System.Math.Clamp(upper, margin, maxY);
                float overlap = 0f;
                foreach (var obstacle in obstacles)
                {
                    float across = MathF.Max(0f, MathF.Min(left + width, obstacle.xMax + gap) - MathF.Max(left, obstacle.x - gap));
                    float down = MathF.Max(0f, MathF.Min(upper + height, obstacle.yMax + gap) - MathF.Max(upper, obstacle.y - gap));
                    overlap += across * down;
                }
                float distance = (left - homeX) * (left - homeX) + (upper - homeY) * (upper - homeY);
                if (overlap > leastOverlap || (overlap == leastOverlap && distance >= nearest))
                    continue;
                best = new Rect(left, upper, width, height);
                leastOverlap = overlap;
                nearest = distance;
            }
        }
        return best;
    }
}
