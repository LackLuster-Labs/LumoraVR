// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

internal sealed class BigAvatarShareTemplate : ListingRowTemplate
{
    private const float CardHeight = 60f;
    private const float Gap = 8f;
    private const float Face = 40f;
    private const float PressWidth = 104f;

    private readonly BigAvatarShare _owner;
    private readonly Dashboard _dash;

    public BigAvatarShareTemplate(BigAvatarShare owner, Dashboard dash)
    {
        _owner = owner;
        _dash = dash;
    }

    public override float Height => CardHeight;
    public override bool UsesRowBackground => false;
    public override void ConfigureRow(Slot row, ListingStyle style) { }
    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row) => new Line(this);

    private sealed class Card
    {
        public Slot Slot = null!;
        public QuickFace Face = null!;
        public Text Name = null!;
        public Text Words = null!;
        public BigAction Press = null!;
        public BigAvatarShare.Person? Person;
    }

    internal sealed class Line : ListingRow
    {
        private readonly BigAvatarShareTemplate _owner;
        private readonly List<Card> _cards = new();

        public Line(BigAvatarShareTemplate owner) => _owner = owner;

        private Card Make(int index)
        {
            var dash = _owner._dash;
            var card = new Card { Slot = SettingsUI.Child(Slot, "Card" + index, float2.Zero, float2.One, float2.Zero, float2.Zero) };
            card.Slot.AttachComponent<DrawBatchRoot>();
            SettingsUI.Panel(card.Slot, BigPaint.Card, BigPaint.CardRim, DashTheme.RadiusCard);
            var semibold = dash.FontSemibold.Target ?? dash.Font.Target;
            var bold = dash.FontBold.Target ?? semibold;
            var face = SettingsUI.Child(card.Slot, "Face", new float2(0f, 0.5f), new float2(0f, 0.5f), new float2(10f, -Face * 0.5f), new float2(10f + Face, Face * 0.5f));
            card.Face = new QuickFace(dash, face, Face, dot: false);
            card.Name = SettingsUI.Label(card.Slot, "Name", bold, 14f, DashTheme.Text, TextHorizontalAlignment.Left,
                float2.Zero, float2.One, new float2(62f, 28f), new float2(-(PressWidth + 20f), -9f));
            card.Name.HitTarget.Value = false;
            card.Words = SettingsUI.Label(card.Slot, "Words", dash.Font.Target, 12.5f, DashTheme.TextDim, TextHorizontalAlignment.Left,
                float2.Zero, float2.One, new float2(62f, 10f), new float2(-(PressWidth + 20f), -32f), shrinkToFit: true);
            card.Words.HitTarget.Value = false;
            card.Press = new BigAction(dash, SettingsUI.Child(card.Slot, "Press", new float2(1f, 0.5f), new float2(1f, 0.5f), new float2(-(PressWidth + 10f), -16f), new float2(-10f, 16f)),
                string.Empty, BigAvatarLocale.Give, ActionColour.Of(ActionColour.Friends), BigAction.Look.Main, () =>
                {
                    if (card.Person is { } person)
                        _owner._owner.Press(person);
                }, centred: true);
            _cards.Add(card);
            return card;
        }

        public override void Bind(ListingItem item)
        {
            if (item is not BigAvatarShare.LineItem line)
                return;
            int columns = _owner._owner.Columns;
            for (int i = 0; i < line.People.Count; i++)
            {
                var card = i < _cards.Count ? _cards[i] : Make(i);
                var person = line.People[i];
                card.Person = person;
                var rect = SettingsUI.Rect(card.Slot);
                SettingsUI.SetAnchors(rect, new float2((float)i / columns, 0f), new float2((float)(i + 1) / columns, 1f));
                SettingsUI.SetOffsets(rect, new float2(i == 0 ? 0f : Gap * 0.5f, 0f), new float2(i == columns - 1 ? 0f : -Gap * 0.5f, 0f));
                ListingStyle.SetActive(card.Slot, true);
                card.Face.Bind(person.Id, person.Name, person.Friend?.AvatarHash, false, null);
                ListingStyle.SetText(card.Name, person.Name);
                ListingStyle.SetText(card.Words, BigAvatarShare.WordsFor(person).Resolve());
                bool has = person.Grant != null;
                ListingStyle.SetTextColor(card.Words, person.Grant is { Status: "accepted" } ? DashTheme.Positive : has ? DashTheme.TextDim : DashTheme.TextMuted);
                card.Press.Set(has ? BigAvatarLocale.TakeBack : BigAvatarLocale.Give, look: has ? BigAction.Look.Plain : BigAction.Look.Main);
                card.Press.SetAvailable(!_owner._owner.Asking);
            }
            for (int i = line.People.Count; i < _cards.Count; i++)
                ListingStyle.SetActive(_cards[i].Slot, false);
        }
    }
}
