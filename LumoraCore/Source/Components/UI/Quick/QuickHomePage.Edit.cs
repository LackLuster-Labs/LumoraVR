// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Layout;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// press a tile and then the place works too, dragging is shit with a shaky beam or no free hand
// every change is stored the moment its made - xlinka
public sealed partial class QuickHomePage
{
    private const float Cross = 20f;
    private const float CrossOut = 6f;
    private const float PutLastWidth = 90f;
    private const float BringBackRoom = 176f;
    private const float EdgeRoom = 30f;
    private const float EdgeSpeed = 260f;

    private static readonly color RimRest = BigPaint.Mix(DashTheme.Panel, DashTheme.Accent, 0.62f);
    private static readonly color RimPlace = DashTheme.AccentHover;

    private sealed class EditCover
    {
        public Slot Slot = null!;
        public RoundedPanel Wash = null!;
        public DashedRim Rim = null!;
        public QuickEditHandle Handle = null!;
        public Slot Off = null!;
        public bool Hovered;
    }

    private Tile? _hand;
    private float2 _grip;
    private QuickLayout.Group _overGroup;
    private int _overIndex = -1;
    private string? _picked;
    // the layout Start over took away, offered back until something else changes
    private string? _kept;
    private bool _startingOver;

    private Slot? _hint;
    private Text? _hintText;
    private float _hintHeight = 54f;
    private Slot? _bringBack;
    private Slot? _addTile;
    private RoundedPanel? _addPlate;
    private float2 _addAt;
    private float2 _addGoal;
    private bool _addPlaced;
    private Slot? _noGo;
    private Slot? _landing;
    private readonly SettingsChip?[] _putLast = new SettingsChip?[2];
    // same as the tile at the end, for when a long page pushes that one out of sight
    private SettingsChip? _addAbove;
    private QuickAddPanel? _add;

    public bool Editing { get; private set; }

    public bool CanStartOver => QuickLayout.Custom;

    public event Action? EditingChanged;

    internal string? PickedId => _picked;
    internal bool InHand => _hand != null;
    internal bool CanBringBack => Editing && _kept != null;
    internal Slot? CrossOf(string id) => _tiles.GetValueOrDefault(id)?.Cover?.Off;
    internal Slot? AddSlot => _addTile;
    internal Slot? BringBackSlot => _bringBack;
    internal Slot? PutLastSlot(QuickLayout.Group group) => _putLast[(int)group]?.Slot;
    internal QuickAddPanel? AddPanel => _add;
    internal string HintShown => _hintText?.Content.Value ?? string.Empty;

    public void SetEditing(bool on)
    {
        if (on == Editing || _root == null || Dash is not { } dash)
            return;
        Editing = on;
        _picked = null;
        _kept = null;
        HideSaid();
        SetMicPopover(false);
        if (on)
        {
            BuildEditing(dash);
            foreach (var tile in _tiles.Values)
                Cover(tile);
        }
        else
        {
            if (_hand != null)
                LetGo();
            SetAddOpen(false);
            foreach (var tile in _tiles.Values)
                Uncover(tile);
        }
        if (!on)
        {
            ListingStyle.SetActive(_addAbove!.Slot, false);
            ListingStyle.SetActive(_bringBack!.Parent!, false);
        }
        ListingStyle.SetActive(_controls!, !on);
        ListingStyle.SetActive(_hint!, on);
        ListingStyle.SetActive(_addTile!, on);
        foreach (var tile in _tiles.Values)
            Refresh(tile);
        PaintEditing();
        Lay(instant: !Slot.ActiveSelf.Value);
        EditingChanged?.Invoke();
    }

    private bool BackInEditing()
    {
        if (!Editing)
            return false;
        if (_add is { Open: true })
        {
            if (!_add.Back())
                SetAddOpen(false);
        }
        else if (_picked != null)
            Pick(null);
        else
            SetEditing(false);
        return true;
    }

