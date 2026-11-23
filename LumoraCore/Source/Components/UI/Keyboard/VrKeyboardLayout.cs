// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

public static class VrKeyboardLayout
{
    // canvas units and metres per unit, 0.64 m across with keys about 4 cm, big enough to hit with a laser from where
    // the keyboard opens
    public const float PanelWidth = 800f;
    public const float PanelHeight = 276f;
    public const float PanelScale = 0.0008f;
    private const float Padding = 6f;
    private const float RowSpacing = 4f;
    private const float KeyGap = 3f;
    private const float PreviewHeight = 32f;
    private const float KeyHeight = 33f;
    private const float KeyWidth = 49f;
    private const float LabelSize = 16f;
    // corner glyph size as a fraction of the main face
    private const float AltLabelScale = 0.55f;
    private const float PreviewSize = 15f;
    private const float CornerRadius = 8f;
    private const float LabelInset = 8f;

    // right column is three keys wide so numpad and arrows share one width
    private const float SideColumnWidth = KeyWidth * 3f + KeyGap * 2f;
    private const float SideColumnGap = 7f;
    private const float NumpadHeight = KeyHeight * 5f + RowSpacing * 4f;
    private const float ArrowsHeight = KeyHeight * 2f + RowSpacing;

    // modifier row, left to right. with the eight gaps these sum to exactly the padded content width
    private const float ShiftKeyWidth = 78f;
    private const float TabKeyWidth = 48f;
    private const float CopyKeyWidth = 52f;
    private const float SpaceKeyWidth = 130f;
    private const float PasteKeyWidth = 52f;
    private const float BackspaceKeyWidth = 78f;
    private const float EnterKeyWidth = 66f;
    private const float EscapeKeyWidth = 44f;
    private const float CloseKeyWidth = 56f;

    public static readonly color KeyFill = new color(0.22f, 0.20f, 0.34f, 1f);
    private static readonly color KeyBorder = new color(0.52f, 0.46f, 0.82f, 0.45f);
    private static readonly color PanelBorder = new color(0.52f, 0.46f, 0.82f, 0.55f);

    private static readonly string[] GlyphRows =
    {
        "1234567890-=",
        "qwertyuiop[]",
        "asdfghjkl;'\\",
        "zxcvbnm,./",
    };

    // index-aligned with GlyphRows, same row/column = same key
    private static readonly string[] ShiftGlyphRows =
    {
        "!@#$%^&*()_+",
        "QWERTYUIOP{}",
        "ASDFGHJKL:\"|",
        "ZXCVBNM<>?",
    };

    private static readonly string[] NumpadRows =
    {
        "789",
        "456",
        "123",
        "0.-",
        "+*/",
    };

    // root should be empty. panel size goes on root's rect
    public static KeyboardDesign Build(Slot root)
    {
        var theme = root.GetOrAttachComponent<UITheme>();
        // borrow the dashs font provider when there is one, same world so the ref is legal and one glyph atlas for
        // both
        // panels
        // keys never come up blank waiting on the themes default font URL to register -xlinka
        var dash = UserspaceDashboard.LocalInstance;
        if (dash != null && !dash.IsDestroyed && ReferenceEquals(dash.World, root.World) && dash.Font.Target != null)
            theme.Font.Target = dash.Font.Target;
        theme.PanelBackground.Value = InspectorUI.PaneColor;
        theme.Header.Value = InspectorUI.HeaderColor;
        theme.ButtonFill.Value = KeyFill;
        theme.Accent.Value = InspectorUI.AccentColor;
        theme.Separator.Value = PanelBorder;
        theme.Border.Value = KeyBorder;
        theme.CornerRadius.Value = CornerRadius;

        Size(root.GetOrAttachComponent<RectTransform>());
        root.GetOrAttachComponent<Canvas>();

        var grab = root.GetOrAttachComponent<Grabbable>();
        grab.AllowGrab.Value = true;
        grab.Scalable.Value = true;
        grab.Receivable.Value = false;
        grab.KeepMomentum.Value = false;

        var background = root.GetOrAttachComponent<BorderedImage>();
        background.Tint.Value = InspectorUI.PaneColor;
        background.BorderTint.Value = PanelBorder;
        ApplyRounded(theme, background);

        // theme parks providers on child slots here, a layout on the root would lay those out as keys
        var content = root.FindChildOrAdd("Content");
        var contentRect = content.GetOrAttachComponent<RectTransform>();
        contentRect.AnchorMin.Value = float2.Zero;
        contentRect.AnchorMax.Value = float2.One;
        contentRect.OffsetMin.Value = new float2(Padding, Padding);
        contentRect.OffsetMax.Value = new float2(-(Padding + SideColumnWidth + SideColumnGap), -Padding);

        var column = content.AttachComponent<VerticalLayout>();
        column.Spacing.Value = RowSpacing;
        column.ForceExpandWidth.Value = true;
        column.ForceExpandHeight.Value = false;
        // main grid is shorter than the right column, six rows vs seven, so centre it or the slack piles up
        // under the modifier row
        column.MainAlignment.Value = MainAxisAlignment.Center;

        var design = root.GetOrAttachComponent<KeyboardDesign>();
        design.Preview.Target = BuildPreviewStrip(theme, content);
        for (int i = 0; i < GlyphRows.Length; i++)
            BuildGlyphRow(theme, content, i);
        BuildModifierRow(theme, content);
        BuildSideColumn(theme, root);
        return design;
    }

