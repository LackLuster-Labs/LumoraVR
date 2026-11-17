// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Helio.UI;

public enum TextHorizontalAlignment
{
    Left,
    Center,
    Right,
    Justify,
}

public enum TextVerticalAlignment
{
    Top,
    Middle,
    Bottom,
}

public enum TextBlockMeasure
{
    // first line's top to last line's bottom
    LineBoxes,
    // first line's highest glyph to last line's lowest
    Glyphs,
    // one line height above the first baseline down to the last baseline
    Baselines,
}

public enum TextJustification
{
    // word gaps widen, a paragraph's last line stays as is
    WordGaps,
    // glyphs move out in proportion to their place along the line, only on lines at least two thirds full, shorter
    // ones stay as is
    Glyphs,
}