    public void StartOver()
    {
        if (!Editing || !CanStartOver)
            return;
        _picked = null;
        _startingOver = true;
        string? kept = QuickLayout.Keep();
        QuickLayout.StartOver();
        _startingOver = false;
        _kept = kept;
        Changed();
    }

    internal void BringBack()
    {
        if (_kept is not { } kept)
            return;
        _kept = null;
        QuickLayout.PutBack(kept);
        Changed();
    }

    private void Changed()
    {
        Sync();
        Lay(instant: false);
        foreach (var tile in _tiles.Values)
            Refresh(tile);
        EditingChanged?.Invoke();
    }

    private void BuildEditing(Dashboard dash)
    {
        if (_hint != null)
            return;
        var root = _root!;
        // a layout so the wrapped text reports its height, the page grows by that
        _hint = SettingsUI.Child(root, "Hint", new float2(0f, 1f), new float2(1f, 1f), float2.Zero, float2.Zero);
        var column = _hint.AttachComponent<VerticalLayout>();
        column.StretchWidth.Value = true;
        column.StretchHeight.Value = false;
        var words = _hint.AddSlot("Text");
        words.AttachComponent<RectTransform>();
        _hintText = words.AttachComponent<Text>();
        _hintText.Font.Target = Regular(dash)!;
        _hintText.Size.Value = DashTheme.FontSmall;
        _hintText.Color.Value = DashTheme.TextDim;
        _hintText.WordWrap.Value = true;
        _hintText.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        _hintText.VerticalAlignment.Value = TextVerticalAlignment.Top;
        _hintText.HitTarget.Value = false;

        _bringBack = QuickCentre.Row(SettingsUI.Child(root, "BringBack", new float2(0f, 1f), new float2(1f, 1f), float2.Zero, float2.Zero),
            "Row", 8f, MainAxisAlignment.End);
        QuickButton.InRow(dash, _bringBack, "Back", "undo", QuickEditLocale.BringBack, QuickButton.Look.Accent, BringBack);

        _landing = SettingsUI.Child(root, "Landing", new float2(0f, 1f), new float2(0f, 1f), float2.Zero, float2.Zero);
        SettingsUI.Panel(_landing, BigPaint.Mix(DashTheme.Panel, DashTheme.Accent, 0.1f), color.Transparent, DashTheme.RadiusCard);
        Dashes(_landing, RimPlace);
        _landing.ActiveSelf.Value = false;

        _noGo = SettingsUI.Child(root, "NothingHere", new float2(0f, 1f), new float2(1f, 1f), float2.Zero, float2.Zero);
        _noGo.AttachComponent<DrawBatchRoot>();
        Dashes(_noGo, RimRest);
        var nothing = SettingsUI.FillLabel(_noGo, "Text", Regular(dash), DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Center, shrinkToFit: true);
        nothing.AutoSizeFloor.Value = LeastText;
        nothing.HitTarget.Value = false;
        LocaleTextRegistry.Bind(nothing, QuickEditLocale.DropHere);
        _noGo.AttachComponent<RoundedButton>().Clicked += (_, _) => PutLast(QuickLayout.Group.Go);
        _noGo.ActiveSelf.Value = false;

        _addTile = SettingsUI.Child(root, "Add", new float2(0f, 1f), new float2(0f, 1f), float2.Zero, float2.Zero);
        _addTile.AttachComponent<DrawBatchRoot>();
        _addPlate = SettingsUI.Panel(_addTile, BigPaint.Mix(DashTheme.Panel, DashTheme.Accent, 0.05f), color.Transparent, DashTheme.RadiusCard);
        Dashes(_addTile, DashTheme.Accent);
        var group = QuickCentre.Column(_addTile, "Group", 7f, 6f, 6f);
        var plusBox = QuickCentre.Box(group, "GlyphBox", 24f, 24f);
        GlyphAt(plusBox, dash, "Glyph", "plus", DashTheme.AccentHover, new float2(0.5f, 0.5f), new float2(-11f, -11f), new float2(11f, 11f));
        var add = Small(QuickCentre.Word(group, "Label", Semibold(dash), DashTheme.FontSmall, DashTheme.AccentHover));
        LocaleTextRegistry.Bind(add, QuickEditLocale.Add);
        var button = _addTile.AttachComponent<RoundedButton>();
        button.CornerRadius.Value = DashTheme.RadiusCard;
        button.Clicked += (_, _) => PressAdd();
        button.HoverEntered += _ => SettingsUI.SetFill(_addPlate, BigPaint.Mix(DashTheme.Panel, DashTheme.Accent, 0.16f));
        button.HoverExited += _ => SettingsUI.SetFill(_addPlate, BigPaint.Mix(DashTheme.Panel, DashTheme.Accent, 0.05f));
        _addTile.ActiveSelf.Value = false;

        for (int i = 0; i < 2; i++)
        {
            var target = (QuickLayout.Group)i;
            _putLast[i] = HeadChip(dash, "PutLast" + i, QuickEditLocale.PutLast, () => PutLast(target));
        }
        _addAbove = HeadChip(dash, "AddAbove", QuickEditLocale.Add, PressAdd);
        SettingsUI.SetOffsets(SettingsUI.Rect(_addAbove.Slot), new float2(-PutLastWidth, -(HeadingHeight + 4f)), float2.Zero);
    }

