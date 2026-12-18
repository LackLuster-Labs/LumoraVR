// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Helio.UI;
using Lumora.Core;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Math;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Components.UI;
using Lumora.Core.Localization;

namespace Lumora.Core.Components;

public static class InspectorUI
{
    // metres per canvas unit for the inspector and every panel it opens
    // 0.0005 puts body text at 7.5 mm, unreadable past arms length on desktop
    // neighbour offsets are canvas units times this so the layout scales with it -xlinka
    public const float PanelScale = 0.00065f;
    public static readonly color TextColor = DashTheme.Text;
    public static readonly color MutedColor = new color(0.78f, 0.77f, 0.85f, 1f);
    // a member row's name
    public static readonly color LabelColor = DashTheme.Text;
    // slot's own persistence flag is off
    public static readonly color NonPersistentColor = new color(0.95f, 0.58f, 0.20f, 1f);
    // non-persistent only through an ancestor
    public static readonly color NonPersistentInheritedColor = new color(0.78f, 0.56f, 0.34f, 1f);
    public static readonly color DrivenColor = new color(0.85f, 0.45f, 0.9f, 1f);
    // linked but not driving, a hook/link holds the field without writing it
    public static readonly color LinkedColor = new color(0.38f, 0.78f, 0.85f, 1f);
    public static readonly color BrokenColor = new color(0.50f, 0.50f, 0.52f, 1f);
    // section headers and dividers
    public static readonly color CyanColor = new color(0.35f, 0.75f, 0.90f, 1f);
    public static readonly color RowColor = DashTheme.Field;
    public static readonly color HeaderColor = DashTheme.Surface;
    // near-black backing for the hierarchy and detail panes
    public static readonly color PaneColor = new color(DashTheme.Panel.r, DashTheme.Panel.g, DashTheme.Panel.b, 0.75f);
    public static readonly color AccentColor = DashTheme.Accent;
    // row backing for the selected hierarchy entry
    public static readonly color SelectionColor = new color(0.45f, 0.38f, 0.80f, 0.60f);
    public static readonly color DangerColor = new color(0.70f, 0.24f, 0.28f, 1f);
    public static readonly color AxisXColor = new color(0.90f, 0.30f, 0.32f, 1f);
    public static readonly color AxisYColor = new color(0.36f, 0.80f, 0.42f, 1f);
    public static readonly color AxisZColor = new color(0.35f, 0.55f, 0.95f, 1f);
    public const float RowHeight = 34f;
    public const float FontSize = 17f;

    public const float ChipWidth = 14f;
    public const float ActionsWidth = 20f;
    public const float LabelMinWidth = 150f;
    public const float LabelWidth = 190f;
    public const float ColumnSpacing = 4f;