    public static void Size(RectTransform rect)
    {
        rect.AnchorMin.Value = new float2(0.5f, 0.5f);
        rect.AnchorMax.Value = new float2(0.5f, 0.5f);
        rect.OffsetMin.Value = new float2(PanelWidth * -0.5f, PanelHeight * -0.5f);
        rect.OffsetMax.Value = new float2(PanelWidth * 0.5f, PanelHeight * 0.5f);
    }

    // numpad anchored top, arrows bottom. two separately anchored containers, not one long layout, so the gap between
    // them is set on purpose -xlinka
    private static void BuildSideColumn(UITheme theme, Slot root)
    {
        var side = root.FindChildOrAdd("SideColumn");
        var sideRect = side.GetOrAttachComponent<RectTransform>();
        sideRect.AnchorMin.Value = new float2(1f, 0f);
        sideRect.AnchorMax.Value = new float2(1f, 1f);
        sideRect.OffsetMin.Value = new float2(-(Padding + SideColumnWidth), Padding);
        sideRect.OffsetMax.Value = new float2(-Padding, -Padding);

        var numpad = side.AddSlot("Numpad");
        var numpadRect = numpad.AttachComponent<RectTransform>();
        numpadRect.AnchorMin.Value = new float2(0f, 1f);
        numpadRect.AnchorMax.Value = new float2(1f, 1f);
        numpadRect.OffsetMin.Value = new float2(0f, -NumpadHeight);
        numpadRect.OffsetMax.Value = float2.Zero;
        var numpadColumn = numpad.AttachComponent<VerticalLayout>();
        numpadColumn.Spacing.Value = RowSpacing;
        numpadColumn.ForceExpandWidth.Value = true;
        numpadColumn.ForceExpandHeight.Value = false;

        for (int i = 0; i < NumpadRows.Length; i++)
        {
            var row = BuildRow(numpad, "Numpad" + (i + 1), KeyHeight);
            AddKeyLayout(row);
            string glyphs = NumpadRows[i];
            for (int c = 0; c < glyphs.Length; c++)
            {
                string glyph = glyphs[c].ToString();
                // same glyph on both faces, the pad ignores shift
                BuildKey(theme, row, "Num" + glyph, glyph, glyph, VrKeyRole.Character, KeyWidth, KeyFill);
            }
        }

        var arrows = side.AddSlot("Arrows");
        var arrowsRect = arrows.AttachComponent<RectTransform>();
        arrowsRect.AnchorMin.Value = new float2(0f, 0f);
        arrowsRect.AnchorMax.Value = new float2(1f, 0f);
        arrowsRect.OffsetMin.Value = float2.Zero;
        arrowsRect.OffsetMax.Value = new float2(0f, ArrowsHeight);
        var arrowColumn = arrows.AttachComponent<VerticalLayout>();
        arrowColumn.Spacing.Value = RowSpacing;
        arrowColumn.ForceExpandWidth.Value = true;
        arrowColumn.ForceExpandHeight.Value = false;

        var top = BuildRow(arrows, "ArrowsTop", KeyHeight);
        AddKeyLayout(top);
        BuildKey(theme, top, "ArrowUp", "↑", string.Empty, VrKeyRole.ArrowUp, KeyWidth, KeyFill);

        var bottom = BuildRow(arrows, "ArrowsBottom", KeyHeight);
        AddKeyLayout(bottom);
        BuildKey(theme, bottom, "ArrowLeft", "←", string.Empty, VrKeyRole.ArrowLeft, KeyWidth, KeyFill);
        BuildKey(theme, bottom, "ArrowDown", "↓", string.Empty, VrKeyRole.ArrowDown, KeyWidth, KeyFill);
        BuildKey(theme, bottom, "ArrowRight", "→", string.Empty, VrKeyRole.ArrowRight, KeyWidth, KeyFill);
    }

