// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Assets;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// only the rows in view exist - xlinka
internal sealed class QuickPickList
{
    private const float RowHeight = 46f;
    private const float Gap = 5f;
    private const float Stride = RowHeight + Gap;
    private const float FaceSize = 34f;
    private const float ArtWidth = 60f;
    private const float ArtHeight = 34f;
    private const float Mark = 13f;

    public sealed record Choice(QuickPins.Kind Kind, string Id, string Name, string Line, string? Picture)
    {
        public bool Moving { get; init; }
        public string? Mode { get; init; }
        public QuickWorldEntry? World { get; init; }
    }

    private sealed class Row
    {
        public Slot Slot = null!;
        public RoundedPanel Plate = null!;
        public Slot Art = null!;
        public Image Glyph = null!;
        public Slot ImageSlot = null!;
        public RawImage Image = null!;
        public Slot FaceSlot = null!;
        public QuickFace Face = null!;
        public Text Name = null!;
        public Text Line = null!;
        public Image Tick = null!;
        public Choice? Choice;
        public int Index = -1;
        public bool Hovered;
    }

    public readonly Slot Slot;
    private readonly Dashboard _dash;
    private readonly QuickWorldFeed _feed;
    private readonly Action<Choice> _press;
    private readonly Action? _nearEnd;
    private readonly ScrollRect _scroll;
    private readonly Slot _content;
    private readonly RectTransform _contentRect;
    private readonly DashScrollbar _bar;
    private readonly Text _note;
    private readonly List<Row> _rows = new();
    private IReadOnlyList<Choice> _choices = Array.Empty<Choice>();
    private float _height;
    private int _first = -1;
    private int _last = -1;

    public IReadOnlyList<Choice> Choices => _choices;
    public string NoteShown => _note.Slot.ActiveSelf.Value ? _note.Content.Value : string.Empty;
    public int LiveRows => _rows.FindAll(r => r.Index >= 0).Count;
    public Slot? RowOf(string id) => _rows.Find(r => r.Index >= 0 && r.Choice?.Id == id)?.Slot;

    public QuickPickList(Dashboard dash, Slot host, QuickWorldFeed feed, Action<Choice> press, Action? nearEnd)
    {
        Slot = host;
        _dash = dash;
        _feed = feed;
        _press = press;
        _nearEnd = nearEnd;
        var view = SettingsUI.Fill(host, "Viewport");
        view.AttachComponent<Mask>().ShowShape.Value = false;
        _scroll = view.AttachComponent<ScrollRect>();
        _scroll.ScrollSensitivity.Value = new float2(1f, 1f);
        _scroll.RowsActOnRelease.Value = true;
        _content = SettingsUI.Child(view, "Rows", new float2(0f, 1f), new float2(1f, 1f), new float2(0f, -100f), float2.Zero);
        _contentRect = SettingsUI.Rect(_content);
        if (Canvas.ScrollRenderOffset)
            _content.AttachComponent<DrawBatchRoot>().ScrollContent = true;
        _scroll.Content.Target = _contentRect;
        _scroll.ScrollChanged += (_, _) => Fill(rebind: false);
        _bar = BigPane.SlimBar(host, 4f);
        _bar.Bind(_scroll, SettingsUI.Rect(view), _contentRect);
        _note = SettingsUI.FillLabel(host, "Note", dash.Font.Target, DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Center);
        _note.WordWrap.Value = true;
        _note.HitTarget.Value = false;
        _note.Slot.ActiveSelf.Value = false;
    }

    public void Set(IReadOnlyList<Choice> choices, string note)
    {
        _choices = choices;
        float height = MathF.Max(1f, choices.Count * Stride - Gap);
        SettingsUI.SetOffsets(_contentRect, new float2(0f, -height), float2.Zero);
        _scroll.SetContentExtent(height);
        ListingStyle.SetText(_note, note);
        ListingStyle.SetActive(_note.Slot, choices.Count == 0 && note.Length > 0);
        Fill(rebind: true);
    }

