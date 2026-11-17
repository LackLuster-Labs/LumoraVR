// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;

namespace Helio.UI.Layout;

[SingleInstancePerSlot]
[ComponentCategory("UI/Helio/Layout")]
public class ContentSizeFitter : UIComputeComponent
{
    public readonly Sync<SizeFit> HorizontalFit;
    public readonly Sync<SizeFit> VerticalFit;

    public ContentSizeFitter()
    {
        HorizontalFit = new Sync<SizeFit>(this, SizeFit.Disabled);
        VerticalFit = new Sync<SizeFit>(this, SizeFit.Disabled);
    }

    protected override void FlagChanges(RectTransform rect)
    {
        // fit-mode change can resize this rect and reflow the parent, full relayout -xlinka
        rect.NotifyComponentsChanged();
    }

    public override void PrepareCompute()
    {
    }
}
