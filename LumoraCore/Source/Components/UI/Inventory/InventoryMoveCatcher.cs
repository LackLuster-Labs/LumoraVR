// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Lumora.Core.Components.UI.Worlds;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

[ComponentCategory("Hidden")]
public sealed class InventoryMoveCatcher : InteractionElement, IUIInteractionCapture
{
    public Action<UIInteractionContext>? Moved;
    public Action<UIInteractionContext>? Dropped;

    public bool CapturesSubtree(in UIInteractionContext context) => Slot != null && Slot.IsActive;

    protected override void OnHoverMove(in UIInteractionContext context) => Moved?.Invoke(context);

    protected override void OnHoverEnter(in UIInteractionContext context) => Moved?.Invoke(context);

    // only a press made on it drops. a press handed over by the card that just entered carry mode is the pickup press
    protected override void OnPress(in UIInteractionContext context)
    {
        if (!PressHandedOn)
            Dropped?.Invoke(context);
    }
}