    private static Text BuildPreviewStrip(UITheme theme, Slot content)
    {
        var strip = BuildRow(content, "Preview", PreviewHeight);

        var backing = strip.AttachComponent<BorderedImage>();
        backing.Tint.Value = InspectorUI.RowColor;
        backing.BorderTint.Value = KeyBorder;
        ApplyRounded(theme, backing);

        var labelSlot = strip.AddSlot("Text");
        var labelRect = labelSlot.AttachComponent<RectTransform>();
        labelRect.AnchorMin.Value = float2.Zero;
        labelRect.AnchorMax.Value = float2.One;
        labelRect.OffsetMin.Value = new float2(LabelInset, 0f);
        labelRect.OffsetMax.Value = new float2(-LabelInset, 0f);

        var text = labelSlot.AttachComponent<Text>();
        text.Content.Value = string.Empty;
        text.Size.Value = PreviewSize;
        text.Color.Value = InspectorUI.TextColor;
        text.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        text.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        ApplyFont(theme, text);
        return text;
    }

    private static void BuildGlyphRow(UITheme theme, Slot content, int index)
    {
        var row = BuildRow(content, "Row" + (index + 1), KeyHeight);
        AddKeyLayout(row);

        string glyphs = GlyphRows[index];
        string shifted = ShiftGlyphRows[index];
        for (int i = 0; i < glyphs.Length; i++)
        {
            string glyph = glyphs[i].ToString();
            string shiftGlyph = i < shifted.Length ? shifted[i].ToString() : glyph;
            BuildKey(theme, row, glyph, glyph, shiftGlyph, VrKeyRole.Character, KeyWidth, KeyFill);
        }
    }

    private static void BuildModifierRow(UITheme theme, Slot content)
    {
        var row = BuildRow(content, "Modifiers", KeyHeight);
        AddKeyLayout(row);

        Face(BuildKey(theme, row, "Shift", "Shift", string.Empty, VrKeyRole.Shift, ShiftKeyWidth, KeyFill),
            "Keyboard.Key.Shift".AsLocale("Shift"));
        Face(BuildKey(theme, row, "Tab", "Tab", string.Empty, VrKeyRole.Tab, TabKeyWidth, KeyFill),
            "Keyboard.Key.Tab".AsLocale("Tab"));
        Face(BuildKey(theme, row, "Copy", "Copy", string.Empty, VrKeyRole.Copy, CopyKeyWidth, KeyFill),
            "Keyboard.Key.Copy".AsLocale("Copy"));
        Face(BuildKey(theme, row, "Space", "Space", string.Empty, VrKeyRole.Space, SpaceKeyWidth, KeyFill),
            "Keyboard.Key.Space".AsLocale("Space"));
        Face(BuildKey(theme, row, "Paste", "Paste", string.Empty, VrKeyRole.Paste, PasteKeyWidth, KeyFill),
            "Keyboard.Key.Paste".AsLocale("Paste"));
        Face(BuildKey(theme, row, "Backspace", "Back", string.Empty, VrKeyRole.Backspace, BackspaceKeyWidth, KeyFill),
            "Keyboard.Key.Back".AsLocale("Back"));
        Face(BuildKey(theme, row, "Enter", "Enter", string.Empty, VrKeyRole.Enter, EnterKeyWidth, InspectorUI.AccentColor),
            "Keyboard.Key.Enter".AsLocale("Enter"));
        Face(BuildKey(theme, row, "Escape", "Esc", string.Empty, VrKeyRole.Escape, EscapeKeyWidth, KeyFill),
            "Keyboard.Key.Escape".AsLocale("Esc"));
        Face(BuildKey(theme, row, "Close", "Close", string.Empty, VrKeyRole.Close, CloseKeyWidth, InspectorUI.DangerColor),
            "Keyboard.Key.Close".AsLocale("Close"));
    }

    // special keys only, a special glyph never types so the face can follow the reader's language
    private static void Face(VrKey key, in LocaleText label) => LocaleTextRegistry.Bind(key.Label.Target, in label);

