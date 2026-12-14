// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// one row of the simple browser: a heading, a page of cards, arrows when there are more pages
// pages instead of a sideways drag, a press is easier than a drag on a laser - xlinka
internal sealed class QuickWorldShelf
{
    public const int Columns = 4;
    public const float HeadHeight = 30f;
    public const float CardGap = 12f;
    public const float RowGap = 12f;
    public const float EmptyHeight = 34f;
    private const float Arrow = 28f;

    public readonly Slot Slot;
    private readonly int _rows;
    private readonly Text _title;
    private readonly Text _count;
    private readonly Slot _prev;
    private readonly Slot _next;
    private readonly RoundedPanel _prevPlate;
    private readonly RoundedPanel _nextPlate;
    private readonly Image _prevGlyph;
    private readonly Image _nextGlyph;
    private readonly Text _empty;
    private readonly List<QuickWorldCard> _cards = new();
    private readonly List<QuickWorldEntry> _entries = new();
    private readonly List<string> _metas = new();
    private int _page;

    public int PageSize => Columns * _rows;
    public int Page => _page;
    public int Pages => System.Math.Max(1, (_entries.Count + PageSize - 1) / PageSize);
    public int EntryCount => _entries.Count;
    public IReadOnlyList<QuickWorldCard> Cards => _cards;
    public IReadOnlyList<QuickWorldEntry> Entries => _entries;
    public string TitleShown => _title.Content.Value;
    public string EmptyShown => _empty.Slot.ActiveSelf.Value ? _empty.Content.Value : string.Empty;
    public string CountShown => _count.Content.Value;
    public Slot PrevSlot => _prev;
    public Slot NextSlot => _next;

    public float Height => HeadHeight + (_entries.Count == 0 ? EmptyHeight : _rows * QuickWorldCard.Height + (_rows - 1) * RowGap);

    public QuickWorldShelf(Dashboard dash, Slot host, int rows, Action<QuickWorldEntry> open)
    {
        Slot = host;
        _rows = rows;
        var semibold = dash.FontSemibold.Target ?? dash.Font.Target;
        _title = SettingsUI.Label(host, "Title", semibold, DashTheme.FontHeading, DashTheme.Text, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(1f, 1f), new float2(2f, -HeadHeight + 2f), new float2(-(Arrow * 2f + 70f), 0f), shrinkToFit: true);
        _title.HitTarget.Value = false;

        _next = ArrowButton(dash, host, "Next", "forward", 0f, () => Turn(1), out _nextPlate, out _nextGlyph);
        _count = SettingsUI.Label(host, "Count", dash.Font.Target, DashTheme.FontLabel, DashTheme.TextDim, TextHorizontalAlignment.Center,
            new float2(1f, 1f), new float2(1f, 1f), new float2(-(Arrow + 50f), -HeadHeight + 2f), new float2(-(Arrow + 4f), -2f));
        _count.HitTarget.Value = false;
        _prev = ArrowButton(dash, host, "Prev", "back", Arrow + 54f, () => Turn(-1), out _prevPlate, out _prevGlyph);

        for (int row = 0; row < rows; row++)
        {
            float top = HeadHeight + row * (QuickWorldCard.Height + RowGap);
            for (int column = 0; column < Columns; column++)
            {
                float a = (float)column / Columns;
                float b = (float)(column + 1) / Columns;
                float left = column == 0 ? 0f : CardGap * 0.5f;
                float right = column == Columns - 1 ? 0f : CardGap * 0.5f;
                var cell = SettingsUI.Child(host, "Card" + (row * Columns + column), new float2(a, 1f), new float2(b, 1f),
                    new float2(left, -(top + QuickWorldCard.Height)), new float2(-right, -top));
                cell.AttachComponent<DrawBatchRoot>();
                _cards.Add(new QuickWorldCard(dash, cell, open));
                cell.ActiveSelf.Value = false;
            }
        }

        _empty = SettingsUI.Label(host, "Empty", dash.Font.Target, DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(1f, 1f), new float2(2f, -(HeadHeight + EmptyHeight)), new float2(0f, -HeadHeight));
        _empty.HitTarget.Value = false;
        _empty.Slot.ActiveSelf.Value = false;
    }

