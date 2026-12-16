// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI.Layout;
using Helio.UI.Listing;
using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.UI;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Helio.UI;

// hangs off the canvas and not the dropdown so no scroll list, window body or mask can cut it
// goes under it, over it when theres more room there, and only past the canvas edge when the canvas cant hold
// three rows - xlinka
internal sealed class DropdownList
{
    // a scroll viewport at or under 100 units counts as not laid out and won't scroll
    private const float MinScrolling = 108f;
    // below this text scale the list never reaches MinScrolling, so it shows every row instead
    private const float MinScrollingScale = 0.5f;
    private const int Level = 3;
    private const string TypedKey = "typed";

    private static readonly LocaleText SearchHint = "Modal.Search".AsLocale("Search…");
    private static readonly LocaleText NoMatches = "Modal.NoMatches".AsLocale("No matches");

    private static LocaleText UseTyped(string words) => "Dropdown.UseTyped".AsLocale("Use \"{0}\"", words);

    private readonly Dropdown _owner;
    private readonly Canvas _canvas;
    // sizes in here are made for body text, this scales them all to the text size
    private readonly float _scale;
    private readonly bool _pictured;
    private readonly Slot _root;
    private readonly RectTransform _rect;
    private readonly ListingItemSource _source = new();
    private ListingView? _view;
    private TextInput? _search;
    private Text? _empty;
    private DashScrollbar? _bar;
    private string _typed = string.Empty;
    private Rect _placed;
    private float _rows;
    private bool _scrolls;
    private bool _stale;
    private bool _toPick;

    private DropdownList(Dropdown owner, Canvas canvas)
    {
        _owner = owner;
        _canvas = canvas;
        _scale = owner.ListScale;
        for (int i = 0; i < owner.Options.Count && !_pictured; i++)
            _pictured = owner.PictureOf(i) != null;
        _root = canvas.Slot.AddLocalSlot("Dropdown list");
        _rect = _root.AttachComponent<RectTransform>();
        // a canvas with a layout on its own slot would put the list in line with the rest
        _root.AttachComponent<SkipLayout>();
        _root.AttachComponent<DrawBatchRoot>().OverlayLevel = Level;
        Plate(_root, owner.ListTint.Value, OwnColours ? DashTheme.OutlineStrong : owner.TextTint.Value.WithAlpha(0.25f), DashTheme.RadiusControl + 2f);
        // presses between the rows stop here instead of landing on what the list covers
        _root.AttachComponent<PointerElement>();
    }

    public static DropdownList? Build(Dropdown owner)
    {
        var canvas = owner.Slot?.GetComponentInParents<Canvas>();
        if (canvas?.Slot == null || canvas.RootRectTransform == null || owner.RectTransform == null)
            return null;
        var list = new DropdownList(owner, canvas);
        list.Fill();
        return list;
    }

    public bool Holds(Slot slot) => ReferenceEquals(slot, _root);

    public void Destroy()
    {
        if (_search is { IsDestroyed: false, IsFocused: true })
            _search.Cancel();
        if (!_root.IsDestroyed)
            _root.Destroy();
    }

    public void MarkStale() => _stale = true;

    private float Row => System.Math.Clamp(_owner.RowHeight.Value, 20f * _scale, 200f * _scale);

    private float Pad => 6f * _scale;
    private float Gap => 4f * _scale;
    private float RowGap => 2f * _scale;
    private float SearchHeight => 34f * _scale;
    private float MinWidth => 120f * _scale;
    private float MarkLeft => 10f * _scale;
    private float MarkSize => 14f * _scale;
    private float BarRoom => (DashScrollbar.Width + 4f) * _scale;
    private float PictureLeft => MarkLeft + MarkSize + 10f * _scale;
    private float PictureSize => MathF.Min(22f * _scale, Row - 4f * _scale);
    private float TextLeft => PictureLeft + (_pictured ? PictureSize + 8f * _scale : 0f);
    private float WordSize => DashTheme.FontBody * _scale;

    private bool OwnColours => _owner.ListTint.Value == DashTheme.Surface;

    private RoundedPanel Plate(Slot slot, in color fill, in color outline, float radius)
    {
        var plate = SettingsUI.Panel(slot, fill, outline, radius * _scale);
        plate.OutlineThickness.Value *= _scale;
        return plate;
    }

    private IAssetProvider<FontSet> Font()
    {
        if ((_owner.ShownIn ?? _owner.Slot?.GetComponentInChildren<Text>())?.Font.Target is { } font)
            return font;
        var fallback = _root.AttachComponent<FontProvider>();
        fallback.URL.Value = DashTheme.FontRegular;
        return fallback;
    }

