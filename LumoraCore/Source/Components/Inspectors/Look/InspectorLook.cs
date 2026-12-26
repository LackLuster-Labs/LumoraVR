// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Assets;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.UI;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components;

// the inspector's own look. the shared builders in InspectorUI stay as they are, graphs, the keyboard and the code
// editor build with those and must not change
internal static class InspectorLook
{
    // sRGB in, linear out, see DashTheme. rims and fills are opaque, a faint see-through white blends in linear and
    // shows about two stops too bright
    private static color S(int rgb, float a = 1f)
        => new color(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, 1f).ToLinear().WithAlpha(a);

    public static readonly color Ink = DashTheme.Text;
    public static readonly color Soft = S(0xD9D6E8);
    public static readonly color Dim = DashTheme.TextDim;
    public static readonly color Dots = S(0x8D8AA6);
    public static readonly color GripInk = S(0x6D6A88);
    public static readonly color Faded = S(0x55536A);
    public static readonly color Hint = S(0x7D7A99);
    public static readonly color Line = S(0x34324A);
    public static readonly color Guide = S(0x2C2B37);
    public static readonly color Card = DashTheme.Surface;
    public static readonly color CardRim = S(0x353344);
    public static readonly color HeaderRim = S(0x363446);
    public static readonly color SectionFill = S(0x201F2D);
    public static readonly color SectionRim = S(0x47445F);
    public static readonly color Well = DashTheme.Field;
    public static readonly color SwitchOffRim = S(0x2F2E36);
    public static readonly color SwitchOnRim = S(0x9B8DF8);
    public static readonly color Danger = S(0xEF7F86);
    public static readonly color DangerFill = S(0x3A1F2A);
    public static readonly color DangerRim = S(0x5C313B);
    public static readonly color DangerHover = S(0x4A2733);
    public static readonly color DangerPressed = S(0x5A2F3D);
    public static readonly color Selected = S(0x403A6C);
    public static readonly color Hover = new(1f, 1f, 1f, 0.06f);
    public static readonly color Pressed = new(1f, 1f, 1f, 0.12f);

    public const float Radius = 10f;
    public const float WellRadius = 9f;
    public const float IconSize = 15f;
    public const float IconGap = 6f;
    public const float Pad = 10f;

    private const string IconRoot = "res://Assets/Textures/Icons/";

    public enum Tone
    {
        Plain,
        Danger,
        Accent,
        Quiet,
        Sunk,
    }

    // ---- shared pictures and the bold face, one each per panel -------------------------------------

    private static Slot Holder(Slot context, string name)
    {
        var theme = context.GetComponentInParent<UITheme>();
        return (theme?.Slot ?? context).FindChildOrAdd(name);
    }

    public static ImageProvider Picture(Slot context, string icon)
    {
        var holder = Holder(context, "LookIcons");
        var url = new Uri(IconRoot + icon + ".svg");
        foreach (var kept in holder.GetComponents<ImageProvider>())
        {
            if (!kept.IsDestroyed && kept.URL.Value == url)
                return kept;
        }
        var picture = holder.AttachComponent<ImageProvider>();
        // the UI shader samples without mips, icons are drawn near their own size so thin strokes dont shimmer
        picture.GenerateMipmaps.Value = false;
        picture.AllowCompression.Value = false;
        picture.MaxSizeOverride.Value = -1;
        picture.URL.Value = url;
        return picture;
    }

    public static IAssetProvider<FontSet> Bold(Slot context)
    {
        var holder = Holder(context, "ThemeBold");
        var font = holder.GetComponent<FontProvider>();
        if (font != null && !font.IsDestroyed)
            return font;
        font = holder.AttachComponent<FontProvider>();
        font.URL.Value = DashTheme.FontBold;
        font.FallbackURLs.Add(DashTheme.FontRegular);
        return font;
    }

    public static void Embolden(Text? text, Slot context)
    {
        if (text != null && !text.IsDestroyed)
            text.Font.Target = Bold(context);
    }

    // ---- pieces ---------------------------------------------------------------------------------------

    // marks drawn as shapes, everything else is a picture. a picture is a draw of its own in every row it sits in
    private static LookGlyph.Kind? Shape(string icon) => icon switch
    {
        "more" => LookGlyph.Kind.Dots,
        "grip-dots" => LookGlyph.Kind.Grip,
        "forward" => LookGlyph.Kind.ChevronRight,
        "back" => LookGlyph.Kind.ChevronLeft,
        "chevron-down" => LookGlyph.Kind.ChevronDown,
        "up" => LookGlyph.Kind.ArrowUp,
        "arrow-down" => LookGlyph.Kind.ArrowDown,
        "close" => LookGlyph.Kind.Close,
        "plus" => LookGlyph.Kind.Plus,
        "trash" => LookGlyph.Kind.Trash,
        "copy" => LookGlyph.Kind.Copy,
        "package" => LookGlyph.Kind.Cube,
        "magnifier" => LookGlyph.Kind.Lens,
        _ => null,
    };

