// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Assets;
using Lumora.Core.Components.UI;
using Lumora.Core.Math;

namespace Lumora.Core.Components;

// the attach window's paint and parts, canvas units on its 620 wide panel
internal static class SelectorLook
{
    private static color Hex(int rgb)
        => new color(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, 1f).ToLinear();

    public static readonly color Body = DashTheme.Text;
    public static readonly color Accent = DashTheme.Accent;
    public static readonly color Dim = Hex(0xA9A6C2);
    public static readonly color Faint = Hex(0x7D7A99);
    public static readonly color Locked = Hex(0x6D6A88);
    public static readonly color Folder = Hex(0xB9AEFC);
    public static readonly color Lit = Hex(0xE4DEFE);
    public static readonly color GlassLit = Hex(0xCFC8FF);

    // fills are see-through tints already mixed over what sits under them, a see-through fill blends in linear
    // here and comes out far brighter than meant
    public static readonly color Well = Hex(0x13121C);
    public static readonly color WellRim = Hex(0x232230);
    public static readonly color Field = Hex(0x0F0E17);
    public static readonly color FieldRim = Hex(0x2A2935);
    public static readonly color Halo = Hex(0x312D50);
    public static readonly color FolderFill = Hex(0x1C1B28);
    public static readonly color FolderHover = Hex(0x272638);
    public static readonly color FolderPushed = Hex(0x302E45);
    public static readonly color RowHover = Hex(0x1F1E2D);
    public static readonly color RowPushed = Hex(0x29273C);
    public static readonly color BackRim = Hex(0x262531);
    public static readonly color ArmedFill = Hex(0x312C53);
    public static readonly color Header = Hex(0x25223D);
    public static readonly color HeaderRim = Hex(0x433C74);
    public static readonly color Thumb = Hex(0x3A3946);

    public const float PagePad = 8f;
    public const float Gap = 10f;
    public const float SearchHeight = 48f;
    public const float SearchRadius = 13f;
    public const float HintHeight = 24f;
    public const float WellRadius = 16f;
    public const float WellInset = 7f;
    // the scrollbar sits in the right inset so a row never runs under its grab area
    public const float WellInsetRight = 14f;
    public const float RowHeight = 48f;
    public const float RowGap = 4f;
    public const float RowRadius = 12f;
    public const float Note = 36f;
    public const float HeaderRow = 52f;
    public const float Font = 17.5f;
    public const float Small = 15f;
    public const float IconLeft = 14f;
    public const float Icon = 20f;
    public const float TextLeft = 47f;
    public const float RightPad = 14f;
    public const float PathWidth = 210f;
    public const float TagHeight = 26f;
    public const float TagFont = 14f;

    // shell padding, page padding and the list insets off the panel width. only the first build guesses with it, rows
    // measure the laid out list
    public const float PageWidth = 620f - 16f - PagePad * 2f;
    public const float RowWidth = PageWidth - WellInset - WellInsetRight;

    public const string Search = "inspect";
    public const string Clear = "close";
    public const string Info = "info";
    public const string Back = "back";
    public const string Category = "folder";
    public const string Open = "chevron-right";
    public const string Part = "part";
    public const string Lock = "lock";
    public const string TypeArgument = "type";
    public static readonly string[] Icons = { Search, Clear, Info, Back, Category, Open, Part, Lock, TypeArgument };

    public static Slot Row(Slot parent, string name, float height)
    {
        var row = parent.AddSlot(name);
        row.AttachComponent<RectTransform>();
        var element = row.AttachComponent<LayoutElement>();
        element.MinHeight.Value = height;
        element.PreferredHeight.Value = height;
        // own chunk, a hover re-meshes this row and not the whole list
        row.AttachComponent<DrawBatchRoot>();
        return row;
    }

    public static RoundedPanel Plate(Slot slot, in color fill, in color rim, float radius, float ring = 1f)
    {
        var plate = SettingsUI.Panel(slot, fill, rim, radius);
        plate.OutlineThickness.Value = rim.a > 0f ? ring : 0f;
        return plate;
    }

