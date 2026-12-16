// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;

namespace Lumora.Core.Components.UI.Worlds;

internal sealed class SheetPicksTemplate : ListingRowTemplate
{
    private const float Gap = 6f;

    private readonly Dashboard _dash;
    private readonly SettingsFonts _fonts;

    public required SettingsRowFit Fit { get; init; }

    public SheetPicksTemplate(Dashboard dash, SettingsFonts fonts)
    {
        _dash = dash;
        _fonts = fonts;
    }

    public override bool UsesRowBackground => false;
    public override bool Joined => true;

    public override void ConfigureRow(Slot row, ListingStyle style)
    {
    }

    private SettingsRowWords Words(ListingItem item) => Fit.Words(_fonts, item.Label, item.DetailText.IsEmpty ? string.Empty : item.Detail, Fit.Inner);

    public override float HeightFor(ListingItem item)
    {
        float x = 0f, tall = PickChip.Height;
        if (item is SheetPicks picks)
        {
            foreach (var (_, word, _) in picks.Options)
            {
                float wide = System.MathF.Min(Fit.Inner, PickChip.WidthOf(word));
                if (x > 0f && x + wide > Fit.Inner)
                {
                    x = 0f;
                    tall += PickChip.Height + Gap;
                }
                x += wide + Gap;
            }
        }
        return SettingsMetrics.RowPad * 2f + Words(item).Height + SettingsMetrics.StackGap + tall + 4f;
    }

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row)
    {
        SettingsUI.Card(row);
        return new PicksRow { Owner = this, Host = row, LabelText = SheetWords.Label(row, _fonts), HintText = SheetWords.Hint(row, _fonts) };
    }

    internal sealed class PicksRow : ListingRow
    {
        public required SheetPicksTemplate Owner;
        public required Slot Host;
        public required Text LabelText;
        public required Text HintText;
        private readonly List<PickChip> _chips = new();

        public IReadOnlyList<PickChip> Chips => _chips;

        private void Press(int index)
        {
            if (Item is not SheetPicks picks || index >= picks.Options.Count)
                return;
            picks.Press(picks.Options[index].Id);
            if (Item != null)
                Bind(Item);
        }

        public override void Bind(ListingItem item)
        {
            if (item is not SheetPicks picks)
                return;
            float y = SheetWords.Place(LabelText, HintText, item, Owner.Words(item), Owner.Fit.Inner);
            while (_chips.Count < picks.Options.Count)
            {
                int index = _chips.Count;
                _chips.Add(new PickChip(Owner._dash, Host, "Pick" + index, string.Empty, DashTheme.Accent, () => Press(index)));
            }
            for (int i = 0; i < _chips.Count; i++)
            {
                bool on = i < picks.Options.Count;
                ListingStyle.SetActive(_chips[i].Slot, on);
                if (!on)
                    continue;
                var (id, word, tip) = picks.Options[i];
                _chips[i].SetWord(word);
                _chips[i].SetTip(tip);
                _chips[i].Pick(picks.Picked(id));
            }
            PickChip.Flow(_chips, SettingsMetrics.RowInset, y, Owner.Fit.Inner, Gap);
        }

        public override void Unbind()
        {
        }
    }
}