    // an icon centred in its host, presses go through to the host
    public static Graphic Icon(Slot host, string icon, float size, in color tint)
    {
        var mark = host.AddSlot("Icon");
        var rect = mark.AttachComponent<RectTransform>();
        rect.AnchorMin.Value = rect.AnchorMax.Value = new float2(0.5f, 0.5f);
        rect.OffsetMin.Value = new float2(-size * 0.5f, -size * 0.5f);
        rect.OffsetMax.Value = new float2(size * 0.5f, size * 0.5f);
        return Mark(mark, icon, size, tint);
    }

    // an icon at a fixed spot from the host's left edge, for icon and words buttons that share one left column
    public static Graphic IconAt(Slot host, string icon, float left, float size, in color tint)
    {
        var mark = host.AddSlot("Icon");
        var rect = mark.AttachComponent<RectTransform>();
        rect.AnchorMin.Value = new float2(0f, 0.5f);
        rect.AnchorMax.Value = new float2(0f, 0.5f);
        rect.OffsetMin.Value = new float2(left, -size * 0.5f);
        rect.OffsetMax.Value = new float2(left + size, size * 0.5f);
        return Mark(mark, icon, size, tint);
    }

    // the icon drawn by the slot itself, so a button needs no child for it
    public static Graphic Mark(Slot slot, string icon, float size, in color tint)
    {
        if (Shape(icon) is { } kind)
        {
            var glyph = slot.AttachComponent<LookGlyph>();
            glyph.Shape.Value = kind;
            // a glyph fills less of its box than a picture's artwork, this keeps the two the same size
            glyph.Size.Value = size * 1.2f;
            glyph.Tint.Value = tint;
            return glyph;
        }
        var image = slot.AttachComponent<Image>();
        image.Texture.Target = Picture(slot, icon);
        image.PreserveAspect.Value = true;
        image.Tint.Value = tint;
        image.HitTarget.Value = false;
        return image;
    }

    public static Sync<color>? TintOf(Graphic? graphic) => graphic switch
    {
        LookGlyph glyph => glyph.Tint,
        Image image => image.Tint,
        LookPlate plate => plate.Tint,
        _ => null,
    };

    // a picture icon for the window's own tools, drawn at its size in the middle of the host
    public static Image Picture(Slot host, string icon, float size, in color tint)
    {
        var mark = host.AddSlot("Icon");
        var rect = mark.AttachComponent<RectTransform>();
        rect.AnchorMin.Value = rect.AnchorMax.Value = new float2(0.5f, 0.5f);
        rect.OffsetMin.Value = new float2(-size * 0.5f, -size * 0.5f);
        rect.OffsetMax.Value = new float2(size * 0.5f, size * 0.5f);
        var image = mark.AttachComponent<Image>();
        image.Texture.Target = Picture(mark, icon);
        image.PreserveAspect.Value = true;
        image.Tint.Value = tint;
        image.HitTarget.Value = false;
        return image;
    }

    // a press target that is only its mark, the mark's tint lights on hover
    public static Button MarkButton(Slot slot, string icon, float size, in color rest, in color hover, in color pressed)
    {
        var mark = Mark(slot, icon, size, rest);
        if (mark is Image image)
            image.HitTarget.Value = true;
        var button = slot.AttachComponent<Button>();
        if (TintOf(mark) is { } tint)
            Shades(button.AddStateTint(tint, rest), rest, hover, pressed);
        return button;
    }

    // explicit shades, the driver derives them from the rest colour's alpha so a clear button would never light up
    public static void Shades(StateTint? driver, in color rest, in color hover, in color pressed)
    {
        if (driver == null || driver.IsDestroyed)
            return;
        driver.RestColor.Value = rest;
        driver.HoverColor.Value = hover;
        driver.PushedColor.Value = pressed;
        driver.DisabledColor.Value = rest;
        if (driver.Interaction.Target is { } element)
            driver.Apply(element);
        else
            driver.Apply();
    }

