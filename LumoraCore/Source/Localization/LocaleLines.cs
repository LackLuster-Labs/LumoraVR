// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Core.Localization;

// for anything that keeps resolved text outside its sync fields, like list items and caches
public interface ILocaleLineHolder
{
    // on the userspace thread, right after a language switch. keys goes from a line's string object to its key
    void SwapLines(Dictionary<string, string> keys);
}

// turns lines resolved in another language into this one. only a string that still is a table's own object counts, a name
// that happens to read the same is left alone - xlinka
public static class LocaleLines
{
    public static string Swap(string shown, Dictionary<string, string> keys)
        => !string.IsNullOrEmpty(shown) && keys.TryGetValue(shown, out var key) ? new LocaleText(key, shown, null).Resolve() : shown;

    // resolved text comes back keyed so it follows every later language switch too
    public static LocaleText Swap(in LocaleText text, Dictionary<string, string> keys)
    {
        if (!text.IsKey)
            return text.Args == null && !string.IsNullOrEmpty(text.Fallback) && keys.TryGetValue(text.Fallback!, out var key)
                ? new LocaleText(key, text.Fallback, null) : text;
        if (text.Args == null)
            return text;
        object[]? args = null;
        for (int i = 0; i < text.Args.Length; i++)
        {
            if (text.Args[i] is not string { Length: > 0 } shown || !keys.TryGetValue(shown, out var key))
                continue;
            args ??= (object[])text.Args.Clone();
            args[i] = new LocaleText(key, shown, null);
        }
        return args == null ? text : text.WithArgs(args);
    }

    public static IReadOnlyList<string> Swap(IReadOnlyList<string> shown, Dictionary<string, string> keys)
    {
        string[]? swapped = null;
        for (int i = 0; i < shown.Count; i++)
        {
            string line = Swap(shown[i], keys);
            if (ReferenceEquals(line, shown[i]))
                continue;
            if (swapped == null)
            {
                swapped = new string[shown.Count];
                for (int j = 0; j < swapped.Length; j++)
                    swapped[j] = shown[j];
            }
            swapped[i] = line;
        }
        return swapped ?? shown;
    }
}
