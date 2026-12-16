// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;

namespace Lumora.Core.Components.UI;

internal static class BigWords
{
    // smallest size a word shrinks to on the simple menu, past that it gets cut short
    public const float Least = 11.5f;

    public static Text Shrinks(this Text text)
    {
        text.AutoSizeHorizontal.Value = true;
        text.AutoSizeFloor.Value = Least;
        return text;
    }
}