    private SettingsChip HeadChip(Dashboard dash, string name, in LocaleText word, Action press)
    {
        var slot = SettingsUI.Child(_root!, name, new float2(1f, 1f), new float2(1f, 1f), float2.Zero, float2.Zero);
        var chip = SettingsChip.Build(slot, Semibold(dash), DashTheme.FontLabel, DashTheme.RadiusChip);
        var hue = DashTheme.Accent;
        chip.SetPaint(BigPaint.Soft(hue), BigPaint.Soft(hue, hovered: true), BigPaint.SoftRim(hue), DashTheme.AccentHover, 1f);
        chip.Text.Shrinks();
        LocaleTextRegistry.Bind(chip.Text, word);
        chip.Button.Clicked += (_, _) => press();
        slot.ActiveSelf.Value = false;
        return chip;
    }

    internal static DashedRim Dashes(Slot over, in color tint)
    {
        var rim = SettingsUI.Fill(over, "Rim").AttachComponent<DashedRim>();
        rim.Tint.Value = tint;
        rim.CornerRadius.Value = DashTheme.RadiusCard;
        return rim;
    }

    private void Cover(Tile tile)
    {
        if (Dash is not { } dash)
            return;
        tile.Face.SetArranged(true);
        if (tile.Cover is { } had)
        {
            ListingStyle.SetActive(had.Slot, true);
            return;
        }
        var cover = tile.Cover = new EditCover { Slot = SettingsUI.Fill(tile.Slot, "Edit") };
        cover.Wash = SettingsUI.Panel(cover.Slot, color.Transparent, color.Transparent, DashTheme.RadiusCard);
        cover.Rim = Dashes(cover.Slot, RimRest);
        cover.Handle = cover.Slot.AttachComponent<QuickEditHandle>();
        cover.Handle.Lifted = context => Lift(tile, context);
        cover.Handle.Moved = context => Carry(tile, context);
        cover.Handle.Dropped = () => Drop(tile);
        cover.Handle.Picked = () => Pressed(tile);
        cover.Handle.HoverEntered += _ => { cover.Hovered = true; Paint(tile); };
        cover.Handle.HoverExited += _ => { cover.Hovered = false; Paint(tile); };
        cover.Off = CrossOn(cover.Slot, dash, () => TakeOff(tile));
        Paint(tile);
    }