    private static Slot BuildRow(Slot content, string name, float height)
    {
        var row = content.AddSlot(name);
        row.AttachComponent<RectTransform>();
        var element = row.AttachComponent<LayoutElement>();
        element.MinHeight.Value = height;
        element.PreferredHeight.Value = height;
        element.FlexibleHeight.Value = 0f;
        element.FlexibleWidth.Value = 1f;
        // own chunk per row, a shift flip rewrites four rows of labels and the preview changes every keystroke so
        // each re-meshes one strip not the whole panel
        row.AttachComponent<GraphicChunkRoot>();
        return row;
    }

    private static void AddKeyLayout(Slot row)
    {
        var layout = row.AttachComponent<HorizontalLayout>();
        layout.Spacing.Value = KeyGap;
        layout.ForceExpandWidth.Value = false;
        layout.ForceExpandHeight.Value = true;
        layout.MainAlignment.Value = MainAxisAlignment.Center;
    }

    private static VrKey BuildKey(UITheme theme, Slot row, string name, string glyph, string shiftGlyph, VrKeyRole role,
        float width, color fill)
    {
        var slot = row.AddSlot(name);
        slot.AttachComponent<RectTransform>();
        var element = slot.AttachComponent<LayoutElement>();
        element.MinWidth.Value = width;
        element.PreferredWidth.Value = width;
        element.FlexibleWidth.Value = 0f;
        element.MinHeight.Value = KeyHeight;
        element.PreferredHeight.Value = KeyHeight;
        element.FlexibleHeight.Value = 0f;

        var backing = slot.AttachComponent<BorderedImage>();
        backing.Tint.Value = fill;
        backing.BorderTint.Value = KeyBorder;
        ApplyRounded(theme, backing);

        var button = slot.AttachComponent<Button>();
        // Button.OnAttach only adopts a plain Image and rounded keys are BorderedImage so point the hover/press
        // driver
        // at the tint by hand or keys never fucking light up
        button.SetupBackgroundColor(backing.Tint);
        // covers the narrower gap between keys too, the right-hand key takes the shared sliver
        button.HitOutset.Value = RowSpacing * 0.5f;

        var key = slot.AttachComponent<VrKey>();
        key.Glyph.Value = glyph;
        key.ShiftGlyph.Value = shiftGlyph;
        key.Role.Value = role;
        button.KeepPressUntilRelease.Value = key.Repeats;
        button.SetAction(key.OnPressed);

        key.Label.Target = BuildKeyFace(theme, slot, "Label", glyph, LabelSize, InspectorUI.TextColor,
            TextHorizontalAlignment.Center, TextVerticalAlignment.Middle, float2.Zero, float2.One,
            float2.Zero, float2.Zero);

        if (key.HasDualFace)
        {
            key.AltLabel.Target = BuildKeyFace(theme, slot, "AltLabel", key.ActiveGlyph(true), LabelSize * AltLabelScale,
                InspectorUI.MutedColor, TextHorizontalAlignment.Right, TextVerticalAlignment.Top,
                new float2(0.45f, 0.45f), float2.One, float2.Zero, new float2(-4f, -2f));
        }
        return key;
    }

    private static Text BuildKeyFace(UITheme theme, Slot keySlot, string name, string content, float size, color tint,
        TextHorizontalAlignment horizontal, TextVerticalAlignment vertical,
        float2 anchorMin, float2 anchorMax, float2 offsetMin, float2 offsetMax)
    {
        var faceSlot = keySlot.AddSlot(name);
        var faceRect = faceSlot.AttachComponent<RectTransform>();
        faceRect.AnchorMin.Value = anchorMin;
        faceRect.AnchorMax.Value = anchorMax;
        faceRect.OffsetMin.Value = offsetMin;
        faceRect.OffsetMax.Value = offsetMax;

        var text = faceSlot.AttachComponent<Text>();
        text.Content.Value = content;
        text.Size.Value = size;
        text.Color.Value = tint;
        text.HorizontalAlignment.Value = horizontal;
        text.VerticalAlignment.Value = vertical;
        ApplyFont(theme, text);
        return text;
    }

    private static void ApplyRounded(UITheme theme, BorderedImage image)
    {
        image.Texture.Target = theme.RoundedSprite;
        image.NineSlice.Value = true;
        image.Borders.Value = new float4(CornerRadius, CornerRadius, CornerRadius, CornerRadius);
    }

    private static void ApplyFont(UITheme theme, Text text)
    {
        var font = theme.ThemeFont;
        if (font != null)
            text.Font.Target = font;
    }
}