    public static (color Fill, color Rim, color Words) Colours(Tone tone) => tone switch
    {
        Tone.Danger => (DangerFill, DangerRim, Danger),
        Tone.Accent => (DashTheme.Accent, color.Transparent, DashTheme.OnAccent),
        Tone.Quiet => (color.Transparent, color.Transparent, Soft),
        Tone.Sunk => (Well, color.Transparent, Ink),
        _ => (Card, CardRim, Ink),
    };

    // plate and press for a new button slot, the relay hands the argument to the handler like RelayButton does
    private static Button Plate(Slot slot, Component handler, string argument, Tone tone, float radius)
    {
        var (fill, rim, _) = Colours(tone);
        var plate = slot.AttachComponent<LookPlate>();
        plate.CornerRadius.Value = radius;
        plate.Tint.Value = fill;
        plate.Rim.Value = rim;
        var button = slot.AttachComponent<Button>();
        var driver = button.AddStateTint(plate.Tint, fill);
        switch (tone)
        {
            case Tone.Quiet: Shades(driver, fill, Hover, Pressed); break;
            case Tone.Accent: Shades(driver, fill, DashTheme.AccentHover, DashTheme.AccentPressed); break;
            case Tone.Danger: Shades(driver, fill, DangerHover, DangerPressed); break;
            case Tone.Sunk: Shades(driver, fill, DashTheme.SurfaceHover, DashTheme.SurfacePressed); break;
            default: Shades(driver, fill, DashTheme.SurfaceHover, DashTheme.SurfacePressed); break;
        }
        var relay = slot.AttachComponent<InspectorButtonRelay>();
        relay.Argument.Value = argument;
        relay.Handler.Target = handler;
        button.SetAction(relay.OnPressed);
        return button;
    }

    private static Text Words(UIBuilder ui, Slot host, in LocaleText label, float size, in color ink, bool bold)
    {
        var text = host.AddSlot("Text");
        text.AttachComponent<RectTransform>();
        var words = text.AttachComponent<Text>();
        words.Size.Value = size;
        words.Color.Value = ink;
        words.Font.Target = bold ? Bold(host) : ui.Style.Font!;
        words.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        words.WordWrap.Value = false;
        LocaleTextRegistry.Bind(words, in label);
        return words;
    }

    // icon and words in a fixed or flexible width, both from the left edge so buttons stacked in a column line up.
    // a long translation shrinks to fit rather than running out of the button
    public static Button Button(UIBuilder ui, Component handler, string argument, in LocaleText label, float width,
        string? icon, Tone tone = Tone.Plain, float size = InspectorUI.FontSize - 2f)
    {
        ui.PushStyle();
        if (width > 0f)
            ui.MinWidth(width).PreferredWidth(width).FlexibleWidth(0f);
        else
            ui.FlexibleWidth(1f);
        var slot = ui.Next("Button");
        ui.PopStyle();
        var button = Plate(slot, handler, argument, tone, Radius);
        var ink = Colours(tone).Words;
        float left = Pad;
        if (icon != null)
        {
            IconAt(slot, icon, Pad, IconSize, tone == Tone.Plain ? Dim : ink);
            left = Pad + IconSize + IconGap;
        }
        var words = Words(ui, slot, label, size, ink, bold: false);
        var rect = words.RectTransform!;
        InspectorUI.FillParent(rect);
        rect.OffsetMin.Value = new float2(left, 0f);
        rect.OffsetMax.Value = new float2(-4f, 0f);
        words.HorizontalAlignment.Value = icon == null ? TextHorizontalAlignment.Center : TextHorizontalAlignment.Left;
        // a long translation goes onto two lines like it did, only a single word too long for the button shrinks
        words.WordWrap.Value = true;
        words.AutoSizeHorizontal.Value = true;
        words.AutoSizeVertical.Value = true;
        words.AutoSizeFloor.Value = 9f;
        return button;
    }

    // a button from Button narrower than this drops its icon, the words keep their room and size. polled with writes
    // gated, a resize is the only thing that moves it
    public static void FitIcon(Slot button, float least = 85f)
    {
        if (button.FindChild("Icon", recursive: false) is not { } icon || button.FindChild("Text", recursive: false)?.GetComponent<Text>() is not { } words)
            return;
        float width = button.GetComponent<RectTransform>()?.ArrangedRect.width ?? 0f;
        // not laid out yet
        if (width <= 1f)
            return;
        bool room = width >= least;
        if (icon.ActiveSelf.Value != room)
            icon.ActiveSelf.Value = room;
        var inset = new float2(room ? Pad + IconSize + IconGap : 4f, 0f);
        if (words.RectTransform is { } rect && rect.OffsetMin.Value != inset)
            rect.OffsetMin.Value = inset;
        var align = room ? TextHorizontalAlignment.Left : TextHorizontalAlignment.Center;
        if (words.HorizontalAlignment.Value != align)
            words.HorizontalAlignment.Value = align;
    }

