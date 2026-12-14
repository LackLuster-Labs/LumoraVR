// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Math;

namespace Helio.UI;

public interface IUIPointerTarget
{
    RectTransform? RectTransform { get; }
    bool CanInteract { get; }

    bool HitsPoint(in float2 point);

    void NotifyHoverEnter(in UIInteractionContext context);
    void NotifyHoverExit(in UIInteractionContext context);
    void NotifyPress(in UIInteractionContext context);
    // press passed over from another element, held like any press but never acts
    void NotifyPressTakenOver(in UIInteractionContext context) => NotifyPress(in context);
    void NotifyDrag(in UIInteractionContext context);
    void NotifyRelease(in UIInteractionContext context);
    void NotifySubmit(in UIInteractionContext context);

    void NotifyHoverMove(in UIInteractionContext context) { }
}

public interface IUIInteractionCapture : IUIPointerTarget
{
    bool CapturesSubtree(in UIInteractionContext context);
}

// null declines, the pointer then grabs the physical thing it hit -xlinka
public interface IUIGrabSource
{
    IGrabbable? TryGrab(in UIInteractionContext context);
}

// true if it took at least one item, the pointer must not drop it into the world then -xlinka
public interface IUIDropTarget
{
    bool TryReceive(IReadOnlyList<IGrabbable> items, in UIInteractionContext context);
}

// axis is in wheel notches, one per mouse wheel click. the laser converts stick input into notches over time
public interface IUIScrollHandler
{
    bool HandleScroll(in UIInteractionContext context, in float2 axis);
}

public interface IUISecondaryHandler
{
    bool HandleSecondary(in UIInteractionContext context);
}
