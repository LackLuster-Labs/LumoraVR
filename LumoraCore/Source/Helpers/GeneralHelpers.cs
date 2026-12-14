// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Text.RegularExpressions;

namespace Lumora.Core.Helpers;

public static class GeneralHelpers
{
    private static readonly Regex BBCodeRegex = new Regex(@"\[.+?\]", RegexOptions.Compiled);

    public static string StripBBCode(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return text;
        }
        return BBCodeRegex.Replace(text, string.Empty);
    }
}