    // as wide as its icon and words, for a row of buttons that each take what they need
    public static Button Fitted(UIBuilder ui, Component handler, string argument, in LocaleText label, string? icon,
        Tone tone = Tone.Plain, float size = InspectorUI.FontSize - 2f, float pad = Pad)
    {
        var slot = ui.Root.AddSlot("Button");
        slot.AttachComponent<RectTransform>();
        return Grouped(ui, slot, handler, argument, label, icon, tone, size, pad, MainAxisAlignment.Start, bold: false);
    }

    // icon and words centred together, for a lone wide button
    public static Button Centred(UIBuilder ui, Component handler, string argument, in LocaleText label, string? icon,
        Tone tone, float size, bool bold)
    {
        ui.PushStyle().FlexibleWidth(1f);
        var slot = ui.Next("Button");
        ui.PopStyle();
        return Grouped(ui, slot, handler, argument, label, icon, tone, size, Pad, MainAxisAlignment.Center, bold);
    }

    private static Button Grouped(UIBuilder ui, Slot slot, Component handler, string argument, in LocaleText label,
        string? icon, Tone tone, float size, float pad, MainAxisAlignment align, bool bold)
    {
        var button = Plate(slot, handler, argument, tone, tone == Tone.Accent ? DashTheme.RadiusCard : Radius);
        var layout = slot.AttachComponent<HorizontalLayout>();
        layout.PaddingLeft.Value = pad;
        layout.PaddingRight.Value = pad;
        layout.Spacing.Value = 7f;
        layout.StretchWidth.Value = false;
        layout.StretchHeight.Value = true;
        layout.MainAlignment.Value = align;
        var ink = Colours(tone).Words;
        if (icon != null)
        {
            var glyph = slot.AddSlot("Icon");
            glyph.AttachComponent<RectTransform>();
            var element = glyph.AttachComponent<LayoutElement>();
            element.MinWidth.Value = element.PreferredWidth.Value = IconSize;
            element.FlexibleWidth.Value = 0f;
            Mark(glyph, icon, IconSize, tone == Tone.Plain ? Dim : ink);
        }
        Words(ui, slot, label, size, ink, bold);
        return button;
    }

    // an icon on a clear backing that lights on hover, for small row tools like the dots, up, down and remove
    public static Button IconButton(UIBuilder ui, Component handler, string argument, string icon, float width,
        in color ink, float size = 14f, bool backed = false)
    {
        ui.PushStyle().MinWidth(width).PreferredWidth(width).FlexibleWidth(0f);
        var slot = ui.Next("Button");
        ui.PopStyle();
        var button = Plate(slot, handler, argument, backed ? Tone.Sunk : Tone.Quiet, 8f);
        Icon(slot, icon, size, ink);
        return button;
    }

    // a clear button showing only its icon, the press is the editor's own method so it survives a duplicate
    public static Button Tool(UIBuilder ui, string icon, Action<Button, UIInteractionContext> press, in color ink, float width = 26f, float size = 14f)
    {
        ui.PushStyle().MinWidth(width).PreferredWidth(width).FlexibleWidth(0f);
        var slot = ui.Next("Button");
        ui.PopStyle();
        var plate = slot.AttachComponent<LookPlate>();
        plate.Tint.Value = color.Transparent;
        plate.CornerRadius.Value = 7f;
        var button = slot.AttachComponent<Button>();
        button.SetAction(press);
        Shades(button.AddStateTint(plate.Tint, color.Transparent), color.Transparent, Hover, Pressed);
        Icon(slot, icon, size, ink);
        return button;
    }

    // a rounded side button of a stepper, its arrow as the icon
    public static Button Step(UIBuilder ui, string icon, Action<Button, UIInteractionContext> press)
    {
        ui.PushStyle().MinWidth(32f).PreferredWidth(32f).FlexibleWidth(0f);
        var slot = ui.Next("Button");
        ui.PopStyle();
        var plate = slot.AttachComponent<LookPlate>();
        plate.Tint.Value = Card;
        plate.CornerRadius.Value = WellRadius;
        var button = slot.AttachComponent<Button>();
        button.SetAction(press);
        Shades(button.AddStateTint(plate.Tint, Card), Card, DashTheme.SurfaceHover, DashTheme.SurfacePressed);
        Icon(slot, icon, 13f, Dim);
        return button;
    }

