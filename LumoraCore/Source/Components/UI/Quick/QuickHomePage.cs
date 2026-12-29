// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

[ComponentCategory("Hidden")]
[UserspaceOnly]
public sealed partial class QuickHomePage : QuickPage
{
    private const float Gap = 8f;
    private const float HeadingHeight = 16f;
    private const float HeadingGap = 7f;
    private const float SectionGap = 12f;
    private const float LeastText = 11.5f;
    // narrowest a go to tile gets when one more joins the row
    private const float LeastGoTile = 80f;

    private sealed class Tile
    {
        public string Id = string.Empty;
        public QuickTile Face = null!;
        public Slot Slot = null!;
        public DrawBatchRoot Layer = null!;
        public MenuEntry? Entry;
        public QuickPins.Pin? Pin;
        public EditCover? Cover;
        public bool On;
        // both from the top left of the page, At is where it is and Goal where it belongs
        public float2 At;
        public float2 Goal;
        public float2 Size;
        public bool Placed;

        public string Name => Entry?.Label.Resolve() ?? Pin?.Name ?? string.Empty;
    }

    private readonly Dictionary<string, Tile> _tiles = new(StringComparer.Ordinal);
    private readonly List<string>[] _shown = { new(), new() };
    private readonly List<string>[] _read = { new(), new() };
    private readonly Text?[] _headings = new Text?[2];
    private readonly float[] _tilesTop = new float[2];
    private readonly float[] _sectionEnd = new float[2];
    private Slot? _root;
    private Text? _empty;
    private bool _stale;
    private bool _moving;
    private float _laidWidth;
    private float _cellWidth;
    private float _cellHeight = QuickTile.Height;
    private int _across = 4;
    private int _goAcross = 4;
    private float _goWidth;
    private float _height;

    public override LocaleText Title => Editing ? QuickEditLocale.Title : QuickLocale.TitleHome;

    public override float ContentHeight => _height;

    internal IReadOnlyList<string> ShownIn(QuickLayout.Group group) => _shown[(int)group];
    internal QuickTile? TileOf(string id) => _tiles.GetValueOrDefault(id)?.Face;

    protected override void Build(Slot root, Dashboard dash)
    {
        _root = root;
        for (int i = 0; i < 2; i++)
        {
            var heading = SettingsUI.Label(root, i == 0 ? "GoTo" : "Actions", Semibold(dash), DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Left,
                new float2(0f, 1f), new float2(1f, 1f), float2.Zero, float2.Zero);
            LocaleTextRegistry.Bind(heading, i == 0 ? QuickEditLocale.GoTo : QuickEditLocale.Do);
            heading.HitTarget.Value = false;
            _headings[i] = heading;
        }
        _empty = SettingsUI.Label(root, "Empty", Regular(dash), DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Center,
            new float2(0f, 1f), new float2(1f, 1f), new float2(0f, -60f), float2.Zero, shrinkToFit: true);
        _empty.AutoSizeFloor.Value = LeastText;
        LocaleTextRegistry.Bind(_empty, QuickEditLocale.Empty);
        _empty.HitTarget.Value = false;
        BuildControls(dash, root);
        QuickLayout.Changed += OnLayoutChanged;
        Sync();
        Lay(instant: true);
    }

    public override void OnDestroy()
    {
        QuickLayout.Changed -= OnLayoutChanged;
        base.OnDestroy();
    }

    private void OnLayoutChanged()
    {
        _stale = true;
        if (!_startingOver)
            _kept = null;
    }

    protected override void OnShown()
    {
        Sync();
        Lay(instant: true);
    }

    protected override void OnHidden()
    {
        SetMicPopover(false);
        SetEditing(false);
        HideSaid();
        Settle();
    }

    internal override void Reselected()
    {
        SetMicPopover(false);
        SetEditing(false);
        if (_scroll != null)
            _scroll.AbsolutePosition = float2.Zero;
    }

