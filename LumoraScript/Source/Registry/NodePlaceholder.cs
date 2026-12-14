// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Text;

namespace Lumora.Script;

// Reserve Missing-prefixed names for unconverted nodes. The compiler omits them as unfinished instead of rejecting the whole group. - xlinka
public static class NodePlaceholder
{
    public const string Prefix = "Missing";

    public static string For(string original)
    {
        var name = new StringBuilder(original.Length);
        foreach (char c in original)
        {
            if (char.IsAsciiLetterOrDigit(c))
                name.Append(c);
        }
        if (name.Length == 0)
            name.Append("Node");
        var type = Prefix + name;
        return type.Length > NodePort.MaxNameLength ? type[..NodePort.MaxNameLength] : type;
    }

    public static bool Is(string? type)
        => type != null && type.Length > Prefix.Length && type.StartsWith(Prefix, StringComparison.Ordinal) && NodePort.IsValidName(type);

    // the class it stood for, as far as the saved name kept it
    public static string Original(string type) => Is(type) ? type[Prefix.Length..] : type;
}
