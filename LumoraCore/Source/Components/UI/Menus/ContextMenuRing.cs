// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// units are the ring canvas's. angles run clockwise in degrees, 0 = right, like on an ArcSegment
internal static class ContextMenuRing
{
    public const float Hub = 60f;
    public const float Inner = 68.5f;
    // outer edge of the ring, it only gets bigger once there are too many slices for their words
    public const float Rim = 162f;
    public const float RimWidth = 3.7f;
    // how far a slice under the pointer stands out past the rim
    public const float Grow = 6f;
    // the curved pieces outside, undo and redo at the top, back and the pages at the bottom
    public const float PieceGap = 8f;
    public const float PieceHeight = 21f;
    // between two pieces
    public const float PieceSplit = 3f;
    private const float PieceLeast = 25f;
    private const int Roomy = 10;

    // a ring always has three places at least, so one slice on its own never goes all the way round
    private const int LeastPlaces = 3;

    public static float2 Direction(float degrees)
    {
        float radians = degrees * (MathF.PI / 180f);
        return new float2(MathF.Cos(radians), -MathF.Sin(radians));
    }

    public static float Wrap(float degrees) => degrees - MathF.Floor(degrees / 360f) * 360f;

    // the short way round, -180 to 180
    public static float Between(float from, float to) => Wrap(to - from + 180f) - 180f;

    public static float Width(int slices) => 360f / System.Math.Max(slices, LeastPlaces);

    // the first slice is straight up with an odd number of them and right beside it with an even one, so there is always a
    // line straight down for back to sit on. two on a ring with nothing outside it go up and down, words have more room there
    public static float Middle(int index, int slices, bool stacked)
    {
        float half = slices % 2 == 0 && !(slices == 2 && stacked) ? 0.5f : 0f;
        return Wrap(270f + (index + half) * 360f / System.Math.Max(slices, 1));
    }

    // a slice keeps room for a ten letter word where its words stand
    public static float RimFor(int slices) => slices <= Roomy ? Rim : MathF.Max(Rim, 48f + 36f / MathF.Sin(MathF.PI / slices));

    public static float Outermost(float rim) => rim + PieceGap + PieceHeight;

    // the two outer corners of a slice. the first is the one nearer twelve o'clock, for a slice at the bottom the one nearer
    // six, its words hang down past the other
    public static (float2 First, float2 Other) Corners(float middle, float width, float radius)
    {
        var at = Direction(middle);
        bool later = at.y < -0.6f ? at.x > 0.001f : at.x <= 0.001f;
        float side = later ? 0.31f * width : -0.31f * width;
        return (Direction(middle + side) * radius, Direction(middle - side) * radius);
    }

    // a piece as wide as its words need, in degrees
    public static float PieceWidth(float content, float rim) => MathF.Max(PieceLeast, content / (rim + PieceGap + PieceHeight * 0.5f) * (180f / MathF.PI));

    // which way a stick has to point for the pieces, they share their directions with the slices under them. undo and redo
    // leave straight up to a slice thats there, the ones at the bottom stand on a line and take a bit of either side. a
    // slice keeps about 25 degrees of its own on a ring of eight - xlinka
    public static (float Start, float Length) Aim(int piece, int pieces, bool top, int slices)
    {
        float middle = top ? 270f : 90f;
        // at the top the first piece is on the left, at the bottom too and clockwise runs right to left there
        float side = top ? 1f : -1f;
        float share = MathF.Min(1f, Width(slices) / 45f);
        if (pieces == 1)
            return (middle - 8f * share, 16f * share);
        if (pieces == 2)
        {
            bool underSlice = top && slices % 2 == 1;
            float near = underSlice ? 13f : 0f;
            float length = underSlice ? 14f : 16f * share;
            float at = (piece == 0 ? -1f : 1f) * side * (near + length * 0.5f);
            return (middle + at - length * 0.5f, length);
        }
        float each = 13f * share;
        return (middle + (piece - 1) * side * each - each * 0.5f, each);
    }

    // how far a box centred on x can reach to either side at height y and still stay off the edges of a slice by margin.
    // 0 = no room. a slice is never wider than a half circle
    public static float Room(float x, float y, float middle, float width, float inner, float outer, float margin)
    {
        float far = outer * outer - y * y;
        if (far <= 0f)
            return 0f;
        far = MathF.Sqrt(far);
        float left = -far, right = far;
        for (int side = -1; side <= 1; side += 2)
        {
            // normal of the straight edge pointing into the slice
            var edge = Direction(middle + side * width * 0.5f);
            var normal = new float2(-edge.y, edge.x) * side;
            float reach = margin - normal.y * y;
            if (MathF.Abs(normal.x) < 1e-5f)
            {
                if (reach > 0f)
                    return 0f;
            }
            else if (normal.x > 0f)
                left = MathF.Max(left, reach / normal.x);
            else
                right = MathF.Min(right, reach / normal.x);
        }
        if (MathF.Abs(y) < inner)
        {
            float hole = MathF.Sqrt(inner * inner - y * y);
            if (x >= hole)
                left = MathF.Max(left, hole);
            else if (x <= -hole)
                right = MathF.Min(right, -hole);
            else
                return 0f;
        }
        return MathF.Max(0f, MathF.Min(right - x, x - left));
    }

    // a group stays on one ring when that costs no extra ring, so the tool entries or the users own dont get split over two
    public static List<List<ContextMenuItem>> Pages(List<ContextMenuItem> items, int limit, bool keepGroups)
    {
        var pages = new List<List<ContextMenuItem>>();
        int least = System.Math.Max(1, (items.Count + limit - 1) / limit);
        var page = new List<ContextMenuItem>();
        int at = 0;
        while (at < items.Count)
        {
            int run = keepGroups ? RunFrom(items, at) : items.Count - at;
            int room = limit - page.Count;
            if (run > room && keepGroups && page.Count > 0 && items.Count - at <= (least - pages.Count - 1) * limit)
            {
                pages.Add(page);
                page = new List<ContextMenuItem>();
                continue;
            }
            int take = System.Math.Min(run, room);
            page.AddRange(items.GetRange(at, take));
            at += take;
            if (page.Count == limit && at < items.Count)
            {
                pages.Add(page);
                page = new List<ContextMenuItem>();
            }
        }
        pages.Add(page);
        return pages;
    }

    private static int RunFrom(List<ContextMenuItem> items, int at)
    {
        int block = Block(items[at].Group), end = at + 1;
        while (end < items.Count && Block(items[end].Group) == block)
            end++;
        return end - at;
    }

    private static int Block(ContextMenuGroup group) => group switch
    {
        ContextMenuGroup.Held => 0,
        ContextMenuGroup.Equip or ContextMenuGroup.Tool => 1,
        ContextMenuGroup.Content => 3,
        _ => 2,
    };
}
