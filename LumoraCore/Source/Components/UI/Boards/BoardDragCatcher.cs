// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;

namespace Lumora.Core.Components.UI.Boards;

// covers the whole board while a card is dragged. it takes over the press that picked the card up, so the cards own
// row can be destroyed and the drag still ends where its let go
[ComponentCategory("Hidden")]
public sealed class BoardDragCatcher : PointerElement, IUIInteractionCapture
{
    internal Action<UIInteractionContext>? Moved;
    internal Action<UIInteractionContext>? Dropped;

    public bool CapturesSubtree(in UIInteractionContext context) => Slot is { IsActive: true };

    protected override void OnDrag(in UIInteractionContext context) => Moved?.Invoke(context);

    protected override void OnRelease(in UIInteractionContext context) => Dropped?.Invoke(context);
}