    protected internal override bool Back()
    {
        if (MicPopoverOpen)
        {
            SetMicPopover(false);
            return true;
        }
        return BackInEditing();
    }

    public override void OnCommonUpdate()
    {
        base.OnCommonUpdate();
        if (_root == null || World == null)
            return;
        if (_stale && _hand == null)
        {
            Sync();
            Lay(instant: false);
        }
        if (_moving)
            Step(World.Time.WallDelta);
        if (Editing)
            StepEditing();
    }

    private void Sync()
    {
        _stale = false;
        for (int i = 0; i < 2; i++)
        {
            var group = (QuickLayout.Group)i;
            QuickLayout.Read(group, _read[i]);
            _shown[i].Clear();
            foreach (var id in _read[i])
            {
                if (_tiles.ContainsKey(id) ? Keeps(id) : Make(id))
                    _shown[i].Add(id);
            }
        }
        List<string>? gone = null;
        foreach (var id in _tiles.Keys)
        {
            if (!_shown[0].Contains(id) && !_shown[1].Contains(id))
                (gone ??= new List<string>()).Add(id);
        }
        if (gone != null)
        {
            foreach (var id in gone)
            {
                if (_tiles.Remove(id, out var tile) && !tile.Slot.IsDestroyed)
                {
                    tile.Face.Clear();
                    tile.Slot.Destroy();
                }
                if (_picked == id)
                    _picked = null;
            }
        }
        PaintEditing();
    }

    private bool Keeps(string id) => _tiles[id].Entry is { } entry ? entry.IsOffered : QuickLayout.PinOf(id) != null;

    private bool Make(string id)
    {
        var entry = MenuEntries.Find(id);
        var pin = entry == null ? QuickLayout.PinOf(id) : null;
        if (Dash is not { } dash || _root == null || (entry != null ? !entry.IsOffered : pin == null))
            return false;
        var slot = SettingsUI.Child(_root, "Tile " + id, new float2(0f, 1f), new float2(0f, 1f), float2.Zero, float2.Zero);
        var tile = new Tile { Id = id, Slot = slot, Layer = slot.AttachComponent<DrawBatchRoot>(), Entry = entry, Pin = pin };
        tile.Face = entry != null
            ? QuickTile.Stacked(dash, slot, entry.Icon, entry.Hue, entry.Label, () => Run(entry))
            : QuickTile.Stacked(dash, slot, IconOf(pin!.Kind), HueOf(pin.Kind), pin.Name, () => Run(pin));
        tile.Face.Refused = Say;
        tile.Face.SetDestructive(entry?.Leaves == true);
        _tiles.Add(id, tile);
        if (Editing)
            Cover(tile);
        Refresh(tile);
        return true;
    }

    internal static string IconOf(QuickPins.Kind kind) => kind switch
    {
        QuickPins.Kind.World => "worlds",
        QuickPins.Kind.Avatar => "avatar",
        _ => "friends",
    };

    internal static color HueOf(QuickPins.Kind kind) => ActionColour.Of(kind switch
    {
        QuickPins.Kind.World => ActionColour.Worlds,
        QuickPins.Kind.Avatar => ActionColour.Avatar,
        _ => ActionColour.Friends,
    });

    private void Run(MenuEntry entry)
    {
        if (Menu == null)
            return;
        HideSaid();
        entry.Press(Menu, Say);
        Poll();
    }

    private void Run(QuickPins.Pin pin)
    {
        if (Menu == null)
            return;
        HideSaid();
        switch (pin.Kind)
        {
            case QuickPins.Kind.World:
                Menu.OpenWorld(Menu.WorldFeed.FromPin(pin));
                break;
            case QuickPins.Kind.Friend:
                Menu.OpenPerson(pin.Id);
                break;
            default:
                if (World != null)
                    AvatarWear.StartById(World, pin.Id, pin.Name, report => Say(report.Words.Resolve(), hold: !report.Ended));
                break;
        }
    }

