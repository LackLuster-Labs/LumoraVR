// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Text;

namespace Lumora.Core.Components.UI.Boards;

internal enum TickKind
{
    None,
    Open,
    Done,
}

// "[ ] milk" and "[x] milk" are tick boxes. kept as plain text so copying, search and anything else can just read it
internal static class TickText
{
    private const string Open = "[ ] ";
    private const string Done = "[x] ";

    public static TickKind Read(string line, out string words)
    {
        if (line.StartsWith(Open, StringComparison.Ordinal) || line == "[ ]")
        {
            words = line.Length > 3 ? line[4..] : string.Empty;
            return TickKind.Open;
        }
        if (line.StartsWith(Done, StringComparison.OrdinalIgnoreCase) || line is "[x]" or "[X]")
        {
            words = line.Length > 3 ? line[4..] : string.Empty;
            return TickKind.Done;
        }
        words = line;
        return TickKind.None;
    }

    public static string Write(TickKind kind, string words) => kind switch
    {
        TickKind.Open => Open + words,
        TickKind.Done => Done + words,
        _ => words,
    };

    // typed shortcuts, "[] ", "[ ] " or "[x] " at the start of a plain line turns it into a tick box
    public static bool Typed(string line, out TickKind kind, out string words)
    {
        kind = Read(line, out words);
        if (kind != TickKind.None)
            return line.Length > 3;
        if (!line.StartsWith("[] ", StringComparison.Ordinal))
            return false;
        kind = TickKind.Open;
        words = line[3..];
        return true;
    }

    public static (int Done, int All) Count(string? text)
    {
        int done = 0, all = 0;
        foreach (var line in Lines(text))
        {
            switch (Read(line, out _))
            {
                case TickKind.Done: done++; all++; break;
                case TickKind.Open: all++; break;
            }
        }
        return (done, all);
    }

    public static string[] Lines(string? text) => (text ?? string.Empty).Split('\n');

    public static string Gist(string? text, int length)
    {
        if (string.IsNullOrEmpty(text))
            return string.Empty;
        var gist = new StringBuilder();
        int at = 0;
        while (at < text.Length && gist.Length < length)
        {
            int end = text.IndexOf('\n', at);
            if (end < 0)
                end = text.Length;
            Read(text.Substring(at, System.Math.Min(end - at, length + 8)), out string words);
            words = words.Trim();
            if (words.Length > 0)
            {
                if (gist.Length > 0)
                    gist.Append("  ·  ");
                gist.Append(words);
            }
            at = end + 1;
        }
        return gist.Length > length ? Lumora.Core.Input.TextElements.Cut(gist.ToString(), length) : gist.ToString();
    }
}
