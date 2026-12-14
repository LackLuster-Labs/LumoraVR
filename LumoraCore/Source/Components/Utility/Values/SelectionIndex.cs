// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Utility;

public static class SelectionIndex
{
    // C# % keeps the dividends sign so a negative index lands outside the list and throws, cheers C#
    // wrap it back in dont clamp, a cycling index should come round to the end not stick at 0 -xlinka
    public static int Wrap(int index, int count)
    {
        if (count <= 0)
            return 0;
        int wrapped = index % count;
        return wrapped < 0 ? wrapped + count : wrapped;
    }
}
