// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI.Layout;

namespace Lumora.Core.Components.UI;

// sizes set beside a slot's own layout instead of over it. a LayoutElement as it comes outranks the layout next to it and
// throws away what the words inside measured. at the same rank the later one wins, so these go on after the layout - xlinka
internal static class SocialLay
{
    public static Slot Wide(Slot slot, float atLeast = 40f)
    {
        var size = slot.AttachComponent<LayoutElement>();
        size.Precedence.Value = 0;
        size.FlexibleWidth.Value = 1f;
        size.MinWidth.Value = atLeast;
        // asks for no more than that, long words would otherwise press the buttons beside them flat
        size.PreferredWidth.Value = atLeast;
        return slot;
    }

    public static Slot Tall(Slot slot, float height)
    {
        var size = slot.AttachComponent<LayoutElement>();
        size.Precedence.Value = 0;
        size.MinHeight.Value = height;
        size.PreferredHeight.Value = height;
        return slot;
    }
}
