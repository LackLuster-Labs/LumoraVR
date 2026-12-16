// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Assets;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

internal sealed class QuickTile
{
    public const float Height = 74f;
    private const float Glyph = 24f;
    private const float GlyphGap = 7f;
    private const float LeastLabel = 11.5f;
    private const float PictureHeight = 40f;
    private const float InlineTile = 40f;
    private const float InlineGlyph = 22f;
    private const float InlineGap = 12f;
    // the left inset every quick row and tile shares, switch rows person rows and nameplate rows start here too
    public const float RowInset = 16f;
    private const float BadgeHeight = 18f;

    private static readonly color Rest = BigPaint.Card;
    private static readonly color Rim = BigPaint.CardRim;

    public readonly Slot Slot;
    public readonly RoundedButton Button;
    public readonly color Hue;
    private readonly RoundedPanel _panel;
    private readonly Image _glyph;
    private readonly RoundedPanel? _glyphTile;
    private readonly Text _label;
    private readonly Text? _note;
    private bool _noteShown = true;
    private readonly Dashboard _dash;
    private readonly Action _press;
    private Slot? _badge;
    private Text? _badgeText;
    private int _badgeShown;
    private string _icon;
    private string _tip = string.Empty;
    private string? _why;
    private bool _hovered;
    private bool _pushed;
    private bool _lit;
    private bool _destructive;
    private bool _arranged;

    // gets the reason when a tile that cant run is pressed, a beam or a thumb never rests
    // on it long enough to get the tip
    public Action<string>? Refused;

    public string Label => _label.Content.Value;
    public string Note => _note?.Content.Value ?? string.Empty;
    public bool Available => _why == null;
    public bool Lit => _lit;
    public int BadgeCount => _badgeShown;
    public string Icon => _icon;

    private QuickTile(Slot slot, RoundedButton button, RoundedPanel panel, Image glyph, RoundedPanel? glyphTile, Text label,
        Text? note, Dashboard dash, in color hue, string icon, Action press)
    {
        Slot = slot;
        Button = button;
        _panel = panel;
        _glyph = glyph;
        _glyphTile = glyphTile;
        _label = label;
        _note = note;
        _dash = dash;
        Hue = hue;
        _icon = icon;
        _press = press;
    }

    public static QuickTile Stacked(Dashboard dash, Slot host, string icon, in color hue, in LocaleText label, Action press)
    {
        var panel = SettingsUI.Panel(host, Rest, Rim, DashTheme.RadiusCard);
        var column = QuickCentre.Column(host, "Group", GlyphGap, 6f, 6f);
        var glyphBox = QuickCentre.Box(column, "GlyphBox", Glyph, Glyph);
        var glyphSlot = SettingsUI.Child(glyphBox, "Glyph", new float2(0.5f, 0.5f), new float2(0.5f, 0.5f),
            new float2(-Glyph * 0.5f, -Glyph * 0.5f), new float2(Glyph * 0.5f, Glyph * 0.5f));
        var glyph = GlyphOn(glyphSlot, dash, icon, hue);
        var text = QuickCentre.Shrink(QuickCentre.Word(column, "Label", dash.FontSemibold.Target ?? dash.Font.Target, DashTheme.FontSmall, DashTheme.Text));
        text.AutoSizeFloor.Value = LeastLabel;
        LocaleTextRegistry.Bind(text, label);
        return Finish(dash, host, panel, glyph, null, text, null, hue, icon, press);
    }

    // glyph tile in a fixed column at the tile's left, word and note left-aligned after it, the pair centred up and
    // down. tiles stacked or side by side then share one glyph x and one word x, a group centred in each tile goes
    // ragged - xlinka
    public static QuickTile Inline(Dashboard dash, Slot host, string icon, in color hue, in LocaleText label, Action press)
    {
        var panel = SettingsUI.Panel(host, Rest, Rim, DashTheme.RadiusCard);
        var row = QuickCentre.Row(host, "Group", InlineGap, Helio.UI.Layout.MainAxisAlignment.Start, left: RowInset, right: RowInset);
        var tileSlot = QuickCentre.Box(row, "Tile", InlineTile, InlineTile);
        var tile = SettingsUI.Panel(tileSlot, BigPaint.Soft(hue), color.Transparent, DashTheme.RadiusControl);
        var glyphSlot = SettingsUI.Child(tileSlot, "Glyph", new float2(0.5f, 0.5f), new float2(0.5f, 0.5f),
            new float2(-InlineGlyph * 0.5f, -InlineGlyph * 0.5f), new float2(InlineGlyph * 0.5f, InlineGlyph * 0.5f));
        var glyph = GlyphOn(glyphSlot, dash, icon, hue);
        var lines = QuickCentre.Lines(row, "Words", 4f);
        var text = QuickCentre.Word(lines, "Label", dash.FontSemibold.Target ?? dash.Font.Target, DashTheme.FontBody, DashTheme.Text,
            TextHorizontalAlignment.Left);
        LocaleTextRegistry.Bind(text, label);
        var note = QuickCentre.Word(lines, "Note", dash.Font.Target, DashTheme.FontLabel, DashTheme.TextDim, TextHorizontalAlignment.Left);
        var entry = Finish(dash, host, panel, glyph, tile, text, note, hue, icon, press);
        entry.SetNote(string.Empty);
        return entry;
    }

