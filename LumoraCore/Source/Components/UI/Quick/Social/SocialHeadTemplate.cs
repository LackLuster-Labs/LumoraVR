// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

internal sealed class SocialHeadTemplate : ListingRowTemplate
{
    private readonly Dashboard _dash;

    public SocialHeadTemplate(Dashboard dash) => _dash = dash;

    public override float Height => 22f;
    public override bool UsesRowBackground => false;

    public override void ConfigureRow(Slot row, ListingStyle style)
    {
    }

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row)
    {
        var words = SettingsUI.FillLabel(row, "Words", _dash.FontSemibold.Target ?? _dash.Font.Target, DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Left);
        words.HitTarget.Value = false;
        return new HeadRow(words);
    }

    private sealed class HeadRow : ListingRow
    {
        private readonly Text _words;

        public HeadRow(Text words) => _words = words;

        public override void Bind(ListingItem item)
        {
            if (item is SocialHeadItem head)
                ListingStyle.SetText(_words, head.Words);
        }
    }
}
