// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core;

namespace Helio.UI;

[ComponentCategory("UI/Helio")]
public sealed class SpriteSet : Component
{
    public Sprite? Get(string name)
    {
        if (string.IsNullOrEmpty(name) || Slot == null)
            return null;

        var children = Slot.Children;
        for (int i = 0; i < children.Count; i++)
        {
            var child = children[i];
            if (string.Equals(child.SlotName.Value, name, StringComparison.OrdinalIgnoreCase))
                return child.GetComponent<Sprite>();
        }
        // per-peer sprite caches like chat emotes and badges live in local slots, not in Children
        var local = Slot.LocalChildren;
        for (int i = 0; i < local.Count; i++)
        {
            var child = local[i];
            if (string.Equals(child.SlotName.Value, name, StringComparison.OrdinalIgnoreCase))
                return child.GetComponent<Sprite>();
        }
        return null;
    }
}