    public void ToTop() => _scroll.AbsolutePosition = float2.Zero;

    public void Refresh(float height)
    {
        bool grown = MathF.Abs(height - _height) > 0.5f;
        _height = height;
        Fill(rebind: grown);
        _bar.Refresh();
        foreach (var row in _rows)
        {
            if (row.Index >= 0)
                Paint(row);
        }
    }

    private void Fill(bool rebind)
    {
        if (_height <= 1f)
            return;
        float top = _scroll.AbsolutePosition.y;
        int first = System.Math.Max(0, (int)(top / Stride) - 1);
        int last = System.Math.Min(_choices.Count - 1, (int)((top + _height) / Stride) + 1);
        if (!rebind && first == _first && last == _last)
            return;
        _first = first;
        _last = last;
        foreach (var row in _rows)
        {
            if (row.Index < first || row.Index > last)
                row.Index = -1;
        }
        for (int i = first; i <= last; i++)
        {
            var row = _rows.Find(r => r.Index == i);
            if (row == null)
            {
                row = _rows.Find(r => r.Index < 0) ?? Make();
                row.Index = i;
                SettingsUI.SetOffsets(SettingsUI.Rect(row.Slot), new float2(0f, -(i * Stride + RowHeight)), new float2(0f, -i * Stride));
            }
            else if (!rebind)
            {
                continue;
            }
            Bind(row, _choices[i]);
        }
        foreach (var row in _rows)
            ListingStyle.SetActive(row.Slot, row.Index >= 0);
        if (last >= _choices.Count - 3)
            _nearEnd?.Invoke();
    }

    private Row Make()
    {
        var slot = SettingsUI.Child(_content, "Row" + _rows.Count, new float2(0f, 1f), new float2(1f, 1f), float2.Zero, float2.Zero);
        slot.AttachComponent<DrawBatchRoot>();
        var semibold = _dash.FontSemibold.Target ?? _dash.Font.Target;
        var row = new Row { Slot = slot, Plate = SettingsUI.Panel(slot, BigPaint.Card, BigPaint.CardRim, DashTheme.RadiusControl) };
        row.Art = SettingsUI.Child(slot, "Art", new float2(0f, 0.5f), new float2(0f, 0.5f), new float2(7f, -ArtHeight * 0.5f), new float2(7f + ArtWidth, ArtHeight * 0.5f));
        SettingsUI.Panel(row.Art, DashTheme.Field, color.Transparent, DashTheme.RadiusChip);
        row.Glyph = Picture(SettingsUI.Child(row.Art, "Glyph", new float2(0.5f, 0.5f), new float2(0.5f, 0.5f), new float2(-9f, -9f), new float2(9f, 9f)));
        row.ImageSlot = SettingsUI.Fill(row.Art, "Image");
        row.Image = row.ImageSlot.AttachComponent<RawImage>();
        row.Image.Cover.Value = true;
        row.Image.CornerRadius.Value = DashTheme.RadiusChip;
        row.Image.HitTarget.Value = false;
        row.FaceSlot = SettingsUI.Child(slot, "Face", new float2(0f, 0.5f), new float2(0f, 0.5f), new float2(8f, -FaceSize * 0.5f), new float2(8f + FaceSize, FaceSize * 0.5f));
        row.Face = new QuickFace(_dash, row.FaceSlot, FaceSize, behind: BigPaint.Card);
        row.Name = SettingsUI.Label(slot, "Name", semibold, 14f, DashTheme.Text, TextHorizontalAlignment.Left,
            new float2(0f, 0.5f), new float2(1f, 0.5f), float2.Zero, float2.Zero);
        row.Name.HitTarget.Value = false;
        row.Line = SettingsUI.Label(slot, "Line", _dash.Font.Target, DashTheme.FontLabel, DashTheme.TextDim, TextHorizontalAlignment.Left,
            new float2(0f, 0.5f), new float2(1f, 0.5f), float2.Zero, float2.Zero);
        row.Line.HitTarget.Value = false;
        row.Tick = Picture(SettingsUI.Child(slot, "Tick", new float2(1f, 0.5f), new float2(1f, 0.5f), new float2(-(14f + Mark), -Mark * 0.5f), new float2(-14f, Mark * 0.5f)));
        var button = slot.AttachComponent<RoundedButton>();
        button.CornerRadius.Value = DashTheme.RadiusControl;
        button.Clicked += (_, _) =>
        {
            if (row.Choice is { } choice)
                _press(choice);
        };
        button.HoverEntered += _ => { row.Hovered = true; Paint(row); };
        button.HoverExited += _ => { row.Hovered = false; Paint(row); };
        _rows.Add(row);
        return row;
    }