    protected override void Poll()
    {
        if (_root == null)
            return;
        // some buttons come and go with the headset, the clipboard or a screen
        if (_hand == null && Differs())
        {
            Sync();
            Lay(instant: false);
        }
        else if (_hand == null && MathF.Abs(PageWidth - _laidWidth) > 0.5f)
        {
            Lay(instant: true);
        }
        foreach (var tile in _tiles.Values)
            Refresh(tile);
        PollControls();
        PollSaid();
        _add?.Poll();
    }

    private bool Differs()
    {
        for (int i = 0; i < 2; i++)
        {
            QuickLayout.Read((QuickLayout.Group)i, _read[i]);
            int at = 0;
            foreach (var id in _read[i])
            {
                bool here = MenuEntries.Find(id) is { } entry ? entry.IsOffered : QuickLayout.PinOf(id) != null;
                if (!here)
                    continue;
                if (at >= _shown[i].Count || _shown[i][at] != id)
                    return true;
                at++;
            }
            if (at != _shown[i].Count)
                return true;
        }
        return false;
    }

    private void Refresh(Tile tile)
    {
        if (tile.Entry is { } entry)
        {
            bool on = entry.IsOn;
            if (on != tile.On)
            {
                tile.On = on;
                if (entry.OnLabel is { } other)
                    tile.Face.SetLabel(on ? other : entry.Label);
            }
            tile.Face.SetLit(on && !Editing);
            tile.Face.SetAvailable(entry.Why?.Invoke());
            tile.Face.SetBadge(Editing ? 0 : entry.Count?.Invoke() ?? 0);
            tile.Face.SetTip(entry.Hint.Resolve());
            return;
        }
        if (tile.Pin is { } pin && Menu != null)
            Refresh(tile, pin, Menu.WorldFeed);
    }

    private void Refresh(Tile tile, QuickPins.Pin pin, QuickWorldFeed feed)
    {
        switch (pin.Kind)
        {
            case QuickPins.Kind.World:
                {
                    var world = feed.FromPin(pin);
                    tile.Face.SetText(world.Name);
                    tile.Face.SetPicture(feed.Pictures.For(world));
                    tile.Face.SetTip(QuickEditLocale.OpensWorld(world.Name).Resolve());
                    break;
                }
            case QuickPins.Kind.Avatar:
                {
                    // the shelf is only read once something has shown it, until then the name and picture stored in the pin have to do
                    var held = AvatarShelf.Current.Find(pin.Id);
                    string name = held?.Name ?? pin.Name;
                    tile.Face.SetText(name);
                    tile.Face.SetPicture(feed.Pictures.For(new QuickWorldEntry { Key = pin.Id, PictureHash = held?.Entry.ThumbnailHash ?? PictureHash(pin.Picture) }), square: true);
                    tile.Face.SetLit(!Editing && AvatarWear.IsWorn(pin.Id));
                    tile.Face.SetTip(QuickEditLocale.WearsAvatar(name).Resolve());
                    break;
                }
            default:
                {
                    var friend = Engine.Current?.Social?.FindFriend(pin.Id);
                    string name = friend?.Username ?? pin.Name;
                    tile.Face.SetText(name);
                    tile.Face.SetFace(pin.Id, name, friend?.AvatarHash ?? pin.Picture, friend?.AnimatedPictures == true, friend?.Presence.Mode);
                    tile.Face.SetTip(QuickEditLocale.OpensFriend(name).Resolve());
                    break;
                }
        }
    }

    internal static string? PictureHash(string? picture)
    {
        const string scheme = "lumora:///";
        return picture != null && picture.StartsWith(scheme, StringComparison.Ordinal) ? picture[scheme.Length..] : picture;
    }

    private float PageWidth
    {
        get
        {
            float width = _root == null ? 0f : SettingsUI.Rect(_root).ArrangedRect.width;
            return width > 1f ? width : (Menu?.PanelSize.x ?? 500f) - 36f;
        }
    }

