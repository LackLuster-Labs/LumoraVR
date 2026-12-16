// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// units are the ring canvas's. the ring is as small as it can get with the plates off each other and off the hub - xlinka
internal static class ContextMenuRing
{
    public const float PlateWidth = 96f;
    public const float PlateHeight = 68f;
    // between two plates, the press areas fill it
    public const float PlateGap = 6f;
    public const float Hub = 66f;
    // from the hub to the nearest plate, the pointer arc runs in it
    private const float HubGap = 9f;

    // the first ring has these places whether they are all taken or not, so an entry stays where it was when another
    // one comes or goes
    public const int HomePlaces = 8;

    // angles run clockwise in degrees, 0 = right
    public static float2 Direction(float degrees)
    {
        float radians = degrees * (MathF.PI / 180f);
        return new float2(MathF.Cos(radians), -MathF.Sin(radians));
    }

    public static float AngleOf(in float2 at) => Wrap(MathF.Atan2(-at.y, at.x) * (180f / MathF.PI));

    public static float Wrap(float degrees) => degrees - MathF.Floor(degrees / 360f) * 360f;

    // openTop puts a gap at twelve oclock and not a plate
    public static float Start(int places, bool openTop) => 270f + (openTop ? 180f / System.Math.Max(places, 1) : 0f);

    // asked for every frame, so every radius is only worked out once
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(int, bool), float> Radii = new();

    public static float RadiusFor(int places, bool openTop) => Radii.GetOrAdd((places, openTop), static key => Smallest(key.Item1, key.Item2));

    private static float Smallest(int places, bool openTop)
    {
        float start = Start(places, openTop);
        float step = 360f / System.Math.Max(places, 1);
        float radius = Hub + HubGap + PlateHeight * 0.5f;
        for (int i = 0; i < places; i++)
        {
            var a = Direction(start + step * i);
            for (int j = i + 1; j < places; j++)
            {
                var b = Direction(start + step * j);
                float across = MathF.Abs(a.x - b.x), up = MathF.Abs(a.y - b.y);
                radius = MathF.Max(radius, MathF.Min(Over(PlateWidth + PlateGap, across), Over(PlateHeight + PlateGap, up)));
            }
            while (Nearest(a * radius, new float2(PlateWidth, PlateHeight)) < Hub + HubGap)
                radius += 0.5f;
        }
        return radius;
    }

    private static float Over(float size, float share) => share > 1e-4f ? size / share : float.MaxValue;

    // at is the box centre measured from the middle of the ring
    public static float Nearest(in float2 at, in float2 size)
        => MathF.Sqrt(Square(MathF.Max(0f, MathF.Abs(at.x) - size.x * 0.5f)) + Square(MathF.Max(0f, MathF.Abs(at.y) - size.y * 0.5f)));

    public static float Furthest(in float2 at, in float2 size)
        => MathF.Sqrt(Square(MathF.Abs(at.x) + size.x * 0.5f) + Square(MathF.Abs(at.y) + size.y * 0.5f));

    private static float Square(float x) => x * x;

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

    // places fill in rows, left then right, so one added at the end moves none before it. middleFirst is for the users own
    // entries and starts with the two middle rows, left and right are the easiest to reach - xlinka
    public static int[] HomeOrder(int places, bool middleFirst)
    {
        var order = new int[places];
        int rows = places / 2, at = 0;
        for (int i = 0; i < rows; i++)
        {
            int row = middleFirst ? MiddleRow(i, rows) : i;
            order[at++] = places - 1 - row;
            order[at++] = row;
        }
        return order;
    }

    // straight down under the hub, none of the ring's own places
    public const int Under = -1;

    // exactly three entries of the users own stand left, right and under the hub so no corner sits empty. entries for the
    // pointer go round them and move none. null when there arent three - xlinka
    public static int[]? ThreeOwn(List<ContextMenuItem> shown)
    {
        int own = 0;
        while (own < shown.Count && shown[own].Group == ContextMenuGroup.Self)
            own++;
        if (own != 3 || shown.Count >= HomePlaces)
            return null;
        var order = new List<int>(HomeOrder(HomePlaces, middleFirst: true));
        order.Insert(2, Under);
        // the bottom row would overlap the one under the hub, seven fit without it
        order.RemoveAt(order.Count - 1);
        return order.ToArray();
    }

    // with four rows the order is 1, 2, 0, 3
    private static int MiddleRow(int index, int rows)
    {
        int upper = (rows - 1) / 2;
        int off = index / 2;
        bool up = rows % 2 == 0 ? index % 2 == 0 : index % 2 == 1;
        return rows % 2 == 0 ? (up ? upper - off : upper + 1 + off) : (index == 0 ? upper : up ? upper - (index + 1) / 2 : upper + index / 2);
    }
}