    private static Image Picture(Slot slot)
    {
        var image = slot.AttachComponent<Image>();
        image.PreserveAspect.Value = true;
        image.HitTarget.Value = false;
        return image;
    }

    private void Bind(Row row, Choice choice)
    {
        row.Choice = choice;
        bool friend = choice.Kind == QuickPins.Kind.Friend;
        if (!friend)
            row.Face.Clear();
        ListingStyle.SetActive(row.Art, !friend);
        ListingStyle.SetActive(row.FaceSlot, friend);
        // a standing avatar fits a square crop, a world needs the wide one
        float art = choice.Kind == QuickPins.Kind.World ? ArtWidth : ArtHeight;
        SettingsUI.SetOffsets(SettingsUI.Rect(row.Art), new float2(7f, -ArtHeight * 0.5f), new float2(7f + art, ArtHeight * 0.5f));
        float left = friend ? 8f + FaceSize + 11f : 7f + art + 11f;
        bool lined = choice.Line.Length > 0;
        SettingsUI.SetOffsets(SettingsUI.Rect(row.Name.Slot), new float2(left, lined ? 0f : -10f), new float2(-40f, lined ? 18f : 10f));
        SettingsUI.SetOffsets(SettingsUI.Rect(row.Line.Slot), new float2(left, -17f), new float2(-40f, 0f));
        ListingStyle.SetText(row.Name, choice.Name);
        ListingStyle.SetText(row.Line, choice.Line);
        Paint(row);
    }

    private void Paint(Row row)
    {
        if (row.Choice is not { } choice)
            return;
        if (choice.Kind == QuickPins.Kind.Friend)
        {
            row.Face.Bind(choice.Id, choice.Name, choice.Picture, choice.Moving, choice.Mode);
        }
        else
        {
            var picture = _feed.Pictures.For(choice.World ?? new QuickWorldEntry { Key = choice.Id, PictureHash = choice.Picture });
            if (picture != null && !ReferenceEquals(row.Image.Texture.Target, picture))
                row.Image.Texture.Target = picture;
            bool ready = PeoplePictureCache.Ready(picture);
            ListingStyle.SetActive(row.ImageSlot, ready);
            ListingStyle.SetActive(row.Glyph.Slot, !ready);
            SetIcon(row.Glyph, QuickHomePage.IconOf(choice.Kind));
            SettingsUI.SetTint(row.Glyph, BigPaint.Mix(DashTheme.Field, QuickHomePage.HueOf(choice.Kind), 0.6f));
        }
        bool on = QuickPins.Has(choice.Kind, choice.Id);
        SetIcon(row.Tick, on ? "check" : "plus");
        SettingsUI.SetTint(row.Tick, on ? DashTheme.Positive : row.Hovered ? DashTheme.Text : DashTheme.TextDim);
        SettingsUI.SetPaint(row.Plate, row.Hovered ? BigPaint.CardHover : BigPaint.Card, on ? BigPaint.SoftRim(DashTheme.Positive) : BigPaint.CardRim);
    }

    private void SetIcon(Image image, string icon)
    {
        IAssetProvider<TextureAsset> texture = _dash.IconProvider(icon);
        if (!ReferenceEquals(image.Texture.Target, texture))
            image.Texture.Target = texture;
    }
}
