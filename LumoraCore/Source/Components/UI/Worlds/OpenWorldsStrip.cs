// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Management;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI.Worlds;

// the worlds open on this machine on one slim line. being in several at once is easy to miss so it sits over
// every list, what doesnt fit is under Open here - xlinka
internal sealed class OpenWorldsStrip
{
    public const float Height = 34f;
    private const float Gap = 8f;
    private const float Cross = 22f;
    private const float NameMost = 190f;
    private const float Dot = 8f;

    private static readonly LocaleText Heading = "Worlds.OpenBand.Heading".AsLocale("You're in");
    private static readonly LocaleText CloseTip = "Worlds.Close.Button".AsLocale("Close");
    private static readonly LocaleText Alone = "Worlds.OpenBand.Alone".AsLocale("only you");
    private static LocaleText Hosting(int people) => "Worlds.OpenBand.Hosting".AsLocale("{0, plural, one {# person} other {# people}}, hosting", people);
    private static LocaleText Visiting(int people) => "Worlds.OpenBand.Visiting".AsLocale("{0, plural, one {# person} other {# people}}", people);

    private sealed class Tile
    {
        public Slot Slot = null!;
        public RoundedPanel Plate = null!;
        public RoundedPanel Dot = null!;
        public Text Name = null!;
        public Text Line = null!;
        public Slot Cross = null!;
        public Image CrossGlyph = null!;
        public World? World;
        public bool Focused;
        public bool Hovered;
        public float Width;
    }

    public readonly Slot Slot;
    private readonly Dashboard _dash;
    private readonly Action<World> _open;
    private readonly Action<World> _close;
    private readonly Func<World, bool> _closes;
    private readonly Text _head;
    private readonly List<Tile> _tiles = new();
    private readonly Slot _rest;
    private readonly Text _restWord;
    private float _width;

    public int TilesShown => _tiles.FindAll(t => t.Slot.ActiveSelf.Value).Count;
    public string RestShown => _rest.ActiveSelf.Value ? _restWord.Content.Value : string.Empty;

    public (Slot Slot, Slot? Cross, string Words)? TileOf(World world)
    {
        var tile = _tiles.Find(t => ReferenceEquals(t.World, world) && t.Slot.ActiveSelf.Value);
        return tile == null ? null : (tile.Slot, tile.Cross.ActiveSelf.Value ? tile.Cross : null, tile.Name.Content.Value + " " + tile.Line.Content.Value);
    }

    public OpenWorldsStrip(Dashboard dash, Slot host, Action<World> open, Action<World> close, Func<World, bool> closes, Action all)
    {
        Slot = host;
        _dash = dash;
        _open = open;
        _close = close;
        _closes = closes;
        _head = SettingsUI.Label(host, "Head", dash.FontSemibold.Target ?? dash.Font.Target, DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Left,
            float2.Zero, new float2(0f, 1f), new float2(2f, 0f), new float2(90f, 0f));
        _head.HitTarget.Value = false;
        LocaleTextRegistry.Bind(_head, Heading);
        _rest = SettingsUI.Child(host, "Rest", float2.Zero, new float2(0f, 1f), float2.Zero, float2.Zero);
        var plate = SettingsUI.Panel(_rest, DashTheme.Surface, BigPaint.CardRim, DashTheme.RadiusControl);
        _restWord = SettingsUI.FillLabel(_rest, "Word", dash.FontSemibold.Target ?? dash.Font.Target, DashTheme.FontSmall, DashTheme.TextDim);
        _restWord.HitTarget.Value = false;
        var button = _rest.AttachComponent<RoundedButton>();
        button.CornerRadius.Value = DashTheme.RadiusControl;
        button.Clicked += (_, _) => all();
        button.HoverEntered += _ => SettingsUI.SetFill(plate, DashTheme.SurfaceHover);
        button.HoverExited += _ => SettingsUI.SetFill(plate, DashTheme.Surface);
        _rest.ActiveSelf.Value = false;
    }

    public void Layout(float width) => _width = width;

    public void Set(IReadOnlyList<World> worlds, World? focused)
    {
        float left = 2f + MathF.Ceiling(BigAction.Letters(_head.Content.Value)) + 14f;
        float x = left;
        int shown = 0;
        for (int i = 0; i < worlds.Count; i++)
        {
            var world = focused != null && worlds.Contains(focused) ? i == 0 ? focused : worlds[IndexBehind(worlds, focused, i)] : worlds[i];
            if (shown == _tiles.Count)
                _tiles.Add(Make(shown));
            var tile = _tiles[shown];
            Fill(tile, world, ReferenceEquals(world, focused));
            float after = worlds.Count - i - 1 > 0 ? 48f : 0f;
            if (shown > 0 && x + tile.Width + after > _width)
                break;
            SettingsUI.SetOffsets(SettingsUI.Rect(tile.Slot), new float2(x, 0f), new float2(x + tile.Width, 0f));
            ListingStyle.SetActive(tile.Slot, true);
            x += tile.Width + Gap;
            shown++;
        }
        for (int i = shown; i < _tiles.Count; i++)
        {
            _tiles[i].World = null;
            ListingStyle.SetActive(_tiles[i].Slot, false);
        }
        int rest = worlds.Count - shown;
        ListingStyle.SetActive(_rest, rest > 0);
        if (rest > 0)
        {
            ListingStyle.SetText(_restWord, "+" + rest);
            SettingsUI.SetOffsets(SettingsUI.Rect(_rest), new float2(x, 0f), new float2(x + 40f, 0f));
        }
    }