    private void Fill()
    {
        var font = Font();
        Place();
        float top = Pad;
        if (_owner.Types)
        {
            BuildSearch(font);
            top += SearchHeight + Pad;
        }

        bool scrolls = _scrolls;
        var host = SettingsUI.Fill(_root, "Rows", Pad, Pad, Pad + (scrolls ? BarRoom : 0f), top);
        var style = new ListingStyle
        {
            Font = font,
            RowFill = color.Transparent,
            RowBorder = color.Transparent,
            RowSelectedFill = color.Transparent,
            RowSpacing = RowGap,
            RowPadding = 0f,
        };
        var templates = new ListingTemplateMapper { DefaultHeight = Row };
        templates.Map<ListingLabel>(new RowTemplate(this));
        _view = ListingView.Attach(host, style, templates, _source);
        Load();
        if (scrolls && host.GetComponent<ScrollRect>() is { } scroll)
        {
            _bar = DashScrollbar.OnRightEdge(_root, Pad, top, Pad, _scale);
            if (!OwnColours)
                _bar.Paint(_owner.TextTint.Value.WithAlpha(0.45f));
            _bar.Bind(scroll, scroll.RectTransform, scroll.Content.Target);
            _toPick = _owner.Selected.Value > 0;
        }

        _empty = SettingsUI.Label(_root, "Empty", font, WordSize, _owner.TextTint.Value.WithAlpha(0.6f), TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(1f, 1f), new float2(Pad + TextLeft, -(top + Row)), new float2(-Pad, -top));
        LocaleTextRegistry.Bind(_empty, NoMatches);
        ShowEmpty();

        foreach (var chunk in _root.GetComponentsInChildren<DrawBatchRoot>(false))
            chunk.OverlayLevel = Level;
    }

    private void BuildSearch(IAssetProvider<FontSet> font)
    {
        var host = SettingsUI.Child(_root, "Search", new float2(0f, 1f), new float2(1f, 1f),
            new float2(Pad, -(Pad + SearchHeight)), new float2(-Pad, -Pad));
        _search = DashTextField.Attach(host, font, WordSize, SearchHint.Resolve(), _owner.MaxTyped);
        _search.EditingChanged += (_, text) => Narrow(text);
        _search.EditingFinished += (_, text) => Enter(text);
        // in a headset focus brings the keyboard up, that waits for a press on the box
        if (Engine.Current?.InputInterface?.IsVRActive != true)
            _search.Focus();
    }

    private void Load()
    {
        _source.ClearAll();
        string typed = _typed.Trim();
        if (typed.Length > 0 && _owner.AllowTyped.Value && !_owner.Multiple.Value && _owner.OptionNamed(typed) < 0)
            _source.AddRoot(new ListingLabel(TypedKey, UseTyped(typed)) { Tag = -1 });
        for (int i = 0; i < _owner.Options.Count; i++)
            _source.AddRoot(new ListingLabel("o" + i, LocaleText.Plain(_owner.Options[i] ?? string.Empty)) { Tag = i });
    }

    private void Narrow(string text)
    {
        _typed = text ?? string.Empty;
        if (_view == null)
            return;
        Load();
        _view.Search = _typed.Trim();
        ShowEmpty();
    }

    private ListingItem? FirstLeft()
    {
        foreach (var item in _source.ItemsAt(string.Empty))
        {
            if (ListingSearch.Matches(item, _typed.Trim()))
                return item;
        }
        return null;
    }

    private void ShowEmpty()
    {
        if (_empty != null)
            PeopleShow.Set(_empty.Slot, FirstLeft() == null);
    }

    private void Enter(string text)
    {
        string typed = (text ?? string.Empty).Trim();
        if (typed.Length == 0)
            _owner.Close();
        else if (_owner.OptionNamed(typed) is >= 0 and var named)
            Picked(named);
        else if (FirstLeft()?.Tag is int first)
            Picked(first);
        // Enter drops the focus, take it back while the list is still open
        if (_owner.IsOpen && _search is { IsDestroyed: false })
            _search.Focus();
    }

    private void Picked(int index)
    {
        string typed = _typed;
        bool stays = _owner.Multiple.Value;
        if (!stays)
            _owner.Close();
        if (index >= 0)
            _owner.Pick(index);
        else
            _owner.UseTyped(typed);
        if (stays)
            _view?.RefreshValues();
    }

    private float HeightOf(int count) => count * Row + MathF.Max(0f, count - 1) * RowGap;

