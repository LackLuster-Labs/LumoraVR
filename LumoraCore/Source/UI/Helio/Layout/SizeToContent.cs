// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;

namespace Helio.UI.Layout;

[SingleInstancePerSlot]
[ComponentCategory("UI/Helio/Layout")]
public class SizeToContent : CanvasParticipant
{
    [OldName("HorizontalFit")]
    public readonly Sync<ContentFit> Width;
    [OldName("VerticalFit")]
    public readonly Sync<ContentFit> Height;

    public SizeToContent()
    {
        Width = new Sync<ContentFit>(this, ContentFit.Off);
        Height = new Sync<ContentFit>(this, ContentFit.Off);
    }

    protected override void MarkRectDirty(RectTransform rect)
    {
        // fit-mode change can resize this rect and reflow the parent, full relayout -xlinka
        rect.RescanComponents();
    }

    public override void SnapshotState()
    {
    }
}
