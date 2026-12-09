// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;
using Lumora.Core.Math;

namespace Helio.UI;

// needs a Fill child, Progress drives its AnchorMax.x
[ComponentCategory("UI/Helio")]
public sealed class ProgressMeter : UIComponent
{
    // 0..1
    public readonly Sync<float> Progress;

    // declared member, replicates and saves. bar grows left to right
    [OldName("FillAnchorMaxDrive")]
    public readonly FieldDrive<float2> FillMaxAnchor = new();

    public ProgressMeter()
    {
        Progress = new Sync<float>(this, 0f);
    }

    public override void OnStart()
    {
        base.OnStart();
        RebindVisuals();
    }

    public override void OnChanges()
    {
        base.OnChanges();
        UpdateFill();
    }

    // default fill target when none is set, a direct "Fill" child or a "Track"/"Fill" pair
    private void RebindVisuals()
    {
        if (FillMaxAnchor.ShouldApplyDefault && IsMintedHere)
        {
            var fill = Slot?.FindChild("Fill", recursive: false)?.GetComponent<RectTransform>()
                       ?? Slot?.FindChild("Track", recursive: false)?.FindChild("Fill", recursive: false)?.GetComponent<RectTransform>();
            if (fill != null)
                FillMaxAnchor.DriveTarget(fill.AnchorMax);
        }
        UpdateFill();
    }

    private void UpdateFill()
    {
        if (!FillMaxAnchor.IsLinkValid)
            return;

        float t = Progress.Value;
        if (t < 0f) t = 0f;
        if (t > 1f) t = 1f;
        FillMaxAnchor.SetValue(new float2(t, 1f));
    }
}
