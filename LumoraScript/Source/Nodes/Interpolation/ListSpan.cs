// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Script;

// span index plus 0..1 t for a position. whole numbers land on span starts, 2 is the start of span 2
// clamped to the ends and NaN maps to the start, so list lerps never overshoot or make their own NaN
internal static class ListSpan
{
    public static void Locate(int spans, float position, out int span, out float t)
    {
        span = 0;
        t = 0f;
        if (spans <= 0 || !(position > 0f))
            return;
        if (position >= spans)
        {
            span = spans - 1;
            t = 1f;
            return;
        }
        float whole = MathF.Floor(position);
        span = (int)whole;
        t = position - whole;
    }

    // at the last item a and b are both the last item so the end lands exactly. false for null or empty list
    public static bool Pair<T>(ScriptList<T>? list, float position, out T a, out T b, out float t)
    {
        a = default!;
        b = default!;
        t = 0f;
        int count = list?.Count ?? 0;
        if (count == 0)
            return false;
        Locate(count - 1, position, out int first, out t);
        int second = Math.Min(first + 1, count - 1);
        if (t >= 1f)
        {
            first = second;
            t = 0f;
        }
        var items = list!.Items;
        a = items[first];
        b = items[second];
        return true;
    }
}
