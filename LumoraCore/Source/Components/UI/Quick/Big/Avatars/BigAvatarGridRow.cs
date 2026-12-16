// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// one line of cards. the listing only keeps the lines in view alive, so a few hundred avatars cost what a screenful does
internal sealed class BigAvatarGridItem : ListingItem
{
    public readonly List<AvatarShelf.Avatar> Avatars = new();

    public BigAvatarGridItem(string key) : base(key)
    {
    }
}

internal sealed class BigAvatarGridTemplate : ListingRowTemplate
{
    public const float Gap = 12f;
    private const float Narrowest = 150f;
    private const int Most = 8;

    private readonly BigAvatarsPage _page;
    private readonly Dashboard _dash;
    private readonly List<Line> _lines = new();
    private float _cardHeight = 200f;

    public int Columns { get; private set; } = 1;
    public float CardWidth { get; private set; } = Narrowest;

    // pooled, a line out of view holds no avatar
    public IReadOnlyList<Line> Lines => _lines;

    public BigAvatarGridTemplate(BigAvatarsPage page, Dashboard dash)
    {
        _page = page;
        _dash = dash;
    }

    public override float Height => _cardHeight;
    public override bool UsesRowBackground => false;
    public override void ConfigureRow(Slot row, ListingStyle style) { }

    // true when the card size changed and the lines have to be built again
    public bool Fit(float width)
    {
        int columns = System.Math.Clamp((int)((width + Gap) / (Narrowest + Gap)), 1, Most);
        float card = (width - Gap * (columns - 1)) / columns;
        if (columns == Columns && MathF.Abs(card - CardWidth) < 0.01f)
            return false;
        Columns = columns;
        CardWidth = card;
        _cardHeight = BigAvatarCard.HeightFor(card);
        return true;
    }

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row)
    {
        var line = new Line(_page, _dash, this);
        _lines.Add(line);
        return line;
    }

    internal sealed class Line : ListingRow
    {
        private readonly BigAvatarsPage _page;
        private readonly Dashboard _dash;
        private readonly BigAvatarGridTemplate _owner;
        public readonly List<BigAvatarCard> Cards = new();

        public Line(BigAvatarsPage page, Dashboard dash, BigAvatarGridTemplate owner)
        {
            _page = page;
            _dash = dash;
            _owner = owner;
        }

        public override void Bind(ListingItem item)
        {
            if (item is not BigAvatarGridItem line)
                return;
            for (int i = 0; i < line.Avatars.Count; i++)
            {
                if (i == Cards.Count)
                    Cards.Add(new BigAvatarCard(_page, _dash, SettingsUI.Child(Slot, "Card" + i, float2.Zero, new float2(0f, 1f), float2.Zero, float2.Zero)));
                float x = i * (_owner.CardWidth + Gap);
                SettingsUI.SetOffsets(SettingsUI.Rect(Cards[i].Slot), new float2(x, 0f), new float2(x + _owner.CardWidth, 0f));
                ListingStyle.SetActive(Cards[i].Slot, true);
                Cards[i].Bind(line.Avatars[i], _owner.CardWidth);
            }
            for (int i = line.Avatars.Count; i < Cards.Count; i++)
            {
                if (!Cards[i].Slot.ActiveSelf.Value)
                    continue;
                ListingStyle.SetActive(Cards[i].Slot, false);
                Cards[i].LetGo();
            }
        }

        public override void Unbind()
        {
            foreach (var card in Cards)
                card.LetGo();
        }
    }
}