    // reaches a bit past the cross it shows so a thumb or a beam can find it
    internal static Slot CrossOn(Slot over, Dashboard dash, Action press)
    {
        var slot = SettingsUI.Child(over, "Off", new float2(0f, 1f), new float2(0f, 1f), new float2(-CrossOut, CrossOut - Cross), new float2(Cross - CrossOut, CrossOut));
        var plate = SettingsUI.Panel(slot, DashTheme.Negative, color.Transparent, Cross * 0.5f);
        GlyphAt(slot, dash, "Glyph", "close", DashTheme.OnAccent, new float2(0.5f, 0.5f), new float2(-4.5f, -4.5f), new float2(4.5f, 4.5f));
        var button = slot.AttachComponent<RoundedButton>();
        button.CornerRadius.Value = Cross * 0.5f;
        button.HitOutset.Value = 4f;
        button.ActOnRelease.Value = true;
        button.Clicked += (_, _) => press();
        button.HoverEntered += _ => SettingsUI.SetFill(plate, DashTheme.NegativeHover);
        button.HoverExited += _ => SettingsUI.SetFill(plate, DashTheme.Negative);
        return slot;
    }

    private static void Uncover(Tile tile)
    {
        tile.Face.SetArranged(false);
        if (tile.Cover is { Slot.IsDestroyed: false } cover)
            ListingStyle.SetActive(cover.Slot, false);
    }

    private void PaintEditing()
    {
        if (!Editing)
            return;
        foreach (var tile in _tiles.Values)
            Paint(tile);
        var words = _picked != null && _tiles.TryGetValue(_picked, out var picked) ? QuickEditLocale.PickedHint(picked.Face.Label)
            : _kept != null ? QuickEditLocale.StartedOver : QuickEditLocale.Hint;
        if (_hintText != null)
        {
            LocaleTextRegistry.Bind(_hintText, words);
            ListingStyle.SetTextColor(_hintText, _picked != null ? DashTheme.AccentHover : DashTheme.TextDim);
        }
    }

    private void Paint(Tile tile)
    {
        if (tile.Cover is not { } cover || cover.Slot.IsDestroyed)
            return;
        bool held = tile.Id == _picked || ReferenceEquals(tile, _hand);
        bool place = _picked != null && !held;
        SettingsUI.SetPaint(cover.Wash, held ? DashTheme.AccentSoft.WithAlpha(0.06f) : color.Transparent, held ? DashTheme.AccentHover : color.Transparent, 1.5f);
        ListingStyle.SetActive(cover.Rim.Slot, !held);
        var rim = cover.Hovered || place ? RimPlace : RimRest;
        if (!cover.Rim.Tint.Value.Equals(rim))
            cover.Rim.Tint.Value = rim;
        LocaleText tip = place ? QuickEditLocale.PutLast : LocaleText.Empty;
        LocaleTextRegistry.Bind(cover.Handle.Tip, tip);
        LocaleTextRegistry.Bind(cover.Off.GetComponent<RoundedButton>()!.Tip, QuickEditLocale.TakeOff(tile.Face.Label));
        ListingStyle.SetActive(cover.Off, _picked == null && _hand == null);
    }

    private void LayPutLast(QuickLayout.Group group, float top)
    {
        if (_putLast[(int)group] is not { } chip)
            return;
        var ids = _shown[(int)group];
        bool shown = Editing && _picked != null && (ids.Count == 0 || ids[^1] != _picked);
        ListingStyle.SetActive(chip.Slot, shown);
        if (shown)
            SettingsUI.SetOffsets(SettingsUI.Rect(chip.Slot), new float2(-PutLastWidth, -(top + HeadingHeight + 4f)), new float2(0f, -top));
    }

    private int LayEditingCells(QuickLayout.Group group, int cell, float top, bool instant)
    {
        if (_landing != null && _hand != null && _overGroup == group)
        {
            var at = CellAt(_overIndex, top);
            SettingsUI.Place(_landing, at.x, at.y, _cellWidth, _cellHeight);
        }
        if (_landing != null)
            ListingStyle.SetActive(_landing, Editing && _hand != null);
        if (group == QuickLayout.Group.Go)
        {
            if (_noGo != null)
            {
                bool nothing = Editing && cell == 0;
                ListingStyle.SetActive(_noGo, nothing);
                if (nothing)
                {
                    SettingsUI.SetOffsets(SettingsUI.Rect(_noGo), new float2(0f, -(top + _cellHeight)), new float2(0f, -top));
                    return 1;
                }
            }
            return cell;
        }
        if (!Editing || _addTile == null)
            return cell;
        _addGoal = CellAt(cell, top);
        if (instant || !_addPlaced)
            _addAt = _addGoal;
        _addPlaced = true;
        PlaceAdd();
        return cell + 1;
    }

