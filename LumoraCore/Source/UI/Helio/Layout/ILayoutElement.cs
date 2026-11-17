// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Helio.UI.Layout;

// size getters return null when the element has no opinion on that metric
public interface ILayoutElement
{
    float? MinWidth { get; }
    float? PreferredWidth { get; }
    float? FlexibleWidth { get; }

    float? MinHeight { get; }
    float? PreferredHeight { get; }
    float? FlexibleHeight { get; }

    float? Area { get; }

    // higher overrides lower on the same RectTransform
    int Priority { get; }

    LayoutMetric ChangedMetrics { get; }

    void PrepareCompute();
    void ClearChangedMetrics();
    void EnsureValidMetrics(LayoutDirection direction);
    LayoutMetric FilterChangedMetrics(LayoutMetric metrics);
    void LayoutRectWidthChanged();
    void LayoutRectHeightChanged();
}
