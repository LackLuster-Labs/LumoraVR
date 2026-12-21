// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Text;

namespace Lumora.Server.Commands;

// words split on spaces, "quoted words" stay together, \" is a quote inside one - xlinka
public static class CommandText
{
    public const int MaxLine = 2048;

    public static List<string> Split(string? line)
    {
        var words = new List<string>();
        if (string.IsNullOrEmpty(line))
            return words;
        var word = new StringBuilder();
        bool quoted = false, any = false;
        for (int i = 0; i < line.Length && i < MaxLine; i++)
        {
            char c = line[i];
            if (c == '\\' && i + 1 < line.Length && line[i + 1] == '"')
            {
                word.Append('"');
                any = true;
                i++;
                continue;
            }
            if (c == '"')
            {
                quoted = !quoted;
                any = true;
                continue;
            }
            if (!quoted && char.IsWhiteSpace(c))
            {
                if (any)
                {
                    words.Add(word.ToString());
                    word.Clear();
                    any = false;
                }
                continue;
            }
            word.Append(c);
            any = true;
        }
        if (any)
            words.Add(word.ToString());
        return words;
    }
}