    private void PlaceAdd() => SettingsUI.Place(_addTile!, _addAt.x, _addAt.y, _cellWidth, _cellHeight);

    private bool StepAdd(float share)
    {
        if (!Editing || _addTile == null || !_addPlaced)
            return false;
        var left = _addGoal - _addAt;
        bool there = share >= 1f || MathF.Abs(left.x) < 0.4f && MathF.Abs(left.y) < 0.4f;
        _addAt = there ? _addGoal : _addAt + left * share;
        PlaceAdd();
        return !there;
    }

    private float LayEditing(float top)
    {
        top += 10f;
        bool undo = _kept != null;
        float words = undo ? MathF.Max(0f, (QuickButton.Height - _hintHeight) * 0.5f) : 0f;
        SettingsUI.SetOffsets(SettingsUI.Rect(_hint!), new float2(0f, -(top + words + _hintHeight)), new float2(undo ? -BringBackRoom : 0f, -(top + words)));
        var bringBack = _bringBack!.Parent!;
        ListingStyle.SetActive(bringBack, undo);
        if (undo)
            SettingsUI.SetOffsets(SettingsUI.Rect(bringBack), new float2(0f, -(top + QuickButton.Height)), new float2(0f, -top));
        top += undo ? MathF.Max(QuickButton.Height, words + _hintHeight) : _hintHeight;
        _scroll ??= _root!.GetComponentInParents<ScrollRect>();
        float view = _scroll == null ? 0f : SettingsUI.Rect(_scroll.Slot).ArrangedRect.height;
        ListingStyle.SetActive(_addAbove!.Slot, _picked == null && _hand == null && view > 1f && _addGoal.y + _cellHeight > view);
        return top;
    }

    private void StepEditing()
    {
        float height = _hintText?.PreferredHeight ?? 0f;
        if (height > 1f && MathF.Abs(height - _hintHeight) > 0.5f)
        {
            _hintHeight = height;
            Lay(instant: false);
        }
    }

    // from the top left of the page
    private float2 OnPage(in UIInteractionContext context)
    {
        var point = context.PointIn(_root);
        var page = SettingsUI.Rect(_root!).ArrangedRect;
        return new float2(point.x - page.xMin, page.yMax - point.y);
    }

    private void Lift(Tile tile, in UIInteractionContext context)
    {
        if (_hand != null || !Editing)
            return;
        _picked = null;
        _hand = tile;
        _grip = OnPage(context) - tile.At;
        tile.Layer.OverlayLevel = 3;
        (_overGroup, _overIndex) = PlaceOf(tile.Id);
        PaintEditing();
        Lay(instant: false);
    }

    private (QuickLayout.Group, int) PlaceOf(string id)
    {
        int at = _shown[0].IndexOf(id);
        return at >= 0 ? (QuickLayout.Group.Go, at) : (QuickLayout.Group.Do, _shown[1].IndexOf(id));
    }

    // ignores a second hand or finger dragging another tile at the same time
    private void Carry(Tile tile, in UIInteractionContext context)
    {
        if (!ReferenceEquals(tile, _hand))
            return;
        ScrollAlong(context);
        var at = OnPage(context) - _grip;
        tile.At = new float2(System.Math.Clamp(at.x, -8f, MathF.Max(-8f, _laidWidth - tile.Size.x + 8f)),
            System.Math.Clamp(at.y, -8f, MathF.Max(-8f, _height - tile.Size.y + 8f)));
        Place(tile);
        var over = PlaceUnder(tile.At + tile.Size * 0.5f, tile.Id);
        if (over == (_overGroup, _overIndex))
            return;
        (_overGroup, _overIndex) = over;
        Lay(instant: false);
    }

