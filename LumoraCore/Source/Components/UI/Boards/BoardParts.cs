// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Lumora.Core.Assets;
using Lumora.Core.Components.Assets;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI.Boards;

// everything in here is placed by its left and top edge, y down
internal sealed class BoardParts
{
    public const float Pad = 16f;
    public const float Gap = 8f;
    public const float Control = 38f;
    public const float FontNote = 17f;
    public const float FontSmall = 14f;

    public readonly FontProvider Regular;
    public readonly FontProvider Strong;

    private readonly Slot _fonts;
    private readonly TextShaper _shaper = new();

    public BoardParts(Slot fonts)
    {
        _fonts = fonts;
        Regular = Font(DashTheme.FontRegular);
        Strong = Font(DashTheme.FontSemibold);
    }

    private FontProvider Font(Uri url)
    {
        var font = _fonts.AttachComponent<FontProvider>();
        font.URL.Value = url;
        font.FallbackURLs.Add(DashTheme.FontRegular);
        return font;
    }

    // moves whenever glyphs land, heights measured before that are guesses
    public int Generation => (Regular.Asset?.CacheGeneration ?? -1) * 31 + (Strong.Asset?.CacheGeneration ?? -1);

    // height of the first row only, a tick box in front lines up with that. of course other scripts have taller letters
    public float FirstLine(string words, float size, float width)
    {
        var font = Regular.Asset;
        if (font is not { IsValid: true })
            return size * 1.2f;
        float line = font.GetLineHeight(size);
        if (words.Length == 0)
            return line;
        TextShaper.RequestGlyphs(font, words, size);
        _shaper.KeepLeadingSpaces = true;
        _shaper.Shape(font, words, size, true, width);
        return _shaper.Lines.Count == 0 ? line : line * _shaper.Lines[0].MaxSizeScale * _shaper.Lines[0].FontHeightScale;
    }

    // one line high while the font isnt here yet
    public float Height(string words, float size, float width, int most = int.MaxValue, bool strong = false)
    {
        var font = (strong ? Strong : Regular).Asset;
        if (font is not { IsValid: true })
            return MathF.Ceiling(size * 1.3f);
        float line = font.GetLineHeight(size);
        if (words.Length == 0)
            return MathF.Ceiling(line);
        TextShaper.RequestGlyphs(font, words, size);
        _shaper.KeepLeadingSpaces = true;
        _shaper.Shape(font, words, size, true, width);
        float height = 0f;
        for (int i = 0; i < _shaper.Lines.Count && i < most; i++)
            height += line * _shaper.Lines[i].MaxSizeScale * _shaper.Lines[i].FontHeightScale;
        return MathF.Ceiling(MathF.Max(height, line));
    }

    public float Width(string words, float size, bool strong = false)
    {
        var font = (strong ? Strong : Regular).Asset;
        if (font is not { IsValid: true })
            return words.Length * size * 0.55f;
        TextShaper.RequestGlyphs(font, words, size);
        _shaper.Shape(font, words, size, false, 0f);
        return _shaper.MaxLineWidth;
    }

    public static Slot Box(Slot parent, string name, float x, float top, float width, float height)
        => SettingsUI.Child(parent, name, new float2(0f, 1f), new float2(0f, 1f), new float2(x, -(top + height)), new float2(x + width, -top));

    public Text Label(Slot parent, string name, float size, in color ink, float x, float top, float width, float height,
        TextHorizontalAlignment align = TextHorizontalAlignment.Left, bool strong = false, bool shrink = true)
    {
        var text = SettingsUI.Label(parent, name, strong ? Strong : Regular, size, ink, align,
            new float2(0f, 1f), new float2(0f, 1f), new float2(x, -(top + height)), new float2(x + width, -top), shrinkToFit: shrink);
        text.HitTarget.Value = false;
        return text;
    }

    public Text Words(Slot parent, string name, float size, in color ink, float x, float top, float width, float height)
    {
        var text = Label(parent, name, size, ink, x, top, width, height, shrink: false);
        text.WordWrap.Value = true;
        text.VerticalAlignment.Value = TextVerticalAlignment.Top;
        return text;
    }

    public Image Icon(Slot parent, string name, in color ink, float size)
    {
        var slot = SettingsUI.Child(parent, "Icon", new float2(0.5f, 0.5f), new float2(0.5f, 0.5f), new float2(-size, -size) * 0.5f, new float2(size, size) * 0.5f);
        var image = slot.AttachComponent<Image>();
        image.PreserveAspect.Value = true;
        image.Tint.Value = ink;
        Draw(image, name);
        return image;
    }

    public void Draw(Image image, string name)
    {
        var picture = Picture(name);
        if (!ReferenceEquals(image.Texture.Target, picture))
            image.Texture.Target = picture;
    }

    private readonly Dictionary<string, ImageProvider> _pictures = new();
    private readonly List<BoardChip> _chips = new();

    // widths measured before the glyphs landed are a bit off, so every button measures again
    public void Measure()
    {
        _chips.RemoveAll(chip => chip.Slot.IsDestroyed);
        foreach (var chip in _chips)
            chip.Lay();
    }

    private ImageProvider Picture(string name)
    {
        if (_pictures.TryGetValue(name, out var kept) && !kept.IsDestroyed)
            return kept;
        var picture = _fonts.AttachComponent<ImageProvider>();
        picture.URL.Value = new Uri("res://Assets/Textures/Icons/" + name + ".svg");
        return _pictures[name] = picture;
    }

    public BoardChip Chip(Slot parent, LocaleText words, Action press, float x, float top, float width, float height = Control, bool primary = false)
        => Chip(parent, words.Fallback ?? "Chip", words.Resolve(), press, x, top, width, height, primary);

    public BoardChip Chip(Slot parent, string name, string words, Action press, float x, float top, float width, float height = Control, bool primary = false)
    {
        float size = primary ? FontNote : FontSmall;
        var chip = new BoardChip(this, SettingsChip.Build(Box(parent, name, x, top, width, height), primary ? Strong : Regular, size, DashTheme.RadiusControl),
            primary, size, width);
        _chips.Add(chip);
        chip.Say(words);
        chip.Lay();
        chip.Inner.Button.UnfocusOnPress.Value = true;
        chip.Inner.Button.Clicked += (_, _) => press();
        chip.Paint(on: false, can: true);
        return chip;
    }
}
