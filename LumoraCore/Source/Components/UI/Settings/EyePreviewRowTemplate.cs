// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

internal sealed class EyePreviewRowTemplate : SettingsRowTemplate
{
    private const float PreviewHeight = 112f;

    public EyePreviewRowTemplate(SettingsFonts fonts) : base(fonts) { }

    public override float Height => PreviewHeight + SettingsRowFit.SidePad * 2f;

    protected override float ControlHeight(ListingItem item) => PreviewHeight;

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row)
    {
        var shell = BuildShell(row, clickable: false);
        shell.Control.AttachComponent<EyeTrackingPreview>().Build(Fonts);
        return new PreviewRow { Shell = shell, Fonts = Fonts };
    }

    private sealed class PreviewRow : ListingRow
    {
        public required SettingsRowShell Shell;
        public required SettingsFonts Fonts;

        // a row this tall would otherwise centre the label and drop the hint to the bottom
        public override void Bind(ListingItem item)
        {
            Shell.Bind(item, useDetailAsHint: true);
            if (Shell.Fit is not { Measured: true, Stacked: false } fit)
                return;
            int lines = fit.MeasureLines(Fonts.Body, item.Detail, DashTheme.FontSmall,
                fit.LabelWidth(SettingsMetrics.LabelSplit, SettingsMetrics.LabelGutter));
            float block = SettingsRowFit.StackLabel + fit.HintBand(lines);
            float inset = System.MathF.Max(0f, (PreviewHeight + SettingsRowFit.SidePad * 2f - block) * 0.5f);
            SettingsUI.SetOffsets(Shell.LabelsRect, new float2(SettingsMetrics.RowInset, inset), new float2(-SettingsMetrics.LabelGutter, -inset));
        }
    }
}
