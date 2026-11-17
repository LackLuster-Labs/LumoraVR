// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Components.Assets;

namespace Helio.UI;

// each named font is a child slot named after the font -xlinka
[ComponentCategory("UI/Helio")]
public sealed class FontSetGroup : Component
{
    public FontSet? Get(string name)
    {
        if (string.IsNullOrEmpty(name) || Slot == null)
            return null;

        var children = Slot.Children;
        for (int i = 0; i < children.Count; i++)
        {
            var child = children[i];
            if (string.Equals(child.SlotName.Value, name, StringComparison.OrdinalIgnoreCase))
                return child.GetComponent<FontProvider>()?.Asset;
        }
        return null;
    }
}
