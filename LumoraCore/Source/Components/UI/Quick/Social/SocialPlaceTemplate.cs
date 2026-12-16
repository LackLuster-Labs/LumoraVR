// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Layout;
using Helio.UI.Listing;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

internal sealed class SocialPlaceTemplate : ListingRowTemplate
{
    private const float Pad = 12f;
    private const float Head = 42f;
    private const float Under = 10f;
    private const float PictureWidth = 74f;

    private readonly Dashboard _dash;
    private readonly Action<SocialEntry, SocialAct> _press;
    private readonly Action<SocialPlace, SocialAct> _go;

    public SocialPlaceTemplate(Dashboard dash, Action<SocialEntry, SocialAct> press, Action<SocialPlace, SocialAct> go)
    {
        _dash = dash;
        _press = press;
        _go = go;
    }

    public override bool UsesRowBackground => false;

    public override float HeightFor(ListingItem item)
    {
        if (item is not SocialPlaceItem { Place: { } place, Columns: var columns })
            return 60f;
        int lines = (place.Entries.Count + columns - 1) / System.Math.Max(1, columns);
        return Pad + Head + Under + lines * SocialCard.Mini.Height + System.Math.Max(0, lines - 1) * SocialCardsTemplate.Gap + Pad;
    }

    public override void ConfigureRow(Slot row, ListingStyle style)
    {
    }

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row) => new PlaceRow(this, row);

    internal sealed class PlaceRow : ListingRow
    {
        private readonly SocialPlaceTemplate _owner;
        private readonly Slot _host;
        private readonly SocialPicture _picture;
        private readonly Text _name;
        private readonly Text _line;
        private readonly SocialChip _chip;
        private readonly Button _open;
        private readonly List<SocialCard> _cards = new();

        public SocialPlace? Place { get; private set; }
        public SocialChip Chip => _chip;
        public IReadOnlyList<SocialCard> Cards => _cards;

        public PlaceRow(SocialPlaceTemplate owner, Slot host)
        {
            _owner = owner;
            _host = host;
            var dash = owner._dash;
            SettingsUI.Panel(host, BigPaint.Mix(DashTheme.Panel, DashTheme.Surface, 0.4f), BigPaint.CardRim, DashTheme.RadiusCard);
            var head = SettingsUI.Child(host, "Head", new float2(0f, 1f), new float2(1f, 1f), new float2(Pad, -(Pad + Head)), new float2(-Pad, -Pad));
            var row = QuickCentre.Row(head, "Row", 12f, MainAxisAlignment.Start);
            _picture = new SocialPicture(dash, QuickCentre.Box(row, "Picture", PictureWidth, Head), 10f);
            var lines = QuickCentre.Lines(row, "Lines", 4f);
            SocialLay.Wide(lines, 60f);
            _name = QuickCentre.Word(lines, "Name", dash.FontBold.Target ?? dash.FontSemibold.Target ?? dash.Font.Target, 16f, DashTheme.Text, TextHorizontalAlignment.Left).Shrinks();
            _line = QuickCentre.Word(lines, "Line", dash.Font.Target, 12.5f, DashTheme.TextDim, TextHorizontalAlignment.Left).Shrinks();
            _chip = new SocialChip(dash, row, "Go", act => { if (Place != null) owner._go(Place, act); });
            _open = _picture.Slot.AttachComponent<Button>();
            _open.Clicked += (_, _) => { if (Place != null) owner._go(Place, SocialAct.Open); };
        }

        public override void Bind(ListingItem item)
        {
            if (item is not SocialPlaceItem { Place: { } place, Columns: var columns })
                return;
            Place = place;
            ListingStyle.SetText(_name, place.Name);
            ListingStyle.SetText(_line, place.Line);
            bool world = place.Kind == SocialPlace.Sort.World;
            _picture.Bind(place.World, place.Name, world ? "worlds" : place.Kind == SocialPlace.Sort.Hidden ? "lock" : "friends");
            ListingStyle.SetInteractable(_open, place.World != null);
            _chip.Show(place.Deed != null);
            if (place.Deed is { } deed)
                _chip.Set(deed);
            int lines = (place.Entries.Count + columns - 1) / columns;
            float top = Pad + Head + Under;
            for (int line = 0; line < lines; line++)
                SocialCardsTemplate.Fill(_cards, place.Entries, line * columns, columns, Make, top + line * (SocialCard.Mini.Height + SocialCardsTemplate.Gap), SocialCard.Mini.Height);
            for (int i = lines * columns; i < _cards.Count; i++)
                _cards[i].Show(false);
        }

        private SocialCard Make(int index)
        {
            var frame = _host.FindChild("People", recursive: false) ?? SettingsUI.Fill(_host, "People", Pad, 0f, Pad, 0f);
            return new SocialCard(_owner._dash, SettingsUI.Child(frame, "Card" + index, float2.Zero, float2.One, float2.Zero, float2.Zero), SocialCard.Mini, _owner._press);
        }

        public override void Unbind() => Place = null;
    }
}
