// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Text;
using Lumora.Core.Input;

namespace Lumora.Core.Components.UI.Boards;

// merges two edits made from the same old text. changes in different places both stand, the same change counts once and
// where they meet in the same words the local one wins. the caret goes along with the words it sits in - xlinka
internal static class TextMerge
{
    // in letters out or in. texts further apart than this are a paste over the whole lot, one stretch is good enough
    private const int MostSteps = 300;
    // in letters. two changes with less than this left alone between them count as one
    private const int Joined = 3;

    private readonly record struct Edit(int At, int Out, string In)
    {
        public int End => At + Out;
        public int Grows => In.Length - Out;
    }

    public static string Onto(string old, string mine, string theirs)
    {
        if (mine == old || mine == theirs)
            return theirs;
        if (theirs == old)
            return mine;
        var my = Between(old, mine);
        var their = Between(old, theirs);
        var made = new StringBuilder(theirs.Length + 16);
        int at = 0, m = 0, t = 0;
        while (m < my.Count || t < their.Count)
        {
            bool isMine = t >= their.Count || m < my.Count && my[m].At <= their[t].At;
            int start = isMine ? my[m].At : their[t].At, end = isMine ? my[m].End : their[t].End;
            int fromMine = m, fromTheirs = t;
            if (isMine)
                m++;
            else
                t++;
            // keeps widening the stretch until neither side has another edit touching it
            for (bool more = true; more;)
            {
                more = false;
                while (m < my.Count && Meets(my[m], start, end))
                {
                    end = System.Math.Max(end, my[m++].End);
                    more = true;
                }
                while (t < their.Count && Meets(their[t], start, end))
                {
                    end = System.Math.Max(end, their[t++].End);
                    more = true;
                }
            }
            made.Append(old, at, start - at);
            if (t == fromTheirs)
                made.Append(Of(old, start, end, my, fromMine, m));
            else if (m == fromMine)
                made.Append(Of(old, start, end, their, fromTheirs, t));
            else
                made.Append(Both(start == end, Of(old, start, end, my, fromMine, m), Of(old, start, end, their, fromTheirs, t)));
            at = end;
        }
        made.Append(old, at, old.Length - at);
        return made.ToString();
    }

    private static bool Meets(in Edit edit, int start, int end)
        => edit.At < end || edit.At == end && (start == end || edit.Out == 0 && edit.At == start);

    private static string Both(bool added, string mine, string theirs)
    {
        if (mine == theirs || !added || mine.StartsWith(theirs, StringComparison.Ordinal))
            return mine;
        return theirs.StartsWith(mine, StringComparison.Ordinal) ? theirs : theirs + mine;
    }

    private static string Of(string old, int start, int end, List<Edit> edits, int from, int to)
    {
        var made = new StringBuilder();
        int at = start;
        for (int i = from; i < to; i++)
        {
            made.Append(old, at, edits[i].At - at).Append(edits[i].In);
            at = edits[i].End;
        }
        return made.Append(old, at, end - at).ToString();
    }

    public static int Follow(string old, string now, int caret)
    {
        int at = System.Math.Clamp(caret, 0, old.Length);
        if (old != now)
        {
            int moved = 0;
            foreach (var edit in Between(old, now))
            {
                if (edit.At >= at)
                    break;
                if (edit.End > at)
                {
                    moved += System.Math.Min(at - edit.At, edit.In.Length) - (at - edit.At);
                    break;
                }
                moved += edit.Grows;
            }
            at += moved;
        }
        return TextElements.Floor(now, System.Math.Clamp(at, 0, now.Length));
    }

    // shortest edits from one text to the other, in text order. null steps means too far apart and its one big edit
    private static List<Edit> Between(string from, string to)
    {
        int head = 0, most = System.Math.Min(from.Length, to.Length);
        while (head < most && from[head] == to[head])
            head++;
        int tail = 0;
        while (tail < most - head && from[^(tail + 1)] == to[^(tail + 1)])
            tail++;
        int n = from.Length - head - tail, m = to.Length - head - tail;
        var edits = new List<Edit>();
        if (n == 0 && m == 0)
            return edits;
        var whole = new Edit(head, n, to.Substring(head, m));
        if (n == 0 || m == 0 || Steps(from.AsSpan(head, n), to.AsSpan(head, m)) is not { } steps)
        {
            edits.Add(whole);
            return edits;
        }

        // walk back from the end, every step is one letter removed or added
        int x = n, y = m;
        var cuts = new List<(int X, int Y, int ToX, int ToY)>();
        for (int d = steps.Count - 1; d >= 0 && (x > 0 || y > 0); d--)
        {
            var v = steps[d];
            int k = x - y;
            bool down = k == -d || k != d && Reach(v, d, k - 1) < Reach(v, d, k + 1);
            int before = down ? k + 1 : k - 1;
            int px = d == 0 ? 0 : Reach(v, d, before), py = d == 0 ? 0 : px - before;
            if (d == 0)
                break;
            cuts.Add((px, py, down ? px : px + 1, down ? py + 1 : py));
            (x, y) = (px, py);
        }
        cuts.Reverse();
        for (int i = 0; i < cuts.Count;)
        {
            var (ax, ay, bx, by) = cuts[i++];
            while (i < cuts.Count && cuts[i].X - bx < Joined)
                (bx, by) = (cuts[i].ToX, cuts[i++].ToY);
            edits.Add(new Edit(head + ax, bx - ax, to.Substring(head + ay, by - ay)));
        }
        return edits;
    }

    // letters removed plus letters added
    public static int Apart(string from, string to)
    {
        int apart = 0;
        foreach (var edit in Between(from, to))
            apart += edit.Out + edit.In.Length;
        return apart;
    }

    private static int Reach(int[] v, int d, int k) => v[k + d + 1];

    // Myers diff. how far each diagonal got before step d, one array per d, null past MostSteps
    private static List<int[]>? Steps(ReadOnlySpan<char> a, ReadOnlySpan<char> b)
    {
        int most = System.Math.Min(a.Length + b.Length, MostSteps);
        var v = new int[most * 2 + 3];
        int zero = most + 1;
        var steps = new List<int[]>();
        for (int d = 0; d <= most; d++)
        {
            var kept = new int[d * 2 + 3];
            Array.Copy(v, zero - d - 1, kept, 0, kept.Length);
            steps.Add(kept);
            for (int k = -d; k <= d; k += 2)
            {
                int x = k == -d || k != d && v[zero + k - 1] < v[zero + k + 1] ? v[zero + k + 1] : v[zero + k - 1] + 1;
                int y = x - k;
                while (x < a.Length && y < b.Length && a[x] == b[y])
                {
                    x++;
                    y++;
                }
                v[zero + k] = x;
                if (x >= a.Length && y >= b.Length)
                    return steps;
            }
        }
        return null;
    }
}
