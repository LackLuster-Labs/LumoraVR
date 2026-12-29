// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

internal sealed class SettingsSectionTemplate : ListingRowTemplate
{
    private readonly SettingsFonts _fonts;

    public SettingsSectionTemplate(SettingsFonts fonts) => _fonts = fonts;

    public override float Height => SettingsMetrics.SectionHeight * EngineSettings.TextScale;
    public override bool UsesRowBackground => false;
    public override float GapAbove => 4f;
    public override float GapTo(ListingRowTemplate next, float spacing) => 0f;
    public override void ConfigureRow(Slot row, ListingStyle style) { }

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row)
    {
        var text = SettingsUI.Label(row, "Section", _fonts.Medium, DashTheme.FontSmall, DashTheme.TextDim,
            TextHorizontalAlignment.Left, float2.Zero, float2.One, new float2(2f, 7f), new float2(-2f, 0f), shrinkToFit: true);
        text.HitTarget.Value = false;
        return new SectionRow { Text = text };
    }

    private sealed class SectionRow : ListingRow
    {
        public required Text Text;

        public override void Bind(ListingItem item) => ListingStyle.SetText(Text, item.Label);
    }
}