    public static string MemberDisplayName(ISyncMember member)
    {
        if (member is SyncElement element)
        {
            IWorldElement? node = element.Parent;
            while (node is SyncElement parentElement)
                node = parentElement.Parent;
            if (node is ICustomMemberNameSource source && source.GetMemberName(member) is { Length: > 0 } custom)
                return custom;

            if (element.Parent is ISyncList list && element.Parent is ISyncMember listMember)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    if (ReferenceEquals(list.GetElement(i), member))
                        return $"{listMember.Name}[{i}]";
                }
            }
        }
        return string.IsNullOrEmpty(member.Name) ? member.GetType().Name : member.Name!;
    }

    public static color FieldStateColor(IWorldElement? member, color? normal = null)
    {
        // broken = the MEMBER ITSELF is gone. a kind with no link machinery like delegate or bag is normal not broken
        if (member == null || member.IsDestroyed)
            return BrokenColor;
        if (member is not ILinkable linkable)
            return normal ?? TextColor;
        if (linkable.IsDriven)
            return DrivenColor;
        if (linkable.IsLinked)
            return LinkedColor;
        return normal ?? TextColor;
    }

    // Helio buttons drive Image.Tint from a StateTint so a direct write just gets reverted, retune the driver
    // instead
    // a plain image has no driver and takes the write -xlinka
    public static void ApplyStateTint(IField<color>? widgetTint, in color value)
    {
        if (widgetTint == null || widgetTint.IsDestroyed)
            return;

        // the color field's parent is the graphic, its slot carries any StateTint bound to it
        // every Helio Button adds one on its own backing in OnAttach, a checkbox keeps it one slot up on itself
        var slot = ((widgetTint as SyncElement)?.Parent as Component)?.Slot;
        for (int up = 0; slot != null && up < 2; up++, slot = slot.Parent)
        {
            foreach (var driver in slot.GetComponents<StateTint>())
            {
                if (!ReferenceEquals(driver.Target.Target, widgetTint))
                    continue;
                driver.SetColors(value);
                return;
            }
        }
        widgetTint.Value = value;
    }

    // text with no font renders fuck all and throws no error, so you get a blank inspector and no clue why
    public static Lumora.Core.Components.UI.UITheme? ApplyTheme(UIBuilder ui, Slot context)
    {
        ui.FontSize(FontSize).CornerRadius(DashTheme.RadiusControl);
        var theme = context.GetComponentInParent<Lumora.Core.Components.UI.UITheme>();
        if (theme != null)
        {
            if (theme.ThemeFont != null)
                ui.Font(theme.ThemeFont);
            ui.TextColor(theme.TextPrimary.Value);
            ui.BackgroundColor(theme.ButtonFill.Value);
            ui.RoundedSprite(null);
        }
        return theme;
    }

    public static TextInput CreateTextInput(UIBuilder ui, string name = "Input",
        TextHorizontalAlignment alignment = TextHorizontalAlignment.Left)
    {
        var slot = ui.Next(name);
        ui.DescendInto(slot);
        var image = slot.AttachComponent<Image>();
        image.Tint.Value = RowColor;
        image.CornerRadius.Value = DashTheme.RadiusControl;
        var input = slot.AttachComponent<TextInput>();

        var textSlot = slot.AddSlot("Text");
        FillParent(textSlot.AttachComponent<RectTransform>());
        textSlot.GetComponent<RectTransform>()!.OffsetMin.Value = new float2(8f, 2f);
        textSlot.GetComponent<RectTransform>()!.OffsetMax.Value = new float2(-8f, -2f);
        var text = textSlot.AttachComponent<Text>();
        text.Size.Value = FontSize;
        text.Color.Value = TextColor;
        text.HorizontalAlignment.Value = alignment;
        text.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        text.WordWrap.Value = false;
        text.ClipToRect.Value = true;
        text.KeepCaretVisible.Value = true;
        var theme = slot.GetComponentInParent<Lumora.Core.Components.UI.UITheme>();
        if (theme?.ThemeFont != null)
            text.Font.Target = theme.ThemeFont;

        ui.Ascend();
        return input;
    }

    // returns the header ROW. the label takes the flexible width so anything appended lands hard right -xlinka
    public static Slot SectionHeader(Slot parent, string label, Slot themeContext)
    {
        var row = FixedRow(parent, "Section", RowHeight, out var ui, themeContext);
        ui.PushStyle();
        ui.FlexibleWidth(1f);
        var text = ui.Text(label, FontSize - 1f, CyanColor);
        FillParent(text.RectTransform!);
        text.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        text.VerticalAlignment.Value = TextVerticalAlignment.Bottom;
        ui.PopStyle();

        var divider = parent.AddSlot("Divider");
        divider.AttachComponent<RectTransform>();
        var dividerLE = divider.AttachComponent<Helio.UI.Layout.LayoutElement>();
        dividerLE.MinHeight.Value = 4f;
        dividerLE.PreferredHeight.Value = 4f;
        var rule = divider.AttachComponent<Image>();
        rule.Tint.Value = new color(CyanColor.r, CyanColor.g, CyanColor.b, 0.85f);
        return row;
    }

    public static Slot SectionHeader(Slot parent, in LocaleText label, Slot themeContext)
    {
        var row = SectionHeader(parent, string.Empty, themeContext);
        LocaleTextRegistry.Bind(row.GetComponentInChildren<Text>(), in label);
        return row;
    }

    // dark checker with the thumb over it, 2 in from the frame. the default checker is bright blue and pink and
    // drowns every texture so the colours are set here
    public static RawImage TextureWell(Slot frame)
    {
        var checker = frame.AttachComponent<Lumora.Core.Assets.CheckerTextureProvider>();
        checker.ColorA.Value = new color(0.20f, 0.20f, 0.24f, 1f);
        checker.ColorB.Value = new color(0.12f, 0.12f, 0.15f, 1f);
        checker.CellSize.Value = 8;
        Inset(frame.AddSlot("Checker")).AttachComponent<RawImage>().Texture.Target = checker;
        return Inset(frame.AddSlot("Thumb")).AttachComponent<RawImage>();
    }

    private static Slot Inset(Slot slot)
    {
        var rect = slot.AttachComponent<RectTransform>();
        rect.AnchorMin.Value = float2.Zero;
        rect.AnchorMax.Value = float2.One;
        rect.OffsetMin.Value = new float2(2f, 2f);
        rect.OffsetMax.Value = new float2(-2f, -2f);
        return slot;
    }

    // a bare RectTransform defaults to a 100x100 centered chunk
    public static void FillParent(RectTransform rect)
    {
        rect.AnchorMin.Value = float2.Zero;
        rect.AnchorMax.Value = float2.One;
        rect.OffsetMin.Value = float2.Zero;
        rect.OffsetMax.Value = float2.Zero;
    }

    public static Slot FixedRow(Slot parent, string name, float height, out UIBuilder rowUi, Slot themeContext)
    {
        var row = parent.AddSlot(name);
        row.AttachComponent<RectTransform>();
        var le = row.AttachComponent<Helio.UI.Layout.LayoutElement>();
        le.MinHeight.Value = height;
        le.PreferredHeight.Value = height;
        var layout = row.AttachComponent<Helio.UI.Layout.HorizontalLayout>();
        layout.Spacing.Value = 6f;
        layout.PaddingLeft.Value = 4f;
        layout.PaddingRight.Value = 4f;
        layout.StretchHeight.Value = true;
        layout.StretchWidth.Value = false;
        // graphics chunk per row so a hover tint or text change re-tessellates ONE ROW not the whole panel
        // busy panels turn into a bloody slideshow without it
        row.AttachComponent<DrawBatchRoot>();
        rowUi = new UIBuilder(row);
        ApplyTheme(rowUi, themeContext);
        return row;
    }

    // color coding = purple ref, blue field, green list, magenta driven, accent for a method
    // press pops the members reference card out when a pull source is wired, else its just a marker
    public static void MemberChip(UIBuilder ui, color tint, ReferenceGripSource? pullSource)
        => Chip(ui, tint, pullSource == null ? null : pullSource.OnPullPressed, pullSource?.GrabArea);

    // same chip on a method row, its card makes a Call Method in the node tool
    public static void MemberChip(UIBuilder ui, color tint, MethodProxySource pullSource)
        => Chip(ui, tint, pullSource.OnPullPressed, pullSource.GrabArea);

    // the grip draws as a slim pill in the middle of the chip's width, the whole width still takes the press
    private static void Chip(UIBuilder ui, color tint, Action<Button, UIInteractionContext>? pull, SyncRef<Slot>? grabArea)
    {
        ui.PushStyle();
        ui.MinWidth(ChipWidth);
        ui.PreferredWidth(ChipWidth);
        ui.FlexibleWidth(0f);
        var slot = ui.Next("Chip");
        var pill = slot.AttachComponent<GripPill>();
        pill.Tint.Value = tint;
        if (pull != null)
        {
            var button = slot.AttachComponent<Button>();
            button.AddStateTint(pill.Tint, tint);
            button.SetAction(pull);
            if (grabArea != null)
                grabArea.Target = slot;
        }
        ui.PopStyle();
    }

    // reserves a member rows chip, actions button and label width, label filled if given, so the next thing lines up
    // with a member rows editor
    public static void MemberLead(UIBuilder ui, string? label = null)
    {
        if (label == null)
            Lead(ui, null);
        else
            Lead(ui, LocaleText.Plain(label));
    }

    public static void MemberLead(UIBuilder ui, in LocaleText label) => Lead(ui, label);

    private static void Lead(UIBuilder ui, LocaleText? label)
    {
        Gap(ui, ChipWidth);
        Gap(ui, ActionsWidth);
        ui.PushStyle();
        ui.MinWidth(LabelMinWidth);
        ui.PreferredWidth(LabelWidth);
        ui.FlexibleWidth(0f);
        if (label is not { } words)
        {
            ui.Empty("Label");
        }
        else
        {
            var text = ui.Text(in words, FontSize, InspectorLook.Soft);
            FillParent(text.RectTransform!);
            text.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
            text.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        }
        ui.PopStyle();
    }

    private static void Gap(UIBuilder ui, float width)
    {
        ui.PushStyle();
        ui.MinWidth(width);
        ui.PreferredWidth(width);
        ui.FlexibleWidth(0f);
        ui.Empty("Gap");
        ui.PopStyle();
    }

    // splits a row's editor width like a vector's fields, nest out when done
    public static void Columns(UIBuilder ui, string name)
    {
        ui.PushStyle();
        ui.FlexibleWidth(1f);
        var columns = ui.Next(name);
        var layout = columns.AttachComponent<Helio.UI.Layout.HorizontalLayout>();
        layout.Spacing.Value = ColumnSpacing;
        layout.StretchHeight.Value = true;
        ui.DescendInto(columns);
        ui.PopStyle();
    }

    // a table line as the label, each machine reads its own language
    public static Button RelayButton(UIBuilder ui, Component handler, string argument, in LocaleText label, float width)
    {
        var button = RelayButton(ui, handler, argument, string.Empty, width);
        LocaleTextRegistry.Bind(button.Slot.GetComponentInChildren<Text>(), in label);
        return button;
    }

    // synced argument routed to an IInspectorActionHandler, never closures
    public static Button RelayButton(UIBuilder ui, Component handler, string argument, string label, float width)
    {
        ui.PushStyle();
        if (width > 0f)
        {
            ui.MinWidth(width);
            ui.PreferredWidth(width);
            ui.FlexibleWidth(0f);
        }
        else
        {
            ui.FlexibleWidth(1f);
        }
        var button = ui.Button(label, null!);
        var relay = button.Slot.AttachComponent<InspectorButtonRelay>();
        relay.Argument.Value = argument;
        relay.Handler.Target = handler;
        button.SetAction(relay.OnPressed);
        var text = button.Slot.GetComponentInChildren<Text>();
        if (text != null)
            FillParent(text.RectTransform!);
        ui.PopStyle();
        return button;
    }
}