    private void Lay(bool instant)
    {
        if (_root == null)
            return;
        float width = _laidWidth = PageWidth;
        _across = width >= 400f ? 4 : width >= 290f ? 3 : 2;
        _cellWidth = (width - Gap * (_across - 1)) / _across;
        // one go to tile past a full row squeezes in rather than sitting on a row of its own. not while editing, the
        // drop spots and the add tile go by the plain grid
        int go = _shown[(int)QuickLayout.Group.Go].Count;
        _goAcross = !Editing && go == _across + 1 && (width - Gap * _across) / go >= LeastGoTile ? go : _across;
        _goWidth = (width - Gap * (_goAcross - 1)) / _goAcross;
        int rows = Rows(go, _goAcross) + Rows(_shown[(int)QuickLayout.Group.Do].Count, _across);
        // 2 units off each tile so three rows and the card under them still fit the page
        _cellHeight = !Editing && rows == 3 ? QuickTile.Height - 2f : QuickTile.Height;
        float top = 0f;
        for (int i = 0; i < 2; i++)
            top = LaySection((QuickLayout.Group)i, top, instant);
        bool none = !Editing && _shown[0].Count + _shown[1].Count == 0;
        ListingStyle.SetActive(_empty!.Slot, none);
        if (none)
            top = 60f;
        if (Editing)
        {
            top = LayEditing(top);
        }
        else
        {
            top += rows > 2 ? 10f : 14f;
            LayControls(top);
            top += ControlsHeight;
        }
        _height = top;
        LaySaid();
        if (instant)
            Settle();
        else
            _moving = true;
    }

    private static int Rows(int cells, int across) => (cells + across - 1) / across;

    private float LaySection(QuickLayout.Group group, float top, bool instant)
    {
        int i = (int)group;
        var ids = _shown[i];
        var heading = _headings[i]!;
        bool headed = Editing || ids.Count > 0;
        ListingStyle.SetActive(heading.Slot, headed);
        if (!headed)
        {
            _tilesTop[i] = _sectionEnd[i] = top;
            return top;
        }
        if (top > 0f)
            top += SectionGap;
        SettingsUI.SetOffsets(SettingsUI.Rect(heading.Slot), new float2(0f, -(top + HeadingHeight)), new float2(-110f, -top));
        LayPutLast(group, top);
        top += HeadingHeight + HeadingGap;
        _tilesTop[i] = top;
        bool go = group == QuickLayout.Group.Go;
        int across = go ? _goAcross : _across;
        float wide = go ? _goWidth : _cellWidth;
        int cell = 0;
        foreach (var id in ids)
        {
            var tile = _tiles[id];
            if (ReferenceEquals(tile, _hand))
                continue;
            // skips the cell the held tile would land in
            if (_hand != null && _overGroup == group && cell == _overIndex)
                cell++;
            Aim(tile, cell++, top, across, wide);
        }
        if (_hand != null && _overGroup == group && cell <= _overIndex)
            cell++;
        cell = LayEditingCells(group, cell, top, instant);
        int rows = Rows(cell, across);
        top += rows > 0 ? rows * (_cellHeight + Gap) - Gap : 0f;
        _sectionEnd[i] = top;
        return top;
    }

    private float2 CellAt(int cell, float top) => CellAt(cell, top, _across, _cellWidth);

    private float2 CellAt(int cell, float top, int across, float wide)
        => new(cell % across * (wide + Gap), top + cell / across * (_cellHeight + Gap));

    private void Aim(Tile tile, int cell, float top, int across, float wide)
    {
        tile.Goal = CellAt(cell, top, across, wide);
        tile.Size = new float2(wide, _cellHeight);
        if (tile.Placed)
            return;
        tile.Placed = true;
        tile.At = tile.Goal;
        Place(tile);
    }

    private static void Place(Tile tile) => SettingsUI.Place(tile.Slot, tile.At.x, tile.At.y, tile.Size.x, tile.Size.y);

