// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

internal sealed class SocialCardsTemplate : ListingRowTemplate
{
    public const float Gap = 8f;

    private readonly Dashboard _dash;
    private readonly SocialCard.Cut _cut;
    private readonly Action<SocialEntry, SocialAct> _press;

    public SocialCardsTemplate(Dashboard dash, in SocialCard.Cut cut, Action<SocialEntry, SocialAct> press)
    {
        _dash = dash;
        _cut = cut;
        _press = press;
    }

    public override float Height => _cut.Height;
    public override bool UsesRowBackground => false;

    public override void ConfigureRow(Slot row, ListingStyle style)
    {
    }

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row) => new CardsRow(this, row);

    internal static void Fill(List<SocialCard> cards, IReadOnlyList<SocialEntry> people, int from, int columns, Func<int, SocialCard> make,
        float top, float height)
    {
        for (int i = 0; i < columns; i++)
        {
            int at = from + i;
            bool on = at < people.Count;
            if (!on && at >= cards.Count)
                break;
            while (cards.Count <= at)
                cards.Add(make(cards.Count));
            cards[at].Show(on);
            if (!on)
                continue;
            var rect = SettingsUI.Rect(cards[at].Slot);
            float share = 1f / columns;
            SettingsUI.SetAnchors(rect, new float2(i * share, 1f), new float2((i + 1) * share, 1f));
            SettingsUI.SetOffsets(rect, new float2(i * share * Gap, -(top + height)), new float2(-(columns - 1 - i) * share * Gap, -top));
            cards[at].Bind(people[at]);
        }
    }

    private sealed class CardsRow : ListingRow
    {
        private readonly SocialCardsTemplate _owner;
        private readonly Slot _host;
        private readonly List<SocialCard> _cards = new();

        public IReadOnlyList<SocialCard> Cards => _cards;

        public CardsRow(SocialCardsTemplate owner, Slot host)
        {
            _owner = owner;
            _host = host;
        }

        public override void Bind(ListingItem item)
        {
            if (item is not SocialCardsItem line)
                return;
            Fill(_cards, line.People, 0, line.Columns, Make, 0f, _owner._cut.Height);
            for (int i = line.Columns; i < _cards.Count; i++)
                _cards[i].Show(false);
        }

        private SocialCard Make(int index)
            => new(_owner._dash, SettingsUI.Child(_host, "Card" + index, float2.Zero, float2.One, float2.Zero, float2.Zero), _owner._cut, _owner._press);
    }
}