    private (QuickLayout.Group, int) PlaceUnder(float2 point, string id)
    {
        float edge = (_sectionEnd[0] + _tilesTop[1]) * 0.5f;
        var group = point.y < edge ? QuickLayout.Group.Go : QuickLayout.Group.Do;
        int i = (int)group;
        int others = _shown[i].Count - (_shown[i].Contains(id) ? 1 : 0);
        int row = System.Math.Max(0, (int)MathF.Floor((point.y - _tilesTop[i] + Gap * 0.5f) / (_cellHeight + Gap)));
        int column = System.Math.Clamp((int)MathF.Floor((point.x + Gap * 0.5f) / (_cellWidth + Gap)), 0, _across - 1);
        return (group, System.Math.Clamp(row * _across + column, 0, others));
    }

    private void ScrollAlong(in UIInteractionContext context)
    {
        _scroll ??= _root!.GetComponentInParents<ScrollRect>();
        if (_scroll == null || _scroll.ScrollRange.y <= 0f || World == null)
            return;
        var view = SettingsUI.Rect(_scroll.Slot).ArrangedRect;
        float way = context.LocalPoint.y > view.yMax - EdgeRoom ? -1f : context.LocalPoint.y < view.yMin + EdgeRoom ? 1f : 0f;
        if (way == 0f)
            return;
        float now = _scroll.AbsolutePosition.y;
        float next = System.Math.Clamp(now + way * EdgeSpeed * World.Time.WallDelta, 0f, _scroll.ScrollRange.y);
        if (next != now)
            _scroll.AbsolutePosition = new float2(_scroll.AbsolutePosition.x, next);
    }

    private void Drop(Tile tile)
    {
        if (ReferenceEquals(tile, _hand))
            LetGo();
    }

    private void LetGo()
    {
        if (_hand is not { } tile)
            return;
        _hand = null;
        tile.Layer.OverlayLevel = 0;
        var from = PlaceOf(tile.Id);
        if (from != (_overGroup, _overIndex))
            Send(tile.Id, _overGroup, _overIndex);
        _overIndex = -1;
        Changed();
    }

    // index doesnt count the tile being moved
    private void Send(string id, QuickLayout.Group group, int index)
    {
        var others = new List<string>(_shown[(int)group]);
        others.Remove(id);
        QuickLayout.Move(id, group, index < others.Count ? others[index] : null);
    }

    private void Pick(string? id)
    {
        _picked = id;
        PaintEditing();
        Lay(instant: false);
    }

    private void Pressed(Tile tile)
    {
        if (!Editing)
            return;
        if (_picked == null)
        {
            Pick(tile.Id);
            return;
        }
        if (_picked == tile.Id)
        {
            Pick(null);
            return;
        }
        string id = _picked;
        var (group, index) = PlaceOf(tile.Id);
        _picked = null;
        Send(id, group, index);
        Changed();
    }

    private void PutLast(QuickLayout.Group group)
    {
        if (_picked is not { } id)
            return;
        _picked = null;
        QuickLayout.Move(id, group, null);
        Changed();
    }

    private void TakeOff(Tile tile)
    {
        if (_hand != null)
            return;
        _picked = null;
        QuickLayout.Remove(tile.Id);
        Changed();
    }

    private void PressAdd()
    {
        if (_picked != null)
            PutLast(QuickLayout.Group.Do);
        else
            SetAddOpen(_add is not { Open: true });
    }

    public void SetAddOpen(bool open)
    {
        if (Menu == null || Dash is not { } dash)
            return;
        if (open)
        {
            _add ??= new QuickAddPanel(dash, Menu, () => SetAddOpen(false));
            _add.Show();
        }
        else
        {
            _add?.Hide();
        }
    }
}
