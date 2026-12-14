// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Globalization;

namespace Lumora.Script;

[Node("Strings/Parse Number", Hidden = true, Description = "Retired: use Parse set to float. The number in text, with a point for decimals; ok is false, and the value 0, when it is not one. Unlike Parse it also refuses NaN, Infinity and numbers too big for a float.")]
public sealed class ParseNumber : ValueNode
{
    [return: Port("value")]
    public static float Run(string? text, out bool ok)
    {
        // float.TryParse also happily takes "NaN", "Infinity" and overflow, none of those count as a number here
        ok = float.TryParse(text?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float value) && float.IsFinite(value);
        return ok ? value : 0f;
    }
}
