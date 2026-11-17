// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;

namespace Helio.UI.Layout;

// Canvas applies this after content-fit
[SingleInstancePerSlot]
[ComponentCategory("UI/Helio/Layout")]
public class AspectRatioConstraint : UIComputeComponent
{
    public enum AspectMode
    {
        // height = width / ratio
        WidthControlsHeight,
        // width = height * ratio
        HeightControlsWidth,
        FitInParent,
        EnvelopeParent,
    }

    // width / height
    public readonly Sync<float> AspectRatio;
    public readonly Sync<AspectMode> Mode;

    public AspectRatioConstraint()
    {
        AspectRatio = new Sync<float>(this, 1f);
        Mode = new Sync<AspectMode>(this, AspectMode.WidthControlsHeight);
    }

    protected override void FlagChanges(RectTransform rect)
    {
        // ratio change resizes this rect and can reflow the parent
        rect.NotifyComponentsChanged();
    }

    public override void PrepareCompute() { }
}