    private void Step(float delta)
    {
        float share = 1f - MathF.Exp(-18f * MathF.Min(delta, 0.1f));
        bool moving = false;
        foreach (var tile in _tiles.Values)
        {
            if (ReferenceEquals(tile, _hand))
                continue;
            var left = tile.Goal - tile.At;
            bool there = MathF.Abs(left.x) < 0.4f && MathF.Abs(left.y) < 0.4f;
            tile.At = there ? tile.Goal : tile.At + left * share;
            moving |= !there;
            Place(tile);
        }
        moving |= StepAdd(share);
        _moving = moving;
    }

    private void Settle()
    {
        _moving = false;
        foreach (var tile in _tiles.Values)
        {
            tile.At = tile.Goal;
            Place(tile);
        }
        StepAdd(1f);
    }

    // along the bottom while the page leaves room there, else over the first heading, never
    // over anything that can be pressed

    private const float SaidHeight = 34f;
    private const float SaidHeightSlim = 22f;
    private const float SaidFor = 4f;

    private Slot? _said;
    private Text? _saidText;
    private ScrollRect? _scroll;
    private float _saidLeft;

    internal string SaidShown => _said is { IsDestroyed: false } said && said.ActiveSelf.Value ? _saidText!.Content.Value : string.Empty;

    internal void Say(string words) => Say(words, hold: false);

    private void Say(string words, bool hold)
    {
        if (IsDestroyed || _root == null || Dash is not { } dash)
            return;
        if (string.IsNullOrEmpty(words) || !Slot.ActiveSelf.Value)
        {
            HideSaid();
            return;
        }
        if (_said == null || _said.IsDestroyed)
        {
            _said = SettingsUI.Child(_root, "Said", new float2(0f, 1f), new float2(1f, 1f), float2.Zero, float2.Zero);
            _said.OrderOffset.Value = 100;
            _said.AttachComponent<DrawBatchRoot>().OverlayLevel = 4;
            SettingsUI.Panel(_said, DashTheme.SurfaceHover, BigPaint.OnRim(DashTheme.Accent), DashTheme.RadiusControl);
            _said.AttachComponent<PointerElement>().Pressed += _ => HideSaid();
            _saidText = SettingsUI.Label(_said, "Text", Semibold(dash), DashTheme.FontSmall, DashTheme.Text, TextHorizontalAlignment.Center,
                float2.Zero, float2.One, new float2(12f, 0f), new float2(-12f, 0f), shrinkToFit: true);
            _saidText.AutoSizeFloor.Value = LeastText;
            _saidText.HitTarget.Value = false;
        }
        ListingStyle.SetText(_saidText!, words);
        _saidLeft = hold ? 60f : SaidFor;
        LaySaid();
        ListingStyle.SetActive(_said, true);
    }

    private void HideSaid()
    {
        if (_said is { IsDestroyed: false })
            ListingStyle.SetActive(_said, false);
    }

    private void LaySaid()
    {
        if (_said is not { IsDestroyed: false } said || _root == null)
            return;
        _scroll ??= _root.GetComponentInParents<ScrollRect>();
        var view = _scroll == null ? default : SettingsUI.Rect(_scroll.Slot).ArrangedRect;
        float room = view.height > 1f ? view.height : SettingsUI.Rect(_root).ArrangedRect.height;
        bool below = _height + SaidHeight + 12f <= room;
        float top = below ? room - 4f - SaidHeight : _scroll != null && _scroll.ScrollRange.y > 0f ? _scroll.AbsolutePosition.y : 0f;
        SettingsUI.SetOffsets(SettingsUI.Rect(said), new float2(0f, -(top + (below ? SaidHeight : SaidHeightSlim))), new float2(0f, -top));
    }

    private void PollSaid()
    {
        if (_said is not { IsDestroyed: false } said || !said.ActiveSelf.Value)
            return;
        _saidLeft -= PollInterval;
        if (_saidLeft <= 0f)
            HideSaid();
        else
            LaySaid();
    }
}
