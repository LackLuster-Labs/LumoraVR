// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Lumora.Core;
using Lumora.Core.Components;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

[ComponentCategory("Hidden")]
public sealed class FpsWidgetPreset : TextWidgetPreset
{
    private const float GraphHeight = 12f;
    private const float GraphInsetX = 8f;
    private const float GraphInsetY = 4f;

    private PerformanceMetrics? _metrics;

    protected override void BuildBackground(Slot root)
    {
        _metrics = root.AttachComponent<PerformanceMetrics>();

        var graphSlot = root.AddSlot("Graph");
        var rect = graphSlot.AttachComponent<RectTransform>();
        rect.AnchorMin.Value = new float2(0f, 0f);
        rect.AnchorMax.Value = new float2(1f, 0f);
        rect.OffsetMin.Value = new float2(GraphInsetX, GraphInsetY);
        rect.OffsetMax.Value = new float2(-GraphInsetX, GraphInsetY + GraphHeight);
        graphSlot.AttachComponent<Mask>();

        var lineSlot = graphSlot.AddSlot("Line");
        var lineRect = lineSlot.AttachComponent<RectTransform>();
        lineRect.AnchorMin.Value = float2.Zero;
        lineRect.AnchorMax.Value = float2.One;
        lineRect.OffsetMin.Value = float2.Zero;
        lineRect.OffsetMax.Value = float2.Zero;

        var recorder = lineSlot.AttachComponent<ValueGraphRecorder>();
        recorder.Source.Target = _metrics.FPS;
        // auto-fit to the recent window, a fixed range pins the line to the top edge above ~120 fps
        recorder.AutoRange.Value = true;

        var graph = lineSlot.AttachComponent<LineGraphMesh>();
        graph.Recorder.Target = recorder;
        graph.Color.Value = DashTheme.Accent;
        // fill under the line stays faint, AccentSoft at 0.18 reads as a solid purple block at this height
        graph.FillColor.Value = DashTheme.Accent.WithAlpha(0.08f);
        graph.Width.Value = 1.5f;
        graph.FillBelow.Value = true;
    }

    protected override void SetupText(Text text)
    {
        var rect = text.RectTransform;
        if (rect != null)
            rect.OffsetMin.Value = new float2(0f, GraphInsetY + GraphHeight);

        var metrics = _metrics ?? text.Slot.AttachComponent<PerformanceMetrics>();
        var driver = text.Slot.AttachComponent<MultiValueTextFormatDriver>();
        driver.Format.Value = "{0:F0} FPS";
        driver.Sources.Add(metrics.FPS);
        driver.Target.Target = text.Content;
        _metrics = null;
    }
}