    private Slot ArrowButton(Dashboard dash, Slot host, string name, string icon, float right, Action press,
        out RoundedPanel plate, out Image glyph)
    {
        var slot = SettingsUI.Child(host, name, new float2(1f, 1f), new float2(1f, 1f),
            new float2(-(right + Arrow), -HeadHeight + 1f), new float2(-right, -1f));
        slot.AttachComponent<DrawBatchRoot>();
        var panel = SettingsUI.Panel(slot, DashTheme.GlassCard, DashTheme.Outline, DashTheme.RadiusControl);
        var glyphSlot = SettingsUI.Child(slot, "Glyph", new float2(0.5f, 0.5f), new float2(0.5f, 0.5f), new float2(-7f, -7f), new float2(7f, 7f));
        var image = glyphSlot.AttachComponent<Image>();
        image.Texture.Target = dash.IconProvider(icon);
        image.PreserveAspect.Value = true;
        image.HitTarget.Value = false;
        image.Tint.Value = DashTheme.Text;
        var button = slot.AttachComponent<RoundedButton>();
        button.CornerRadius.Value = DashTheme.RadiusControl;
        button.Clicked += (_, _) => press();
        button.HoverEntered += _ => { if (button.Interactable.Value) SettingsUI.SetFill(panel, DashTheme.GlassCardHover); };
        button.HoverExited += _ => SettingsUI.SetFill(panel, DashTheme.GlassCard);
        plate = panel;
        glyph = image;
        return slot;
    }

    public void SetTitle(in LocaleText title) => LocaleTextRegistry.Bind(_title, title);

    public void SetTitleText(string title) => ListingStyle.SetText(_title, title);

    public void Turn(int step)
    {
        int page = System.Math.Clamp(_page + step, 0, Pages - 1);
        if (page == _page)
            return;
        _page = page;
        Show(null, null);
    }

    public void ResetPage() => _page = 0;

    public void RefreshPictures()
    {
        foreach (var card in _cards)
        {
            if (card.Slot.ActiveSelf.Value)
                card.RefreshPicture();
        }
    }

    public void Set(IReadOnlyList<QuickWorldEntry> entries, Func<QuickWorldEntry, string> meta, string emptyNote,
        QuickPictures pictures, PeoplePictureCache faces)
    {
        _entries.Clear();
        _metas.Clear();
        foreach (var entry in entries)
        {
            _entries.Add(entry);
            _metas.Add(meta(entry));
        }
        _page = System.Math.Clamp(_page, 0, Pages - 1);
        ListingStyle.SetText(_empty, emptyNote);
        Show(pictures, faces);
    }

    private QuickPictures? _pictures;
    private PeoplePictureCache? _faces;

    // null caches = the ones held, a page turn redraws without new entries
    private void Show(QuickPictures? pictures, PeoplePictureCache? faces)
    {
        _pictures = pictures ?? _pictures;
        _faces = faces ?? _faces;
        int start = _page * PageSize;
        for (int i = 0; i < _cards.Count; i++)
        {
            int index = start + i;
            bool on = index < _entries.Count && _pictures != null && _faces != null;
            ListingStyle.SetActive(_cards[i].Slot, on);
            if (on)
                _cards[i].Bind(_entries[index], _pictures!, _faces!, _metas[index]);
        }
        bool empty = _entries.Count == 0;
        ListingStyle.SetActive(_empty.Slot, empty && _empty.Content.Value.Length > 0);
        bool paged = Pages > 1;
        ListingStyle.SetActive(_prev, paged);
        ListingStyle.SetActive(_next, paged);
        ListingStyle.SetText(_count, paged ? (_page + 1) + " / " + Pages : empty ? string.Empty : _entries.Count.ToString());
        PaintArrow(_prev, _prevPlate, _prevGlyph, _page > 0);
        PaintArrow(_next, _nextPlate, _nextGlyph, _page < Pages - 1);
    }

    private static void PaintArrow(Slot slot, RoundedPanel plate, Image glyph, bool live)
    {
        var button = slot.GetComponent<RoundedButton>();
        if (button != null)
            ListingStyle.SetInteractable(button, live);
        SettingsUI.SetFill(plate, live ? DashTheme.GlassCard : DashTheme.GlassCard.WithAlpha(0.35f));
        SettingsUI.SetTint(glyph, live ? DashTheme.Text : DashTheme.TextMuted.WithAlpha(0.6f));
    }
}
