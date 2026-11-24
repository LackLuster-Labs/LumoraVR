// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Core.Components.Avatar;

// Importers may produce channel.shape or collapse equal channel/shape names; accept both.
internal static class FaceShapes
{
    public static int Find(SkinnedMeshRenderer? renderer, string? name)
    {
        if (renderer == null || renderer.IsDestroyed || string.IsNullOrEmpty(name))
            return -1;
        int index = renderer.GetBlendShapeIndex(name);
        if (index >= 0)
            return index;

        int dot = name.LastIndexOf('.');
        string? tail = dot >= 0 && dot < name.Length - 1 ? name[(dot + 1)..] : null;
        if (tail != null)
        {
            index = renderer.GetBlendShapeIndex(tail);
            if (index >= 0)
                return index;
        }
        for (int i = 0; i < renderer.BlendShapeCount; i++)
        {
            var have = renderer.BlendShapeName(i);
            if (string.IsNullOrEmpty(have))
                continue;
            if (have.EndsWith("." + name, StringComparison.Ordinal) || have.StartsWith(name + ".", StringComparison.Ordinal))
                return i;
            if (tail != null && have.EndsWith("." + tail, StringComparison.Ordinal))
                return i;
        }
        return -1;
    }

    // a token is its own name segment not letters inside a word, "_ch" finds "mouth_ch" and "vrc.v_ch" but not
    // "exp_cheshire", "_th" not "tail_thin", "_ou" not "jowls_outer"
    // whole words like "laugh" and single kana match anywhere. every face driver that guesses shapes by name uses this -xlinka
    public static bool HasToken(string name, string token)
    {
        if (token.Length == 0)
            return false;
        if (!char.IsAscii(token[0]) || (token.Length > 3 && !token.Contains('_')))
            return name.Contains(token, StringComparison.Ordinal);
        for (int at = name.IndexOf(token, StringComparison.Ordinal); at >= 0; at = name.IndexOf(token, at + 1, StringComparison.Ordinal))
        {
            int end = at + token.Length;
            bool startsClean = !char.IsAsciiLetter(token[0]) || at == 0 || !char.IsAsciiLetter(name[at - 1]);
            bool endsClean = end == name.Length || !char.IsAsciiLetter(name[end]);
            if (startsClean && endsClean)
                return true;
        }
        return false;
    }

    public static bool HasAnyToken(string name, string[] tokens)
    {
        foreach (var token in tokens)
        {
            if (HasToken(name, token))
                return true;
        }
        return false;
    }

    // 0 = left, 1 = right, -1 = both or neither. from the words or a _L / .L / -L ending
    public static int Side(string lower)
    {
        if (lower.Contains("left", StringComparison.Ordinal))
            return 0;
        if (lower.Contains("right", StringComparison.Ordinal))
            return 1;
        if (EndsWithSideLetter(lower, 'l'))
            return 0;
        if (EndsWithSideLetter(lower, 'r'))
            return 1;
        return -1;
    }

    private static bool EndsWithSideLetter(string s, char side)
    {
        if (s.Length < 2 || s[s.Length - 1] != side)
            return false;
        char sep = s[s.Length - 2];
        return sep == '_' || sep == '.' || sep == '-' || sep == ' ';
    }

    // Skip guessed name variations; an explicitly listed shape suppresses guesses.
    // Prefer driver-named, then shorter synonyms per part; a whole-part match replaces split parts. - xlinka
    public static List<int> KeepPlainest(List<(int Index, string Lower, bool Listed)> shapes, string[] ownWords)
    {
        var keep = new List<int>();
        var byPart = new Dictionary<int, (int Index, string Lower)>();
        foreach (var shape in shapes)
        {
            if (shape.Listed)
                return keep;
            var bare = Bare(shape.Lower);
            bool variation = false;
            foreach (var other in shapes)
            {
                // Smile_L bared is "smilel", inside "mouthsmileleft" but not its base
                if (EndsWithSideLetter(other.Lower, 'l') || EndsWithSideLetter(other.Lower, 'r'))
                    continue;
                var otherBare = Bare(other.Lower);
                variation |= otherBare.Length < bare.Length && bare.Contains(otherBare, StringComparison.Ordinal);
            }
            if (variation)
                continue;
            int part = PartOfFace(shape.Lower);
            if (!byPart.TryGetValue(part, out var have) || Better(shape.Lower, have.Lower, ownWords))
                byPart[part] = (shape.Index, shape.Lower);
        }
        if (byPart.TryGetValue(WholeFace, out var whole))
        {
            keep.Add(whole.Index);
            return keep;
        }
        foreach (var (_, shape) in byPart)
            keep.Add(shape.Index);
        return keep;
    }

    private static bool Better(string lower, string than, string[] ownWords)
    {
        bool own = StartsWithAny(lower, ownWords), thanOwn = StartsWithAny(than, ownWords);
        if (own != thanOwn)
            return own;
        return lower.Length != than.Length ? lower.Length < than.Length : string.CompareOrdinal(lower, than) < 0;
    }

    private static bool StartsWithAny(string lower, string[] words)
    {
        foreach (var word in words)
        {
            if (lower.StartsWith(word, StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    private static string Bare(string lower)
        => lower.Replace("_", "", StringComparison.Ordinal).Replace(".", "", StringComparison.Ordinal)
            .Replace("-", "", StringComparison.Ordinal).Replace(" ", "", StringComparison.Ordinal);

    private const int WholeFace = 0;

    // BrowLowerer lowers a brow, it isn't the lower half of one
    private static int PartOfFace(string lower)
    {
        lower = lower.Replace("lowerer", "", StringComparison.Ordinal);
        return Side(lower) + 1
            + (lower.Contains("upper", StringComparison.Ordinal) ? 4 : 0)
            + (lower.Contains("lower", StringComparison.Ordinal) ? 8 : 0);
    }
}