    // the dropdowns rect in canvas space with scroll offsets counted in
    private Rect Anchor()
    {
        var rect = _owner.RectTransform!.ArrangedRect;
        var offset = _canvas.ScrollOffsetOf(_owner.Slot);
        return Rect.FromMinMax(rect.Min + offset, rect.Max + offset);
    }

    private void Place()
    {
        var at = Anchor();
        _placed = at;
        // imported UI can have whole panels outside the canvas rect, so fit the list to the canvas plus wherever the dropdown is
        var whole = _canvas.RootRectTransform!.ArrangedRect;
        var canvas = whole.Encapsulate(at);
        float chrome = 2f * Pad + (_owner.Types ? SearchHeight + Pad : 0f);
        int options = System.Math.Max(1, _owner.Options.Count);
        float all = HeightOf(options);
        float rows = HeightOf(System.Math.Clamp(_owner.RowsShown.Value, 1, options));
        if (_scale < MinScrollingScale)
            rows = all;
        else if (rows < all)
            rows = MathF.Max(rows, MathF.Min(all, MinScrolling));

        float below = at.yMin - canvas.yMin - Gap - Pad;
        float above = canvas.yMax - at.yMax - Gap - Pad;
        bool down = below >= rows + chrome || below >= above;
        float room = (down ? below : above) - chrome;
        if (rows > room)
        {
            if (room >= MathF.Min(rows, MathF.Max(HeightOf(3), MinScrolling)))
                rows = room;
            else
                down = true;
        }

        float height = rows + chrome;
        _scrolls = rows < all - 0.5f * _scale;
        float width = MathF.Max(at.width, MinWidth);
        if (_scrolls)
            width = MathF.Max(width, MinScrolling + 2f * Pad + BarRoom);
        float left = at.xMin;
        if (width <= canvas.width)
            left = System.Math.Clamp(left, canvas.xMin, canvas.xMax - width);
        float bottom = down ? at.yMin - Gap - height : at.yMax + Gap;
        var corner = whole.Min;
        SettingsUI.SetAnchors(_rect, float2.Zero, float2.Zero);
        SettingsUI.SetOffsets(_rect, new float2(left, bottom) - corner, new float2(left + width, bottom + height) - corner);
        _rows = rows;
    }

    // opens with the pick in the middle, once the first layout gave the rows a range to scroll
    private void ShowPicked()
    {
        if (_view?.Slot.GetComponent<ScrollRect>() is not { } scroll || !(scroll.ScrollRange.y > 0f))
            return;
        _toPick = false;
        float middle = _owner.Selected.Value * (Row + RowGap) + Row * 0.5f;
        scroll.AbsolutePosition = new float2(0f, System.Math.Clamp(middle - _rows * 0.5f, 0f, scroll.ScrollRange.y));
    }

    // once a frame while it's open
    public void Follow()
    {
        if (_root.IsDestroyed || _canvas.IsDestroyed || !_owner.CanInteract || !InSight())
        {
            _owner.Close();
            return;
        }
        if (_stale)
        {
            _stale = false;
            Reload();
        }
        var at = Anchor();
        float still = 0.5f * MathF.Min(1f, _scale);
        if (MathF.Abs(at.xMin - _placed.xMin) > still || MathF.Abs(at.yMin - _placed.yMin) > still
            || MathF.Abs(at.width - _placed.width) > still || MathF.Abs(at.height - _placed.height) > still)
            Place();
        if (_toPick)
            ShowPicked();
        _bar?.Refresh();
    }

    private void Reload()
    {
        bool same = true;
        int options = 0;
        foreach (var item in _source.ItemsAt(string.Empty))
        {
            if (item.Tag is not int index || index < 0)
                continue;
            same &= index < _owner.Options.Count && item.Label == (_owner.Options[index] ?? string.Empty);
            options++;
        }
        if (!same || options != _owner.Options.Count)
            Narrow(_typed);
        _view?.RefreshValues();
    }

    // false once the dropdown is scrolled out of the list it sits in, the open one closes with it
    private bool InSight()
    {
        var at = Anchor();
        for (var slot = _owner.Slot?.Parent; slot != null && !ReferenceEquals(slot, _canvas.Slot); slot = slot.Parent)
        {
            if (slot.GetComponent<Mask>() is not { } mask || !mask.Enabled.Value || slot.GetComponent<RectTransform>() is not { } rect)
                continue;
            var offset = _canvas.ScrollOffsetOf(slot);
            var window = Rect.FromMinMax(rect.ArrangedRect.Min + offset, rect.ArrangedRect.Max + offset);
            if (window.width > 0f && window.height > 0f && window.Intersection(at).IsEmpty)
                return false;
        }
        return true;
    }