    // hover and push repaint the plate on the pointing machine only
    public static void Tint(Button button, RoundedPanel plate, in color rest, in color hover, in color pushed)
    {
        var tint = button.AddStateTint(plate.Color, rest, TintBlend.Replace);
        tint.RestColor.Value = rest;
        tint.HoverColor.Value = hover;
        tint.PushedColor.Value = pushed;
        tint.DisabledColor.Value = rest;
        tint.Apply(button);
    }

    // an icon drawn on the row's own slot, one slot less per row. DrawRect is a share of the rect so it is worked out
    // from the width the row has, a negative left counts in from the right edge
    public static Image Glyph(Slot slot, IAssetProvider<TextureAsset>? icon, in color tint, float left, float size,
        float width, float height)
    {
        var image = slot.AttachComponent<Image>();
        image.Texture.Target = icon!;
        image.Tint.Value = tint;
        image.PreserveAspect.Value = true;
        image.HitTarget.Value = false;
        float x = left < 0f ? width + left - size : left;
        image.DrawRect.Value = new Rect(x / width, (height - size) * 0.5f / height, size / width, size / height);
        return image;
    }

    public static Text Words(Slot parent, string name, IAssetProvider<FontSet>? font, float size, in color tint,
        float left, float right, TextHorizontalAlignment align = TextHorizontalAlignment.Left)
    {
        var text = SettingsUI.Label(parent, name, font, size, tint, align, float2.Zero, float2.One,
            new float2(left, 0f), new float2(-right, 0f));
        text.ClipToRect.Value = true;
        text.HitTarget.Value = false;
        return text;
    }

    // close enough for a pill around a few words, bold Lato at size 1 plus a full square for anything CJK
    public static float Measure(string words, float size)
    {
        float width = 0f;
        foreach (char c in words)
        {
            width += c switch
            {
                >= (char)0x1100 => 1f,
                ' ' => 0.26f,
                'i' or 'l' or 'j' or '\'' or '.' or ',' => 0.27f,
                't' or 'f' or 'r' => 0.38f,
                'm' or 'w' => 0.84f,
                _ => char.IsUpper(c) ? 0.66f : 0.55f,
            };
        }
        return MathF.Ceiling(width * size);
    }

    // the press again look over an armed row, built on the pressing machine only and gone when the second press
    // stops counting. opaque so a search row's category path does not show through the tag
    public static Slot Armed(Slot row, Text? name, Image? icon, string tag, IAssetProvider<FontSet>? bold)
    {
        var glow = row.AddLocalSlot("Armed");
        var rect = glow.AttachComponent<RectTransform>();
        rect.AnchorMin.Value = float2.Zero;
        rect.AnchorMax.Value = float2.One;
        rect.OffsetMin.Value = float2.Zero;
        rect.OffsetMax.Value = float2.Zero;
        Plate(glow, ArmedFill, Accent, RowRadius, 1.5f);
        if (icon is { IsDestroyed: false })
        {
            var copy = glow.AttachComponent<Image>();
            copy.Texture.Target = icon.Texture.Target;
            copy.DrawRect.Value = icon.DrawRect.Value;
            copy.PreserveAspect.Value = true;
            copy.HitTarget.Value = false;
            copy.Tint.Value = Lit;
        }

        float width = Measure(tag, TagFont) + 22f;
        if (name is { IsDestroyed: false })
        {
            float left = name.RectTransform?.OffsetMin.Value.x ?? TextLeft;
            var words = Words(glow, "Text", name.Font.Target, name.Size.Value, Body, left, 10f + width + 10f);
            words.Content.Value = name.Content.Value;
        }

        var pill = SettingsUI.Child(glow, "Tag", new float2(1f, 0.5f), new float2(1f, 0.5f),
            new float2(-10f - width, -TagHeight * 0.5f), new float2(-10f, TagHeight * 0.5f));
        Plate(pill, Accent, color.Transparent, 8f);
        var label = pill.AttachComponent<Helio.UI.Text>();
        label.Font.Target = bold!;
        label.Size.Value = TagFont;
        label.Color.Value = Lit;
        label.HorizontalAlignment.Value = TextHorizontalAlignment.Center;
        label.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        label.WordWrap.Value = false;
        label.HitTarget.Value = false;
        label.Content.Value = tag;
        return glow;
    }
}
