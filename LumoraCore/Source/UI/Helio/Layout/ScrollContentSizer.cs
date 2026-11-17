// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;
using Lumora.Core.Math;
using Helio.UI;

namespace Helio.UI.Layout;

// top-anchored content, only write OffsetMin.y. rect or anchor writes re-mesh the chunk and wipe clip_offset
// runs outside the layout pass where a containers Measured.Preferred reads 0, so sum the child rows heights
// latch on row count cause each write re-meshes. a section collapsing in place leaves slack till a structural change -xlinka
[SingleInstancePerSlot]
[ComponentCategory("UI/Helio/Layout")]
public class ScrollContentSizer : Component
{
    private const float MinContentHeight = 1f;

    // frames the latch stays open after Invalidate. one isnt enough, the sum reads the childrens last laid-out rects
    // so the frame the content changes still measures the old shape and re-latches it
    // four covers the measure/arrange round trip with room to spare
    private const int ReprobeFrames = 4;

    private float _lastPinned = float.NaN;
    private int _lastCount = -1;
    private int _reprobe;

    public override void OnUpdate(float delta)
    {
        var rect = Slot?.GetComponent<RectTransform>();
        if (rect == null || rect.IsDestroyed)
            return;

        float target = ComputeContentHeight(out int counted);
        if (target < MinContentHeight)
            return;

        // never pin below the viewport the flex children squash to a strip and the sizer keeps reading that bloody strip back forever - xlinka
        var viewportRect = Slot?.Parent?.GetComponent<RectTransform>();
        if (viewportRect != null)
        {
            float vpHeight = viewportRect.LocalComputeRect.height;
            if (vpHeight > MinContentHeight && target < vpHeight)
                target = vpHeight;
        }

        bool reprobing = _reprobe > 0;
        if (reprobing)
            _reprobe--;
        if (!reprobing && counted == _lastCount && !float.IsNaN(_lastPinned) && target <= _lastPinned + 0.5f)
            return;

        _lastCount = counted;
        _lastPinned = target;
        // sync fields have no equality gate so an unchanged write still dirties the rect and re-meshes the chunk,
        // compare first
        // panel in another users hand means the holder writes the pin. check first or a pickup race sends the host a
        // refusal -xlinka
        var offsetMin = rect.OffsetMin.Value;
        float drift = offsetMin.y + target;
        if ((drift > 0.01f || drift < -0.01f) && rect.OffsetMin.IsWriteAllowedQuietly())
            rect.OffsetMin.Value = new float2(offsetMin.x, -target);
        var offsetMax = rect.OffsetMax.Value;
        if (offsetMax.y != 0f && rect.OffsetMax.IsWriteAllowedQuietly())
            rect.OffsetMax.Value = new float2(offsetMax.x, 0f);
    }

    // opens the latch a few frames so the pin re-derives from a fresh measure. content that SHRINKS with the same
    // direct-child count has to call this, the latch ignores a collapse nested inside one row
    public void Invalidate()
    {
        _reprobe = ReprobeFrames;
    }

    // real row-sum height incl. spacing/padding, ignores the viewport floor the pin applies. for host panels sizing
    // to their content
    public float MeasureContentHeight(out int rowCount) => ComputeContentHeight(out rowCount);

    private float ComputeContentHeight(out int counted)
    {
        var layout = Slot?.GetComponent<VerticalLayout>();
        float spacing = layout?.Spacing.Value ?? 0f;
        float pad = (layout?.PaddingTop.Value ?? 0f) + (layout?.PaddingBottom.Value ?? 0f);

        float sum = 0f;
        counted = 0;
        var children = Slot!.Children;
        for (int i = 0; i < children.Count; i++)
        {
            var child = children[i];
            if (!child.ActiveSelf.Value)
                continue;
            var childRect = child.GetComponent<RectTransform>();
            if (childRect == null || LayoutSizing.IsIgnored(childRect))
                continue;
            // max of laid-out height and measured preferred, covers rows not laid out yet
            float laidOut = childRect.LocalComputeRect.height;
            float measured = LayoutSizing.Measured(childRect, LayoutDirection.Vertical).Preferred;
            float h = laidOut > measured ? laidOut : measured;
            if (h > 0f)
            {
                sum += h;
                counted++;
            }
        }
        if (counted == 0)
            return 0f;
        return sum + spacing * (counted - 1) + pad;
    }
}