    private static Image GlyphOn(Slot slot, Dashboard dash, string icon, in color hue)
    {
        var glyph = slot.AttachComponent<Image>();
        glyph.Texture.Target = dash.IconProvider(icon);
        glyph.PreserveAspect.Value = true;
        glyph.HitTarget.Value = false;
        glyph.Tint.Value = hue;
        return glyph;
    }

    private static QuickTile Finish(Dashboard dash, Slot host, RoundedPanel panel, Image glyph, RoundedPanel? tile, Text label,
        Text? note, in color hue, string icon, Action press)
    {
        label.HitTarget.Value = false;
        if (note != null)
            note.HitTarget.Value = false;
        var button = host.AttachComponent<RoundedButton>();
        button.CornerRadius.Value = DashTheme.RadiusCard;
        var entry = new QuickTile(host, button, panel, glyph, tile, label, note, dash, hue, icon, press);
        button.Clicked += (_, _) => entry.Press();
        button.HoverEntered += _ => { entry._hovered = true; entry.Paint(); };
        button.HoverExited += _ => { entry._hovered = false; entry._pushed = false; entry.Paint(); };
        button.Pressed += _ => { entry._pushed = true; entry.Paint(); };
        button.Released += _ => { entry._pushed = false; entry.Paint(); };
        entry.Paint();
        return entry;
    }

    private void Press()
    {
        if (_why == null)
            _press();
        else
            Refused?.Invoke(_why);
    }

    // null = can run, else greyed with the reason as its tip
    public void SetAvailable(string? reason)
    {
        if (reason == _why)
            return;
        bool was = _why == null;
        _why = reason;
        ShowTip();
        if (was == (reason == null))
            return;
        if (Refused == null)
            ListingStyle.SetInteractable(Button, reason == null);
        Paint();
    }

    public void SetTip(string tip)
    {
        if (tip == _tip)
            return;
        _tip = tip;
        ShowTip();
    }

    private void ShowTip()
    {
        string tip = _arranged ? string.Empty : _why ?? _tip;
        if (Button.Tip.Value != tip)
            Button.Tip.Value = tip;
    }

    // while the page is edited, no rim and nothing greyed whatever the tile can do right now
    public void SetArranged(bool arranged)
    {
        if (arranged == _arranged)
            return;
        _arranged = arranged;
        _hovered = false;
        _pushed = false;
        ShowTip();
        Paint();
    }

    public void SetLit(bool lit)
    {
        if (lit == _lit)
            return;
        _lit = lit;
        Paint();
    }

    public void SetDestructive(bool destructive)
    {
        if (destructive == _destructive)
            return;
        _destructive = destructive;
        Paint();
    }

    public void SetText(string label) => ListingStyle.SetText(_label, label);

    public void SetLabel(in LocaleText label) => LocaleTextRegistry.Bind(_label, label);

    // an empty note leaves the group, the word then sits in the middle beside its glyph
    public void SetNote(string note)
    {
        if (_note == null)
            return;
        ListingStyle.SetText(_note, note);
        bool shown = note.Length > 0;
        if (shown == _noteShown)
            return;
        _noteShown = shown;
        ListingStyle.SetActive(_note.Slot, shown);
    }

    public void SetIcon(string icon)
    {
        if (icon == _icon)
            return;
        _icon = icon;
        _glyph.Texture.Target = _dash.IconProvider(icon);
    }

    private Slot? _pictureBox;
    private RawImage? _picture;
    private QuickFace? _face;

    public bool PictureShown => _pictureBox is { IsDestroyed: false } box && box.ActiveSelf.Value;