    // the value between a stepper's sides, in a well. the well goes on first, a slot draws its graphics in order
    public static Text StepValue(UIBuilder ui)
    {
        ui.PushStyle().FlexibleWidth(1f);
        var value = ui.Next("Text");
        ui.PopStyle();
        WellBehind(value);
        var text = value.AttachComponent<Text>();
        text.Size.Value = InspectorUI.FontSize;
        text.Color.Value = InspectorUI.TextColor;
        text.Font.Target = ui.Style.Font!;
        text.HorizontalAlignment.Value = TextHorizontalAlignment.Center;
        text.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        if (ui.Root.GetComponent<HorizontalLayout>() is { } row && row.Spacing.Value < 6f)
            row.Spacing.Value = 6f;
        return text;
    }

    // the value box of a member row, the same structure CreateTextInput makes with a well for its backing
    public static TextInput Input(UIBuilder ui, string name, TextHorizontalAlignment alignment, in color rule)
    {
        var slot = ui.Next(name);
        ui.DescendInto(slot);
        var well = slot.AttachComponent<LookPlate>();
        well.Tint.Value = InspectorUI.RowColor;
        well.Rule.Value = rule;
        well.CornerRadius.Value = WellRadius;
        var input = slot.AttachComponent<TextInput>();

        var textSlot = slot.AddSlot("Text");
        var rect = textSlot.AttachComponent<RectTransform>();
        InspectorUI.FillParent(rect);
        rect.OffsetMin.Value = new float2(10f, 2f);
        rect.OffsetMax.Value = new float2(-10f, -2f);
        var text = textSlot.AttachComponent<Text>();
        text.Size.Value = InspectorUI.FontSize;
        text.Color.Value = InspectorUI.TextColor;
        text.HorizontalAlignment.Value = alignment;
        text.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        text.WordWrap.Value = false;
        text.ClipToRect.Value = true;
        text.KeepCaretVisible.Value = true;
        var theme = slot.GetComponentInParent<UITheme>();
        if (theme?.ThemeFont != null)
            text.Font.Target = theme.ThemeFont;
        ui.Ascend();
        return input;
    }

    // a value's lane colour by its name in the struct, x red, y green, z blue
    public static color AxisRule(string? path)
    {
        if (string.IsNullOrEmpty(path))
            return color.Transparent;
        int dot = path.LastIndexOf('.');
        string leaf = dot < 0 ? path : path[(dot + 1)..];
        return leaf switch
        {
            "x" => Lane(InspectorUI.AxisXColor),
            "y" => Lane(InspectorUI.AxisYColor),
            "z" => Lane(InspectorUI.AxisZColor),
            _ => color.Transparent,
        };
    }

    // the line under a lane, a little quieter than the axis letter
    public static color Lane(in color axis) => axis.WithAlpha(0.6f);

    // a dark rounded box behind something that has none, like an enum's value
    public static void WellBehind(Slot slot, float radius = WellRadius)
    {
        var well = slot.AttachComponent<LookPlate>();
        well.Tint.Value = InspectorUI.RowColor;
        well.CornerRadius.Value = radius;
    }

    // a component's kind by its category, from the icons we have. a kind with no fitting icon gets the plain cog
    public static string CategoryIcon(Type type)
    {
        string path = (Attribute.GetCustomAttribute(type, typeof(ComponentCategoryAttribute)) as ComponentCategoryAttribute)?.Category ?? "";
        int cut = path.IndexOf('/');
        string top = cut < 0 ? path : path[..cut];
        string sub = cut < 0 ? "" : path[(cut + 1)..];
        return top switch
        {
            "Assets" => sub switch
            {
                "Materials" or "Material Overrides" => "material",
                _ when sub.StartsWith("Materials/", StringComparison.Ordinal) => "material",
                "Textures" or "Cubemaps" or "Volume Textures" or "Video" => "image",
                "Files" => "files",
                _ => "package",
            },
            "Rendering" => "eye",
            "Users" => sub == "Locomotion" ? "walk" : "avatar",
            "Avatar" => "avatar",
            "Interaction" => sub switch
            {
                "" or "Grabbables" => "move",
                "Tools" => "wrench",
                _ => "laser",
            },
            "Audio" => "volume",
            "Media" => "media-play",
            "Network" => "broadcast",
            "Data" => "document",
            "Animation" => "pose",
            "World" => "worlds",
            "UI" => "panes",
            "Utility" => "wrench",
            _ => "settings",
        };
    }
}
