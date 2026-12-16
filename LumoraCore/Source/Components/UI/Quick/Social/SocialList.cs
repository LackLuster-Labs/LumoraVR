// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// the scrolled list every social page is made of, only the rows on show exist
internal sealed class SocialList
{
    // the small menu has hardly any margin so it gets a thin scrollbar
    private const float ThinBar = 0.36f;

    public readonly Slot Slot;
    public readonly ListingView View;
    private readonly ListingItemSource _items = new();
    private readonly DashScrollbar _bar;

    public ListingItemSource Items => _items;

    // spacing under the rows, 8 between cards. foot = room left under the bar
    public SocialList(Dashboard dash, Slot host, in SocialCard.Cut cut, Action<SocialEntry, SocialAct> press,
        Action<SocialPlace, SocialAct>? place = null, float spacing = 8f, bool thinBar = false, float foot = 0f)
    {
        Slot = host;
        var viewport = SettingsUI.Fill(host, "Viewport");
        var templates = new ListingTemplateMapper { DefaultHeight = cut.Height };
        templates.MapKind(SocialCardsItem.KindWide, new SocialCardsTemplate(dash, cut, press));
        templates.MapKind(SocialHeadItem.KindHead, new SocialHeadTemplate(dash));
        templates.MapKind(SocialNoteItem.KindNote, new SocialNoteTemplate(dash));
        templates.MapKind(SocialHereItem.KindHere, new SocialHereTemplate(dash, press));
        templates.MapKind(SocialChatItem.KindChat, new SocialChatTemplate(dash, press));
        templates.MapKind(SocialAlertItem.KindAlert, new SocialAlertTemplate(dash, press));
        if (place != null)
            templates.MapKind(SocialPlaceItem.KindPlace, new SocialPlaceTemplate(dash, press, place));
        var style = new ListingStyle { Font = dash.Font.Target, RowSpacing = spacing, RowPadding = 0f, RowFill = color.Transparent, RowBorder = color.Transparent };
        View = ListingView.Attach(viewport, style, templates, _items);
        if (View.Scroll != null)
            View.Scroll.RowsActOnRelease.Value = true;
        _bar = thinBar ? DashScrollbar.OnRightEdge(host, -(1f + DashScrollbar.Width * ThinBar), 0f, 0f, ThinBar) : BigPane.SlimBar(host, foot: foot);
        _bar.Bind(View.Scroll, SettingsUI.Rect(viewport), View.ContentSlot == null ? null : SettingsUI.Rect(View.ContentSlot));
    }

    public void Begin(bool keepPlace)
    {
        if (keepPlace)
            View.HoldPlace();
        else
            View.ResetToTop();
        _items.ClearAll();
    }

    public void Add(ListingItem item) => _items.AddRoot(item);

    public void End() => View.RefreshValues();

    public void Step() => _bar.Refresh();
}
