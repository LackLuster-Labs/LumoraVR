// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Globalization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Scripting;

// Account-scoped preferences store only values that differ from defaults.
public static class ScriptTextPanelPrefs
{
    public const string SizeKey = "Loom.TextPanel.Size";
    public const string FontKey = "Loom.TextPanel.Font";

    public const float DefaultFont = 16f;
    public const float SmallestFont = 9f;
    public const float LargestFont = 48f;

    public static bool Follows(string key) => key == SizeKey || key == FontKey;

    public static float2 Size
    {
        get
        {
            var text = Settings.ReadValue(SizeKey, string.Empty);
            int comma = text.IndexOf(',');
            if (comma > 0 && float.TryParse(text.AsSpan(0, comma), NumberStyles.Float, CultureInfo.InvariantCulture, out float x)
                && float.TryParse(text.AsSpan(comma + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out float y)
                && float.IsFinite(x) && float.IsFinite(y) && x >= ScriptTextPanel.SmallestSize.x && y >= ScriptTextPanel.SmallestSize.y)
                return new float2(x, y);
            return ScriptTextPanel.PanelSize;
        }
        set
        {
            if (value == ScriptTextPanel.PanelSize)
            {
                Settings.DeleteValue(SizeKey);
                return;
            }
            Settings.WriteValue(SizeKey, MathF.Round(value.x).ToString(CultureInfo.InvariantCulture) + ","
                + MathF.Round(value.y).ToString(CultureInfo.InvariantCulture));
        }
    }

    public static float Font
    {
        get => float.TryParse(Settings.ReadValue(FontKey, string.Empty), NumberStyles.Float, CultureInfo.InvariantCulture, out float size)
               && float.IsFinite(size) ? System.Math.Clamp(size, SmallestFont, LargestFont) : DefaultFont;
        set
        {
            float size = System.Math.Clamp(value, SmallestFont, LargestFont);
            if (size == DefaultFont)
                Settings.DeleteValue(FontKey);
            else
                Settings.WriteValue(FontKey, size.ToString(CultureInfo.InvariantCulture));
        }
    }
}
