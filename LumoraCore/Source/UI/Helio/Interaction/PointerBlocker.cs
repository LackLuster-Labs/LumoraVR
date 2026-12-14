// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;
using Lumora.Core.Math;

namespace Helio.UI;

[ComponentCategory("UI/Helio")]
public sealed class PointerBlocker : UIComponent
{
    public readonly Sync<bool> Blocks;

    public PointerBlocker()
    {
        Blocks = new Sync<bool>(this, true);
    }

    public bool BlocksPoint(in float2 point)
    {
        return Enabled.Value
            && Blocks.Value
            && Slot != null
            && Slot.IsActive
            && (RectTransform?.ArrangedRect.Contains(point) ?? false);
    }
}