    // the glyph stands in until the picture has pixels
    // square is for standing avatars, a wide crop cuts the bloody head off - xlinka
    public void SetPicture(IAssetProvider<TextureAsset>? picture, bool square = false)
    {
        bool ready = PeoplePictureCache.Ready(picture);
        if (_picture == null)
        {
            if (picture == null)
                return;
            _picture = BuildPictureBox(square).AttachComponent<RawImage>();
            _picture.Cover.Value = true;
            _picture.CornerRadius.Value = DashTheme.RadiusControl;
            _picture.HitTarget.Value = false;
        }
        if (!ReferenceEquals(_picture.Texture.Target, picture))
            _picture.Texture.Target = picture!;
        ShowPicture(ready);
    }

    public void SetFace(string account, string name, string? hash, bool moving, string? mode)
    {
        _face ??= new QuickFace(_dash, BuildPictureBox(square: true), PictureHeight, behind: Rest);
        _face.Bind(account, name, hash, moving, mode);
        ShowPicture(true);
    }

    // call before the slot is destroyed so the face gives its picture back
    public void Clear() => _face?.Clear();

    private Slot BuildPictureBox(bool square)
    {
        var column = Slot.FindChild("Group", recursive: false)!;
        _pictureBox = QuickCentre.Box(column, "PictureBox", PictureHeight, PictureHeight);
        _pictureBox.OrderOffset.Value = -1;
        _pictureBox.ActiveSelf.Value = false;
        const float half = PictureHeight * 0.5f;
        return square
            ? SettingsUI.Child(_pictureBox, "Frame", new float2(0.5f, 0.5f), new float2(0.5f, 0.5f), new float2(-half, -half), new float2(half, half))
            : SettingsUI.Fill(_pictureBox, "Frame");
    }

    private void ShowPicture(bool shown)
    {
        if (_pictureBox == null || _pictureBox.ActiveSelf.Value == shown)
            return;
        _pictureBox.ActiveSelf.Value = shown;
        ListingStyle.SetActive(_glyph.Slot.Parent!, !shown);
        if (Slot.FindChild("Group", recursive: false)?.GetComponent<Helio.UI.Layout.VerticalLayout>() is { } column)
            column.Spacing.Value = shown ? 3f : GlyphGap;
    }

    // 0 hides it
    public void SetBadge(int count)
    {
        if (count == _badgeShown)
            return;
        _badgeShown = count;
        if (count <= 0)
        {
            if (_badge != null)
                ListingStyle.SetActive(_badge, false);
            return;
        }
        if (_badge == null || _badge.IsDestroyed)
        {
            _badge = SettingsUI.Child(Slot, "Badge", float2.One, float2.One, float2.Zero, float2.Zero);
            SettingsUI.Panel(_badge, DashTheme.Negative, color.Transparent, BadgeHeight * 0.5f);
            _badgeText = SettingsUI.FillLabel(_badge, "Count", _dash.FontBold.Target ?? _dash.FontSemibold.Target ?? _dash.Font.Target, LeastLabel, DashTheme.OnAccent);
            _badgeText.HitTarget.Value = false;
        }
        string text = count > 99 ? "99+" : count.ToString();
        float width = MathF.Max(BadgeHeight, 7f * text.Length + 10f);
        SettingsUI.SetOffsets(SettingsUI.Rect(_badge), new float2(-width - 6f, -BadgeHeight - 6f), new float2(-6f, -6f));
        ListingStyle.SetText(_badgeText!, text);
        ListingStyle.SetActive(_badge, true);
    }

    private void Paint()
    {
        if (_panel.IsDestroyed)
            return;
        var hue = _destructive ? DashTheme.Negative : Hue;
        bool available = _why == null || _arranged;
        color fill = Rest;
        color rim = Rim;
        if (_arranged)
        {
            rim = color.Transparent;
        }
        else if (!available)
        {
            fill = BigPaint.Mix(DashTheme.Panel, Rest, 0.45f);
        }
        else if (_lit)
        {
            fill = BigPaint.On(hue, _hovered);
            rim = BigPaint.OnRim(hue);
        }
        else if (_hovered)
        {
            fill = _pushed ? DashTheme.SurfacePressed : BigPaint.CardHover;
            rim = BigPaint.SoftRim(hue);
        }
        SettingsUI.SetPaint(_panel, fill, rim);
        SettingsUI.SetTint(_glyph, available ? hue : BigPaint.Mix(DashTheme.Panel, DashTheme.TextMuted, 0.7f));
        if (_glyphTile != null && !_glyphTile.IsDestroyed)
            SettingsUI.SetFill(_glyphTile, available ? BigPaint.Soft(hue) : DashTheme.Field);
        ListingStyle.SetTextColor(_label, !available ? DashTheme.TextMuted : _destructive ? DashTheme.Negative : DashTheme.Text);
    }
}