    private static int IndexBehind(IReadOnlyList<World> worlds, World focused, int at)
    {
        int seen = 0;
        for (int i = 0; i < worlds.Count; i++)
        {
            if (!ReferenceEquals(worlds[i], focused) && ++seen == at)
                return i;
        }
        return at;
    }

    private void Fill(Tile tile, World world, bool focused)
    {
        tile.World = world;
        tile.Focused = focused;
        string name = WorldManager.DisplayName(world);
        int people = QuickMenu.PeopleIn(world);
        bool loading = world.State != World.WorldState.Running || world.IsLoading;
        string line = loading ? world.LoadStateDescription.Resolve() : people <= 1 ? Alone.Resolve() : (world.IsAuthority ? Hosting(people) : Visiting(people)).Resolve();
        ListingStyle.SetText(tile.Name, name);
        ListingStyle.SetText(tile.Line, line);
        bool closes = _closes(world);
        ListingStyle.SetActive(tile.Cross, closes);
        float called = MathF.Min(NameMost, MathF.Ceiling(BigAction.Letters(name) * 1.04f) + 2f);
        float said = MathF.Ceiling(BigAction.Letters(line) * 0.96f) + 2f;
        float at = 12f + Dot + 8f;
        SettingsUI.SetOffsets(SettingsUI.Rect(tile.Name.Slot), new float2(at, 0f), new float2(at + called, 0f));
        at += called + 8f;
        SettingsUI.SetOffsets(SettingsUI.Rect(tile.Line.Slot), new float2(at, 0f), new float2(at + said, 0f));
        tile.Width = at + said + (closes ? 6f + Cross + 6f : 12f);
        Paint(tile);
    }

    private Tile Make(int index)
    {
        var semibold = _dash.FontSemibold.Target ?? _dash.Font.Target;
        var tile = new Tile { Slot = SettingsUI.Child(Slot, "World" + index, float2.Zero, new float2(0f, 1f), float2.Zero, float2.Zero) };
        tile.Slot.AttachComponent<DrawBatchRoot>();
        tile.Plate = SettingsUI.Panel(tile.Slot, DashTheme.Surface, BigPaint.CardRim, DashTheme.RadiusControl);
        tile.Dot = SettingsUI.Panel(SettingsUI.Child(tile.Slot, "Dot", new float2(0f, 0.5f), new float2(0f, 0.5f), new float2(12f, -Dot * 0.5f), new float2(12f + Dot, Dot * 0.5f)),
            DashTheme.TextMuted, color.Transparent, Dot * 0.5f);
        tile.Name = SettingsUI.Label(tile.Slot, "Name", semibold, DashTheme.FontSmall, DashTheme.Text, TextHorizontalAlignment.Left, float2.Zero, new float2(0f, 1f), float2.Zero, float2.Zero);
        tile.Line = SettingsUI.Label(tile.Slot, "Line", _dash.Font.Target, 12.5f, DashTheme.TextMuted, TextHorizontalAlignment.Left, float2.Zero, new float2(0f, 1f), float2.Zero, float2.Zero);
        tile.Name.HitTarget.Value = tile.Line.HitTarget.Value = false;
        var button = tile.Slot.AttachComponent<RoundedButton>();
        button.CornerRadius.Value = DashTheme.RadiusControl;
        button.Clicked += (_, _) => { if (tile.World is { IsDestroyed: false } world) _open(world); };
        button.HoverEntered += _ => { tile.Hovered = true; Paint(tile); };
        button.HoverExited += _ => { tile.Hovered = false; Paint(tile); };

        tile.Cross = SettingsUI.Child(tile.Slot, "Close", new float2(1f, 0.5f), new float2(1f, 0.5f), new float2(-(6f + Cross), -Cross * 0.5f), new float2(-6f, Cross * 0.5f));
        tile.Cross.AttachComponent<DrawBatchRoot>();
        var plate = SettingsUI.Panel(tile.Cross, color.Transparent, color.Transparent, 6f);
        tile.CrossGlyph = SettingsUI.Child(tile.Cross, "Glyph", new float2(0.5f, 0.5f), new float2(0.5f, 0.5f), new float2(-5f, -5f), new float2(5f, 5f)).AttachComponent<Image>();
        tile.CrossGlyph.Texture.Target = _dash.IconProvider("close");
        tile.CrossGlyph.PreserveAspect.Value = true;
        tile.CrossGlyph.HitTarget.Value = false;
        tile.CrossGlyph.Tint.Value = DashTheme.TextMuted;
        var cross = tile.Cross.AttachComponent<RoundedButton>();
        cross.CornerRadius.Value = 6f;
        LocaleTextRegistry.Bind(cross.Tip, CloseTip);
        cross.Clicked += (_, _) => { if (tile.World is { IsDestroyed: false } world) _close(world); };
        cross.HoverEntered += _ => { SettingsUI.SetFill(plate, BigPaint.Soft(DashTheme.Negative, true)); SettingsUI.SetTint(tile.CrossGlyph, DashTheme.NegativeHover); };
        cross.HoverExited += _ => { SettingsUI.SetFill(plate, color.Transparent); SettingsUI.SetTint(tile.CrossGlyph, DashTheme.TextMuted); };
        return tile;
    }

    private static void Paint(Tile tile)
    {
        if (tile.Plate.IsDestroyed)
            return;
        SettingsUI.SetPaint(tile.Plate, tile.Hovered ? DashTheme.SurfaceHover : DashTheme.Surface, tile.Focused ? BigPaint.SoftRim(DashTheme.Positive, tile.Hovered) : BigPaint.CardRim);
        SettingsUI.SetFill(tile.Dot, tile.Focused ? DashTheme.Positive : BigPaint.RowGlyph);
    }
}
