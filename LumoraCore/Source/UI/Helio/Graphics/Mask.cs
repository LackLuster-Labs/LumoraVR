// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;

namespace Helio.UI;

[ComponentCategory("UI/Helio")]
public sealed class Mask : CanvasParticipant
{
    [OldName("ShowMaskGraphic")]
    public readonly Sync<bool> ShowShape;

    // real GPU stencil masking, the masks shape goes into the stencil buffer and content clips to that exact shape
    // not just the rect
    // false keeps the cheap rect clip. only honored when Canvas.StencilMaskingEnabled is on too -xlinka
    public readonly Sync<bool> StencilMasking;

    public Mask()
    {
        ShowShape = new Sync<bool>(this, false);
        StencilMasking = new Sync<bool>(this, false);
    }

    public override void OnAttach()
    {
        base.OnAttach();
        if (Slot.GetComponent<Graphic>() == null)
        {
            Slot.AttachComponent<Image>();
        }
    }

    protected override void MarkRectDirty(RectTransform rect)
    {
        rect.MarkGraphicDirty();
    }

    public override void SnapshotState()
    {
    }
}
