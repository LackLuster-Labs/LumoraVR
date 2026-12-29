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
    public const float PanelWidth = 976f;
    public const float PanelHeight = 410f;
    public const float PanelScale = 0.00075f;
    private const float Padding = 14f;
    private const float KeyGap = 6f;
    private const float KeyHeight = 46f;
    private const float SideWidth = 154f;
    private const float MainWidth = PanelWidth - Padding * 2f - SideWidth - 14f;
    // every row is 15 units wide so the columns stagger like a real board -xlinka
    private const float Unit = (MainWidth - KeyGap * 14f) / 15f;
    private const float SideKeyHeight = 34f;
    private const float SideGap = 4f;
    private const float LabelSize = 20f;
    private const float CornerRadius = 8f;

    public static readonly color KeyFill = DashTheme.Surface;

    private static readonly string[] GlyphRows =
    {
        "`1234567890-=",
        "qwertyuiop[]\\",
        "asdfghjkl;'",
        "zxcvbnm,./",
    };

    private static readonly string[] ShiftGlyphRows =
    {
        "~!@#$%^&*()_+",
        "QWERTYUIOP{}|",
        "ASDFGHJKL:\"",
        "ZXCVBNM<>?",
    };

    private static readonly string[] NumpadRows = { "789", "456", "123", "0.-", "+*/" };

    public static KeyboardDesign Build(Slot root)
    {
        var theme = root.GetOrAttachComponent<UITheme>();
        var dash = UserspaceDashboard.LocalInstance;
        if (dash != null && !dash.IsDestroyed && ReferenceEquals(dash.World, root.World) && dash.Font.Target != null)
            theme.Font.Target = dash.Font.Target;
        theme.PanelBackground.Value = DashTheme.Panel;
        theme.ButtonFill.Value = KeyFill;
        theme.Accent.Value = DashTheme.Accent;
        theme.CornerRadius.Value = CornerRadius;
        Size(root.GetOrAttachComponent<RectTransform>());
        root.GetOrAttachComponent<Canvas>();
        var grab = root.GetOrAttachComponent<Grabbable>();
        grab.AllowGrab.Value = true;
        grab.Scalable.Value = true;
        grab.Droppable.Value = false;
        grab.KeepMomentum.Value = false;
        SettingsUI.Panel(root, DashTheme.Panel, DashTheme.OutlineStrong, DashTheme.RadiusPanel);

        var header = SettingsUI.Child(root, "Toolbar", new float2(0f, 1f), float2.One,
            new float2(Padding, -48f), new float2(-Padding, -Padding));
        header.AttachComponent<DrawBatchRoot>();
        AddKeyLayout(header);
        var title = SettingsUI.Label(header, "Title", theme.ThemeFont, 18f, DashTheme.TextDim,
            TextHorizontalAlignment.Left, float2.Zero, float2.One, new float2(4f, 0f), float2.Zero);
        LocaleTextRegistry.Bind(title, "Keyboard.Title".AsLocale("Keyboard"));
        title.Slot.AttachComponent<LayoutElement>().FlexibleWidth.Value = 1f;
        Special(theme, header, VrKeyRole.Copy, 68f, "Keyboard.Key.Copy".AsLocale("Copy"), height: 34f);
        Special(theme, header, VrKeyRole.Paste, 68f, "Keyboard.Key.Paste".AsLocale("Paste"), height: 34f);
        Special(theme, header, VrKeyRole.Escape, 60f, "Keyboard.Key.Escape".AsLocale("Esc"), height: 34f);
        Special(theme, header, VrKeyRole.Close, 68f, "Keyboard.Key.Close".AsLocale("Close"), DashTheme.Negative, 34f);

        var preview = SettingsUI.Child(root, "Preview", new float2(0f, 1f), float2.One,
            new float2(Padding, -124f), new float2(-Padding, -56f));
        preview.AttachComponent<DrawBatchRoot>();
        SettingsUI.Panel(preview, DashTheme.Field, DashTheme.Outline, 10f);
        var text = SettingsUI.Label(preview, "Text", theme.ThemeFont, 21f, DashTheme.Text,
            TextHorizontalAlignment.Left, float2.Zero, float2.One, new float2(14f, 8f), new float2(-14f, -8f));
        text.WordWrap.Value = true;
        text.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        var design = root.GetOrAttachComponent<KeyboardDesign>();
        design.Preview.Target = text;

        var content = SettingsUI.Fill(root, "Content", Padding, Padding, Padding + SideWidth + 14f, 134f);
        var column = content.AttachComponent<VerticalLayout>();
        column.Spacing.Value = KeyGap;
        column.StretchWidth.Value = true;
        column.StretchHeight.Value = false;
        column.MainAlignment.Value = MainAxisAlignment.Center;
        for (int i = 0; i < GlyphRows.Length; i++)
            BuildGlyphRow(theme, content, i);
        var space = BuildRow(content, "Spacebar", KeyHeight);
        AddKeyLayout(space);
        Special(theme, space, VrKeyRole.Space, MainWidth, "Keyboard.Key.Space".AsLocale("Space"));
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

    private static void BuildGlyphRow(UITheme theme, Slot content, int index)
    {
        var row = BuildRow(content, "Row" + (index + 1), KeyHeight);
        AddKeyLayout(row);
        if (index == 1)
            Special(theme, row, VrKeyRole.Tab, Span(1.5f), "Keyboard.Key.Tab".AsLocale("Tab"));
        else if (index == 2)
            Special(theme, row, VrKeyRole.CapsLock, Span(1.75f), "Keyboard.Key.Caps".AsLocale("Caps"));
        else if (index == 3)
            Special(theme, row, VrKeyRole.Shift, Span(2.25f), "Keyboard.Key.Shift".AsLocale("Shift"));
        string glyphs = GlyphRows[index];
        string shifted = ShiftGlyphRows[index];
        for (int i = 0; i < glyphs.Length; i++)
        {
            // backslash closes the q row at one and a half
            float width = index == 1 && i == glyphs.Length - 1 ? Span(1.5f) : Unit;
            BuildKey(theme, row, glyphs[i].ToString(), glyphs[i].ToString(), shifted[i].ToString(), VrKeyRole.Character, width, KeyFill);
        }
        if (index == 0)
            Special(theme, row, VrKeyRole.Backspace, Span(2f), "Keyboard.Key.Back".AsLocale("Back"));
        else if (index == 2)
            Special(theme, row, VrKeyRole.Enter, Span(2.25f), "Keyboard.Key.Enter".AsLocale("Enter"), DashTheme.Accent);
        else if (index == 3)
            Special(theme, row, VrKeyRole.Shift, Span(2.75f), "Keyboard.Key.Shift".AsLocale("Shift"));
    }

    // a key n units wide also covers the n-1 gaps under it
    private static float Span(float units) => Unit * units + KeyGap * (units - 1f);

    private static void BuildSideColumn(UITheme theme, Slot root)
    {
        var side = SettingsUI.Child(root, "SideColumn", new float2(1f, 0f), float2.One,
            new float2(-(Padding + SideWidth), Padding), new float2(-Padding, -134f));
        var column = side.AttachComponent<VerticalLayout>();
        column.Spacing.Value = SideGap;
        column.StretchWidth.Value = true;
        column.StretchHeight.Value = false;
        column.MainAlignment.Value = MainAxisAlignment.Center;
        float width = (SideWidth - SideGap * 2f) / 3f;
        for (int i = 0; i < NumpadRows.Length; i++)
        {
            var row = BuildRow(side, "Numpad" + (i + 1), SideKeyHeight);
            AddKeyLayout(row, SideGap);
            foreach (char c in NumpadRows[i])
                BuildKey(theme, row, "Num" + c, c.ToString(), c.ToString(), VrKeyRole.Character, width, KeyFill, SideKeyHeight);
        }
        var top = BuildRow(side, "ArrowsTop", SideKeyHeight);
        AddKeyLayout(top, SideGap);
        BuildKey(theme, top, "ArrowUp", "\u2191", string.Empty, VrKeyRole.ArrowUp, width, KeyFill, SideKeyHeight);
        var bottom = BuildRow(side, "ArrowsBottom", SideKeyHeight);
        AddKeyLayout(bottom, SideGap);
        BuildKey(theme, bottom, "ArrowLeft", "\u2190", string.Empty, VrKeyRole.ArrowLeft, width, KeyFill, SideKeyHeight);
        BuildKey(theme, bottom, "ArrowDown", "\u2193", string.Empty, VrKeyRole.ArrowDown, width, KeyFill, SideKeyHeight);
        BuildKey(theme, bottom, "ArrowRight", "\u2192", string.Empty, VrKeyRole.ArrowRight, width, KeyFill, SideKeyHeight);
    }

    private static void Special(UITheme theme, Slot row, VrKeyRole role, float width, in LocaleText label, color? fill = null, float height = KeyHeight)
    {
        var key = BuildKey(theme, row, role.ToString(), label.Fallback ?? role.ToString(), string.Empty, role, width, fill ?? KeyFill, height);
        LocaleTextRegistry.Bind(key.Label.Target, in label);
    }

    private static Slot BuildRow(Slot content, string name, float height)
    {
        var row = content.AddSlot(name);
        row.AttachComponent<RectTransform>();
        var element = row.AttachComponent<LayoutElement>();
        element.MinHeight.Value = height;
        element.PreferredHeight.Value = height;
        element.FlexibleHeight.Value = 0f;
        element.FlexibleWidth.Value = 1f;
        row.AttachComponent<DrawBatchRoot>();
        return row;
    }

    private static void AddKeyLayout(Slot row, float gap = KeyGap)
    {
        var layout = row.AttachComponent<HorizontalLayout>();
        layout.Spacing.Value = gap;
        layout.StretchWidth.Value = false;
        layout.StretchHeight.Value = true;
        layout.MainAlignment.Value = MainAxisAlignment.Center;
    }

    private static VrKey BuildKey(UITheme theme, Slot row, string name, string glyph, string shiftGlyph, VrKeyRole role,
        float width, color fill, float height = KeyHeight)
    {
        var slot = row.AddSlot(name);
        slot.AttachComponent<RectTransform>();
        var element = slot.AttachComponent<LayoutElement>();
        element.MinWidth.Value = width;
        element.PreferredWidth.Value = width;
        element.FlexibleWidth.Value = 0f;
        element.MinHeight.Value = height;
        element.PreferredHeight.Value = height;
        element.FlexibleHeight.Value = 0f;
        var backing = SettingsUI.Panel(slot, fill, DashTheme.OutlineStrong, CornerRadius);
        var button = slot.AttachComponent<Button>();
        button.ApplyBackground(backing.Color);
        button.HitOutset.Value = 2f;
        if (slot.GetComponent<StateTint>() is { } paint)
        {
            paint.HoverColor.Value = color.Lerp(fill, DashTheme.Text, 0.12f);
            paint.PushedColor.Value = color.Lerp(fill, DashTheme.Accent, 0.4f);
        }
        var key = slot.AttachComponent<VrKey>();
        key.Glyph.Value = glyph;
        key.ShiftGlyph.Value = shiftGlyph;
        key.Role.Value = role;
        button.KeepPressUntilRelease.Value = key.Repeats;
        button.SetAction(key.OnPressed);
        var label = SettingsUI.FillLabel(slot, "Label", theme.ThemeFont, glyph.Length > 2 ? 15f : LabelSize, DashTheme.Text);
        label.Content.Value = glyph;
        label.HitTarget.Value = false;
        key.Label.Target = label;
        if (key.HasDualFace)
        {
            var alt = SettingsUI.Label(slot, "AltLabel", theme.ThemeFont, 11f, DashTheme.TextDim,
                TextHorizontalAlignment.Right, new float2(0.5f, 0.5f), float2.One, float2.Zero, new float2(-5f, -3f));
            alt.VerticalAlignment.Value = TextVerticalAlignment.Top;
            alt.HitTarget.Value = false;
            alt.Content.Value = key.ActiveGlyph(true);
            key.AltLabel.Target = alt;
        }
        return key;
    }
}