    private sealed class RowTemplate : ListingRowTemplate
    {
        private readonly DropdownList _list;

        public RowTemplate(DropdownList list) => _list = list;

        public override float Height => _list.Row;
        public override bool UsesRowBackground => false;
        public override void ConfigureRow(Slot row, ListingStyle style) { }

        public override ListingRow Build(ListingView view, UIBuilder builder, Slot row)
        {
            var owner = _list._owner;
            row.GetComponent<DrawBatchRoot>()!.OverlayLevel = Level;
            var plate = _list.Plate(SettingsUI.Fill(row, "Plate"), color.Transparent, color.Transparent, DashTheme.RadiusControl);
            var button = row.AttachComponent<Button>();
            button.ActOnRelease.Value = true;
            var tint = button.AddStateTint(plate.Color, color.Transparent, TintBlend.Replace);
            tint.HoverColor.Value = owner.TextTint.Value.WithAlpha(0.09f);
            tint.PushedColor.Value = owner.TextTint.Value.WithAlpha(0.16f);
            tint.DisabledColor.Value = color.Transparent;

            RoundedPanel? box = null;
            var mark = SettingsUI.Child(row, "Mark", new float2(0f, 0.5f), new float2(0f, 0.5f),
                new float2(_list.MarkLeft, -_list.MarkSize * 0.5f), new float2(_list.MarkLeft + _list.MarkSize, _list.MarkSize * 0.5f));
            if (owner.Multiple.Value)
                box = _list.Plate(mark, color.Transparent, owner.TextTint.Value.WithAlpha(0.45f), 4f);
            float inset = box == null ? 0f : 2f * _list._scale;
            var check = SettingsUI.Fill(mark, "Check", inset, inset, inset, inset);
            Dropdown.Icon(check, "check", box == null ? owner.PickTint.Value : OnPick(owner.PickTint.Value));

            Image? picture = null;
            if (_list._pictured)
            {
                picture = SettingsUI.Child(row, "Picture", new float2(0f, 0.5f), new float2(0f, 0.5f),
                    new float2(_list.PictureLeft, -_list.PictureSize * 0.5f), new float2(_list.PictureLeft + _list.PictureSize, _list.PictureSize * 0.5f)).AttachComponent<Image>();
                picture.PreserveAspect.Value = true;
                picture.HitTarget.Value = false;
                picture.Tint.Value = owner.PictureTint.Value;
            }

            var words = SettingsUI.Label(row, "Words", view.Style.Font, _list.WordSize, owner.TextTint.Value, TextHorizontalAlignment.Left,
                float2.Zero, float2.One, new float2(_list.TextLeft, 0f), new float2(-8f * _list._scale, 0f));
            words.HitTarget.Value = false;
            words.RichText.Value = owner.ShownIn?.RichText.Value == true;
            var live = new OptionRow { List = _list, Words = words, Check = check, Box = box, Picture = picture };
            button.Clicked += (_, _) =>
            {
                if (live.Item?.Tag is int index)
                    _list.Picked(index);
            };
            return live;
        }

        // white text disappears on a pale pick colour
        private static color OnPick(in color pick)
            => 0.2126f * pick.r + 0.7152f * pick.g + 0.0722f * pick.b > 0.5f ? DashTheme.TextOnLight : DashTheme.OnAccent;
    }

    private sealed class OptionRow : ListingRow
    {
        public required DropdownList List;
        public required Text Words;
        public required Slot Check;
        public RoundedPanel? Box;
        public Image? Picture;

        public override void Bind(ListingItem item)
        {
            var owner = List._owner;
            bool picked = item.Tag is int index && owner.IsPicked(index);
            ListingStyle.SetText(Words, item.Label);
            PeopleShow.Set(Check, picked);
            if (Picture != null)
            {
                var picture = owner.PictureOf(item.Tag is int place ? place : -1);
                if (!ReferenceEquals(Picture.Sprite.Target, picture))
                    Picture.Sprite.Target = picture!;
                PeopleShow.Set(Picture.Slot, picture != null);
            }
            if (Box != null)
                SettingsUI.SetPaint(Box, picked ? owner.PickTint.Value : color.Transparent,
                    picked ? owner.PickTint.Value : owner.TextTint.Value.WithAlpha(0.45f), 1.5f * List._scale);
        }
    }
}
