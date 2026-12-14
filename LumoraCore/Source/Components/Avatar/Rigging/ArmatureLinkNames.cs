// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Text;

namespace Lumora.Core.Components.Avatar;

// one key per joint however the fuck the garment spelled it, "Left Upper Arm", "UpperArm.L", "upperarm_l",
// "L_UpperArm" and "rig:LeftUpperArm" all come out "l|upperarm", "Hips.001" and "Hips (1)" come out "hips"
// side goes in front so a left arm never meets a right one whatever else the names share -xlinka
public static class ArmatureLinkNames
{
    public const string Container = "armature";

    public static string Key(string? name, string? prefix = null, string? suffix = null)
    {
        if (string.IsNullOrWhiteSpace(name))
            return string.Empty;

        string text = Untag(name.Trim(), prefix, suffix);
        int cut = text.LastIndexOfAny(Namespaces);
        if (cut >= 0 && cut < text.Length - 1)
            text = Untag(text[(cut + 1)..], prefix, suffix);
        text = DropDuplicateMark(text);

        var words = Words(text);
        char side = TakeSide(words);
        var key = new StringBuilder(text.Length + 2);
        foreach (var word in words)
        {
            foreach (char c in word.Text)
            {
                if (char.IsLetterOrDigit(c))
                    key.Append(char.ToLowerInvariant(c));
            }
        }
        if (key.Length == 0)
            return side == '\0' ? string.Empty : side.ToString();
        if (side != '\0')
            key.Insert(0, side + "|");
        return key.ToString();
    }

    // the node a model file wraps its bones in, never a joint of its own
    public static bool IsContainer(string key) => key == Container;

    private static readonly char[] Namespaces = { ':', '|', '/' };

    private static string Untag(string text, string? prefix, string? suffix)
    {
        if (!string.IsNullOrEmpty(prefix) && text.Length > prefix.Length && text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            text = text[prefix.Length..];
        if (!string.IsNullOrEmpty(suffix) && text.Length > suffix.Length && text.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            text = text[..^suffix.Length];
        return text.Trim();
    }

    // duplicate marks ".001" and " (1)", never "_01" thats a real chain number
    private static string DropDuplicateMark(string text)
    {
        while (true)
        {
            int dot = text.LastIndexOf('.');
            if (dot > 0 && dot < text.Length - 1 && AllDigits(text, dot + 1, text.Length))
            {
                text = text[..dot];
                continue;
            }
            if (text.Length > 3 && text[^1] == ')')
            {
                int open = text.LastIndexOf('(');
                if (open > 0 && text[open - 1] == ' ' && AllDigits(text, open + 1, text.Length - 1))
                {
                    text = text[..(open - 1)].TrimEnd();
                    continue;
                }
            }
            return text;
        }
    }

    private static bool AllDigits(string text, int from, int to)
    {
        if (to <= from)
            return false;
        for (int i = from; i < to; i++)
        {
            if (!char.IsDigit(text[i]))
                return false;
        }
        return true;
    }

    private struct Word
    {
        public string Text;
        // split off by a separator or the start, not by a change of case
        public bool Separated;
    }

    private static List<Word> Words(string text)
    {
        var words = new List<Word>();
        var current = new StringBuilder();
        bool separated = true;
        void Flush(bool next)
        {
            if (current.Length > 0)
            {
                words.Add(new Word { Text = current.ToString(), Separated = separated });
                current.Clear();
                separated = next;
            }
            else
            {
                separated |= next;
            }
        }
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (!char.IsLetterOrDigit(c))
            {
                Flush(true);
                continue;
            }
            if (current.Length > 0 && char.IsUpper(c))
            {
                char before = text[i - 1];
                bool afterLower = char.IsLower(before) || char.IsDigit(before);
                bool acronymEnd = char.IsUpper(before) && i + 1 < text.Length && char.IsLower(text[i + 1]);
                if (afterLower || acronymEnd)
                    Flush(false);
            }
            current.Append(c);
        }
        Flush(true);
        return words;
    }

    // "left"/"right" anywhere, a lone L or R first or last, or between separators in the middle like "Arm_L_Upper"
    private static char TakeSide(List<Word> words)
    {
        if (words.Count < 2)
            return '\0';
        for (int i = 0; i < words.Count; i++)
        {
            var word = words[i].Text.ToLowerInvariant();
            if (word is "left" or "right")
            {
                words.RemoveAt(i);
                return word[0];
            }
        }
        for (int i = 0; i < words.Count; i++)
        {
            var word = words[i].Text.ToLowerInvariant();
            if (word is not ("l" or "r"))
                continue;
            bool edge = i == 0 || i == words.Count - 1;
            if (edge || words[i].Separated && words[i + 1].Separated)
            {
                words.RemoveAt(i);
                return word[0];
            }
        }
        return '\0';
    }
}
