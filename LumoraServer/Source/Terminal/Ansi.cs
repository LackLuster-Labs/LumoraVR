// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Text;

namespace Lumora.Server.Terminal;

// the handful of terminal codes the console uses. a terminal that doesn't know synchronised output ignores those two -
// xlinka
public static class Ansi
{
    public const string Esc = "\u001b[";
    public const string Reset = Esc + "0m";
    public const string Dim = Esc + "2m";
    public const string Bold = Esc + "1m";
    public const string Yellow = Esc + "33m";
    public const string Red = Esc + "31m";
    public const string Cyan = Esc + "36m";
    public const string ClearLine = Esc + "2K";
    public const string ClearToEnd = Esc + "K";
    public const string ClearBelow = Esc + "J";
    public const string Home = Esc + "H";
    public const string HideCursor = Esc + "?25l";
    public const string ShowCursor = Esc + "?25h";
    public const string AltScreenOn = Esc + "?1049h";
    public const string AltScreenOff = Esc + "?1049l";
    public const string SyncOn = Esc + "?2026h";
    public const string SyncOff = Esc + "?2026l";

    // server lines mark a world name between these two, bold on a terminal, gone everywhere else - xlinka
    public const char BoldOpen = '\u0001';
    public const char BoldClose = '\u0002';

    public static string MoveTo(int row, int column) => $"{Esc}{row};{column}H";

    public static string Right(int columns) => columns > 0 ? $"{Esc}{columns}C" : string.Empty;

    public static string Strong(string text) => BoldOpen + text + BoldClose;

    // markers out, or turned into bold - xlinka
    public static string Render(string text, bool colour)
    {
        if (text.IndexOf(BoldOpen) < 0 && text.IndexOf(BoldClose) < 0)
            return text;
        var built = new StringBuilder(text.Length + 8);
        foreach (char c in text)
        {
            if (c == BoldOpen)
            {
                if (colour)
                    built.Append(Bold);
            }
            else if (c == BoldClose)
            {
                if (colour)
                    built.Append(Reset);
            }
            else
            {
                built.Append(c);
            }
        }
        return built.ToString();
    }

    // anything a name or a world could carry that moves the cursor, recolours the terminal or fakes our bold goes, it's
    // someone else's text - xlinka
    public static string Safe(string text)
    {
        bool clean = true;
        foreach (char c in text)
        {
            if (c < ' ' && c != '\n' || c == '\u007f' || c is >= '\u0080' and <= '\u009f')
            {
                clean = false;
                break;
            }
        }
        if (clean)
            return text;
        var built = new StringBuilder(text.Length);
        foreach (char c in text)
        {
            if (c == '\n')
                built.Append('\n');
            else if (c == '\t')
                built.Append(' ');
            else if (c < ' ' || c == '\u007f' || c is >= '\u0080' and <= '\u009f')
                built.Append('?');
            else
                built.Append(c);
        }
        return built.ToString();
    }

    // a name on one line, so it can't start a line of its own - xlinka
    public static string OneLine(string? text) => Safe((text ?? string.Empty).Replace('\n', ' ').Replace('\r', ' '));
}
