// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// a drag moves what it covers, a press without a drag picks it and the next press says where it goes
[ComponentCategory("Hidden")]
public sealed class QuickEditHandle : PointerElement
{
    // gets the point the press landed on, the drag itself only starts a little further on
    internal Action<UIInteractionContext>? Lifted;
    internal Action<UIInteractionContext>? Moved;
    internal Action? Dropped;
    internal Action? Picked;

    private UIInteractionContext _pressed;
    private bool _far;
    private bool _inHand;

    // the canvas calls this every frame of a press, its dragDelta makes a shaky headset beam go further than a mouse
    // the list underneath must never get the drag - xlinka
    public override bool PassDragToParent(in float2 dragDelta)
    {
        _far |= MathF.Abs(dragDelta.x) > DragPassThreshold || MathF.Abs(dragDelta.y) > DragPassThreshold;
        return false;
    }

    protected override void OnPress(in UIInteractionContext context)
    {
        _pressed = context;
        _far = false;
        _inHand = false;
    }

    protected override void OnDrag(in UIInteractionContext context)
    {
        if (!_far)
            return;
        if (!_inHand)
        {
            _inHand = true;
            Lifted?.Invoke(_pressed);
        }
        Moved?.Invoke(context);
    }

    // also called when the pointer leaves the dash or the menu closes
    protected override void OnRelease(in UIInteractionContext context)
    {
        if (_inHand)
            Dropped?.Invoke();
    }

    protected override void OnSubmit(in UIInteractionContext context)
    {
        if (!_inHand)
            Picked?.Invoke();
    }
}
