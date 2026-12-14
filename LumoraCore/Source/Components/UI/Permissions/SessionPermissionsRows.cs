// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Networking.Session;

namespace Lumora.Core.Components.UI;

// Bind role columns from panel state so mode changes need no item rebuild.
internal enum PermMatrixKind
{
    Header,
    Capability,
    MinScale,
    MaxScale,
    Feature,
    Voice,
    Tools,
}

internal sealed class PermMatrixItem : ListingItem
{
    public PermMatrixKind Row;
    public DataModelPermissionDomain Domain;
    public DataModelPermissionFeature Feature;

    public bool ShowReset;

    public PermMatrixItem(string key, PermMatrixKind row, LocaleText label) : base(key)
    {
        Row = row;
        LabelText = label;
        Kind = SessionPermissionsPanel.KindMatrix;
    }
}

internal sealed class PermChoiceItem : ListingChoice
{
    public Func<bool>? Dimmed;

    public PermChoiceItem(string key, LocaleText label) : base(key, label) { }
}

// absolute columns anchored off the row edges, no layout controller, the virtual list owns the row rect and a
// controller would fight the free anchors
internal static class PermMetrics
{
    public const float NoteHeight = 26f;
    public const float UserRowHeight = 48f;
    public const float HeaderRowHeight = 24f;
    public const float CapRowHeight = 52f;
    public const float ScaleRowHeight = 44f;

    public const float LabelWidth = 190f;
    public const float CellGap = 8f;
    public const float CapInset = 7f;
    public const float ScaleInset = 8f;

    public const float CapNoteHeight = 13f;
    public const float ResetBand = 24f;
    public const float ResetWidth = 164f;
    public const float ResetHeight = 18f;

    // user row left to right, then the control block measured from the right edge
    public const float NameWidth = 210f;
    public const float YouLeft = 232f;
    public const float YouWidth = 40f;
    public const float HostLeft = 278f;
    public const float HostWidth = 48f;
    public const float DotSize = 8f;

    public const float BanRight = 14f;
    public const float BanWidth = 86f;
    public const float KickRight = 108f;
    public const float KickWidth = 62f;
    public const float StripRight = 182f;
    public const float StripWidth = 300f;
    // group marker hugs the left of the role strip so it reads as a note on the role, not another control
    public const float GroupMarkRight = StripRight + StripWidth + 10f;
    public const float GroupMarkWidth = 58f;
    public const float ControlBand = 28f;
    public const float TagBand = 20f;

    public static float CellsLeft => SettingsMetrics.RowInset + LabelWidth + CellGap;
}

internal sealed class PermNoteTemplate : ListingRowTemplate
{
    // pad above and below the lines, a single line comes out at NoteHeight
    private const float NotePad = (PermMetrics.NoteHeight - SettingsMetrics.HintHeight) * 0.5f;

    private readonly SettingsFonts _fonts;

    public PermNoteTemplate(SettingsFonts fonts) => _fonts = fonts;

    public SettingsRowFit? Fit { get; init; }

    public override float Height => PermMetrics.NoteHeight;
    public override bool UsesRowBackground => false;
    public override void ConfigureRow(Slot row, ListingStyle style) { }

    private static float TextWidth(SettingsRowFit fit) => fit.Width - SettingsMetrics.RowInset * 2f;

    private static float HeightOf(SettingsRowFit fit, int lines)
        => lines <= 1 ? PermMetrics.NoteHeight : lines * fit.LineHeight + NotePad * 2f;

    public override float HeightFor(ListingItem item)
    {
        if (Fit == null)
            return Height;
        int lines = Fit.MeasureLines(_fonts.Body, item.Label, DashTheme.FontSmall, TextWidth(Fit));
        return HeightOf(Fit, lines);
    }

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row)
    {
        var text = SettingsUI.Label(row, "Note", _fonts.Body, DashTheme.FontSmall, DashTheme.TextMuted,
            TextHorizontalAlignment.Left, float2.Zero, float2.One,
            new float2(SettingsMetrics.RowInset, 0f), new float2(-SettingsMetrics.RowInset, 0f),
            shrinkToFit: Fit == null);
        text.WordWrap.Value = Fit != null;
        text.Ellipsis.Value = Fit == null;
        return new NoteRow { Text = text, Fit = Fit };
    }

    private sealed class NoteRow : ListingRow
    {
        public required Text Text;
        public SettingsRowFit? Fit;

        private string? _measured;
        private float _measuredWidth;

        public override void Bind(ListingItem item)
        {
            string label = item.Label;
            ListingStyle.SetText(Text, label);
            if (Fit is not { Measured: true })
                return;
            float width = TextWidth(Fit);
            if (_measuredWidth == width && string.Equals(_measured, label, StringComparison.Ordinal))
                return;
            int lines = Fit.MeasureLines(Text.Font.Target, label, DashTheme.FontSmall, width);
            _measured = Text.Font.Target?.Asset is { IsValid: true } ? label : null;
            _measuredWidth = width;
            var rect = SettingsUI.Rect(Slot);
            float placed = rect.OffsetMax.Value.y - rect.OffsetMin.Value.y;
            if (MathF.Abs(placed - HeightOf(Fit, lines)) > 0.5f)
                Fit.MarkStale();
        }

        public override void Unbind() => _measured = null;
    }
}

// relay gets ROW + column index at build, reads the item off the row on fire, rows are pooled, rebind on scroll -xlinka
internal sealed class PermSegments
{
    // stops short of the control column's right edge, full-width pills look like two slabs on a two-option row
    private const float StripSpan = 0.74f;

    private readonly Slot _strip;
    private readonly SettingsFonts _fonts;
    private readonly SessionPermissionRelay _relay;
    private readonly ListingRow _row;
    private readonly Action<Button, UIInteractionContext> _action;
    private readonly List<SettingsChip> _chips = new();

    public PermSegments(Slot strip, SettingsFonts fonts, SessionPermissionRelay relay, ListingRow row,
        Action<Button, UIInteractionContext> action)
    {
        _strip = strip;
        _fonts = fonts;
        _relay = relay;
        _row = row;
        _action = action;
    }

    public static Slot Strip(Slot control)
        => SettingsUI.Child(control, "Segments", new float2(0f, 0.5f), new float2(StripSpan, 0.5f),
            new float2(0f, -PermMetrics.ControlBand * 0.5f), new float2(0f, PermMetrics.ControlBand * 0.5f));

    public static Slot Band(Slot row, string name, float right, float width)
        => SettingsUI.Child(row, name, new float2(1f, 0.5f), new float2(1f, 0.5f),
            new float2(-(right + width), -PermMetrics.ControlBand * 0.5f),
            new float2(-right, PermMetrics.ControlBand * 0.5f));

    // built on demand, never destroyed, only hidden. recycled rows hit items with different option counts
    // churning slots every scroll step is what this list exists to avoid
    public void Grow(int count)
    {
        while (_chips.Count < count)
        {
            int index = _chips.Count;
            var host = SettingsUI.Child(_strip, "Segment", float2.Zero, float2.One, float2.Zero, float2.Zero);
            var chip = SettingsChip.Build(host, _fonts.Medium, DashTheme.FontSmall, DashTheme.RadiusControl);
            host.ActiveSelf.Value = false;
            _relay.Register(chip.Button, _row, index);
            chip.Button.SetAction(_action);
            _chips.Add(chip);
        }
    }

    // with a fit it uses the settings strip line grid, options that dont fit at a readable width wrap
    public void Layout(SettingsRowFit? fit, int count)
    {
        if (fit == null)
            Layout(count);
        else
            SettingsSegments.Arrange(SettingsUI.Rect(_strip), _chips, fit, count, StripSpan);
    }

    public static float BlockHeight(SettingsRowFit? fit, int count) => SettingsSegments.BlockHeight(fit, count, StripSpan);

    // fractional anchors so any option count fills the band, a fixed pill width overflows or leaves a gap that varies with count
    public void Layout(int count)
    {
        for (int i = 0; i < _chips.Count; i++)
        {
            bool used = i < count;
            ListingStyle.SetActive(_chips[i].Slot, used);
            if (!used)
                continue;
            var rect = SettingsUI.Rect(_chips[i].Slot);
            SettingsUI.SetAnchors(rect, new float2(i / (float)count, 0f), new float2((i + 1) / (float)count, 1f));
            SettingsUI.SetOffsets(rect, float2.Zero, new float2(-SettingsMetrics.SegmentGap, 0f));
        }
    }

    public void Paint(int index, string label, bool active, bool interactable, bool dimmed = false)
    {
        if (index < 0 || index >= _chips.Count)
            return;
        var chip = _chips[index];
        ListingStyle.SetText(chip.Text, label);
        if (!interactable)
        {
            var fill = active && !dimmed ? DashTheme.AccentSoft : DashTheme.Field;
            chip.SetPaint(fill, fill, DashTheme.Outline, active ? DashTheme.Text : DashTheme.TextMuted,
                active ? PermPaint.LitRing : DashTheme.OutlineWidth);
        }
        else if (active && dimmed)
        {
            chip.SetPaint(DashTheme.Surface, DashTheme.SurfaceHover, DashTheme.Outline, DashTheme.TextDim,
                PermPaint.LitRing);
        }
        else if (active)
        {
            chip.SetPaint(DashTheme.Accent, DashTheme.AccentHover, DashTheme.Accent, DashTheme.OnAccent);
        }
        else
        {
            chip.SetPaint(DashTheme.Surface, DashTheme.SurfaceHover, DashTheme.Outline, DashTheme.TextDim);
        }
        chip.SetInteractable(interactable);
    }
}

internal sealed class PermCell
{
    public readonly Slot Slot;
    public readonly RoundedPanel Panel;
    public readonly Text Title;
    public readonly Text Note;
    public readonly Button Button;

    private readonly RectTransform _titleRect;
    private color _fill = DashTheme.Surface;
    private color _hoverFill = DashTheme.SurfaceHover;
    private color _outline = DashTheme.Outline;
    private bool _hovered;

    private PermCell(Slot slot, RoundedPanel panel, Text title, Text note, Button button, RectTransform titleRect)
    {
        Slot = slot;
        Panel = panel;
        Title = title;
        Note = note;
        Button = button;
        _titleRect = titleRect;
    }

    public static PermCell Build(Slot host, SettingsFonts fonts)
    {
        // Panel before Button, Button.OnAttach nicks any bloody Image on its slot into a color driver
        // a driven tint cant be written from Bind. RoundedPanel isnt an Image
        var panel = SettingsUI.Panel(host, DashTheme.Surface, DashTheme.Outline, DashTheme.RadiusControl);
        var button = host.AttachComponent<Button>();
        var title = SettingsUI.FillLabel(host, "State", fonts.Medium, DashTheme.FontSmall, DashTheme.Text,
            TextHorizontalAlignment.Center, shrinkToFit: true);
        var note = SettingsUI.Label(host, "Effective", fonts.Body, DashTheme.FontLabel, DashTheme.TextMuted,
            TextHorizontalAlignment.Center, float2.Zero, new float2(1f, 0f), new float2(0f, 3f), new float2(0f, 15f));
        note.Slot.ActiveSelf.Value = false;

        var cell = new PermCell(host, panel, title, note, button, SettingsUI.Rect(title.Slot));
        button.HoverEntered += _ => cell.SetHovered(true);
        button.HoverExited += _ => cell.SetHovered(false);
        return cell;
    }

    public void SetPaint(in color fill, in color hoverFill, in color outline, in color textColor)
    {
        _fill = fill;
        _hoverFill = hoverFill;
        _outline = outline;
        ListingStyle.SetTextColor(Title, textColor);
        Repaint();
    }

    // title centres in the whole cell without a note, above the note with one, so capability and scale cells share a baseline
    public void SetNote(string value, in color noteColor)
    {
        bool has = value.Length > 0;
        ListingStyle.SetActive(Note.Slot, has);
        if (has)
        {
            ListingStyle.SetText(Note, value);
            ListingStyle.SetTextColor(Note, noteColor);
        }
        SettingsUI.SetOffsets(_titleRect, new float2(0f, has ? 12f : 0f), float2.Zero);
    }

    public void SetInteractable(bool value)
    {
        ListingStyle.SetInteractable(Button, value);
        if (!value && _hovered)
        {
            _hovered = false;
            Repaint();
        }
    }

    private void SetHovered(bool value)
    {
        if (_hovered == value)
            return;
        _hovered = value;
        Repaint();
    }

    private void Repaint()
        => SettingsUI.SetPaint(Panel, _hovered && Button.Interactable.Value ? _hoverFill : _fill, _outline);
}

// A CAPABILITY CELL: one switch -xlinka
internal sealed class PermSwitchCell
{
    public readonly Slot Slot;
    public readonly Button Button;

    private readonly ToggleSwitch _switch;
    private readonly Text _note;
    private readonly RectTransform _switchRect;

    private bool _allowed;
    private bool _solid;
    private bool _forced;
    private string _word = string.Empty;
    private bool _hovered;

    private PermSwitchCell(Slot slot, Button button, ToggleSwitch toggle, Text note, RectTransform switchRect)
    {
        Slot = slot;
        Button = button;
        _switch = toggle;
        _note = note;
        _switchRect = switchRect;
    }

    public static PermSwitchCell Build(Slot host, SettingsFonts fonts)
    {
        var button = host.AttachComponent<Button>();

        // centred on its own width so the switch stays mid-column at any column count, state word beside it
        float half = ToggleSwitch.Width * 0.5f;
        var group = SettingsUI.Child(host, "Switch", new float2(0.5f, 0f), new float2(0.5f, 1f),
            new float2(-half, 0f), new float2(half, 0f));
        var toggle = ToggleSwitch.Build(group, fonts.Medium);

        var note = SettingsUI.Label(host, "Note", fonts.Body, DashTheme.FontLabel, DashTheme.TextMuted,
            TextHorizontalAlignment.Center, float2.Zero, new float2(1f, 0f), float2.Zero,
            new float2(0f, PermMetrics.CapNoteHeight));
        note.Slot.ActiveSelf.Value = false;

        var cell = new PermSwitchCell(host, button, toggle, note, SettingsUI.Rect(group));
        button.HoverEntered += _ => cell.SetHovered(true);
        button.HoverExited += _ => cell.SetHovered(false);
        return cell;
    }

    // solid only when the stored choice matches allowed, a Grant the mode overruled shows the modes red
    public void Paint(string word, bool allowed, DataModelPermissionToggle state, bool forced, bool interactable,
        string note, in color noteColor)
    {
        bool hasNote = note.Length > 0;
        ListingStyle.SetActive(_note.Slot, hasNote);
        if (hasNote)
        {
            ListingStyle.SetText(_note, note);
            ListingStyle.SetTextColor(_note, noteColor);
        }
        // switch centres in the whole cell without a note, above the note with one
        float half = ToggleSwitch.Width * 0.5f;
        SettingsUI.SetOffsets(_switchRect, new float2(-half, hasNote ? PermMetrics.CapNoteHeight : 0f),
            new float2(half, 0f));

        _allowed = allowed;
        _solid = !forced
            && ((state == DataModelPermissionToggle.Grant && allowed)
                || (state == DataModelPermissionToggle.Deny && !allowed));
        _forced = forced;
        _word = word;

        bool live = interactable && !forced;
        ListingStyle.SetInteractable(Button, live);
        if (!live)
            _hovered = false;
        Repaint();
    }

    private void SetHovered(bool value)
    {
        if (_hovered == value)
            return;
        _hovered = value;
        Repaint();
    }

    private void Repaint()
        => _switch.SetVerdict(_allowed, _solid, _forced, _hovered && Button.Interactable.Value, _word);
}

// ONE SESSION USER
internal sealed class PermUserRowTemplate : ListingRowTemplate
{
    private const int MaxRoles = 6;
    private const float StackTop = 46f;
    private const float StackBottom = 10f;
    private const float StackGap = 12f;

    private readonly SettingsFonts _fonts;
    private readonly SessionPermissionsPanel _panel;
    private readonly SessionPermissionRelay _relay;

    public PermUserRowTemplate(SettingsFonts fonts, SessionPermissionsPanel panel, SessionPermissionRelay relay)
    {
        _fonts = fonts;
        _panel = panel;
        _relay = relay;
    }

    // null = every row keeps one line
    public SettingsRowFit? Fit { get; init; }

    public override float Height => PermMetrics.UserRowHeight;
    public override bool UsesRowBackground => false;
    public override void ConfigureRow(Slot row, ListingStyle style) { }

    public override float HeightFor(ListingItem item) => HeightOf(Stacks(Fit, _panel, item.Tag as User));

    private static float HeightOf(bool stacked)
        => stacked ? StackTop + PermMetrics.ControlBand + StackBottom : PermMetrics.UserRowHeight;

    // strip + Kick + Ban, from the strip's left edge to the row's right inset
    private static float ControlsWidth => PermMetrics.StripRight + PermMetrics.StripWidth - PermMetrics.BanRight;

    private static bool HasControls(SessionPermissionsPanel panel, User? user) => panel.HasControls(user);

    private static bool Stacks(SettingsRowFit? fit, SessionPermissionsPanel panel, User? user)
    {
        if (fit is not { Measured: true } || !HasControls(panel, user))
            return false;
        float right = panel.IsGroupActor(user)
            ? PermMetrics.GroupMarkRight + PermMetrics.GroupMarkWidth
            : PermMetrics.StripRight + PermMetrics.StripWidth;
        return fit.Width < SettingsMetrics.RowInset + PermMetrics.NameWidth + StackGap + right;
    }

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row)
    {
        var background = SettingsUI.Panel(row, DashTheme.Surface, DashTheme.Outline, DashTheme.RadiusControl);

        var nameColumn = SettingsUI.Column(row, "Name", SettingsMetrics.RowInset, PermMetrics.NameWidth);
        var name = SettingsUI.FillLabel(nameColumn, "Text", _fonts.Medium, DashTheme.FontBody, DashTheme.Text,
            TextHorizontalAlignment.Left, shrinkToFit: true);

        var you = BuildTag(row, "You", PermMetrics.YouLeft, PermMetrics.YouWidth, DashTheme.Accent);
        var hostTag = BuildTag(row, "Host", PermMetrics.HostLeft, PermMetrics.HostWidth, DashTheme.TextDim);

        var roleText = SettingsUI.Label(row, "Role", _fonts.Body, DashTheme.FontSmall, DashTheme.TextDim,
            TextHorizontalAlignment.Right, new float2(1f, 0f), new float2(1f, 1f),
            new float2(-(PermMetrics.StripRight + PermMetrics.StripWidth), 0f),
            new float2(-PermMetrics.StripRight, 0f), shrinkToFit: true);

        var groupMark = SettingsUI.Child(row, "GroupMark", new float2(1f, 0.5f), new float2(1f, 0.5f),
            new float2(-(PermMetrics.GroupMarkRight + PermMetrics.GroupMarkWidth), -PermMetrics.TagBand * 0.5f),
            new float2(-PermMetrics.GroupMarkRight, PermMetrics.TagBand * 0.5f));
        var groupDotSlot = SettingsUI.Child(groupMark, "Dot", new float2(0f, 0.5f), new float2(0f, 0.5f),
            new float2(0f, -PermMetrics.DotSize * 0.5f),
            new float2(PermMetrics.DotSize, PermMetrics.DotSize * 0.5f));
        var groupDot = SettingsUI.Panel(groupDotSlot, DashTheme.TextMuted, color.Transparent,
            PermMetrics.DotSize * 0.5f);
        var groupText = SettingsUI.Label(groupMark, "Text", _fonts.Body, DashTheme.FontSmall,
            DashTheme.TextMuted, TextHorizontalAlignment.Left, float2.Zero, float2.One,
            new float2(PermMetrics.DotSize + 6f, 0f), float2.Zero, shrinkToFit: true);
        groupMark.ActiveSelf.Value = false;

        var listingRow = new UserRow
        {
            Background = background,
            NameColumn = nameColumn,
            Name = name,
            NameLink = ProfileLink.On(name),
            You = you,
            HostTag = hostTag,
            RoleText = roleText,
            GroupMark = groupMark,
            GroupDot = groupDot,
            GroupText = groupText,
            Panel = _panel,
            Fit = Fit,
        };

        var strip = PermSegments.Band(row, "Roles", PermMetrics.StripRight, PermMetrics.StripWidth);
        listingRow.Strip = strip;
        listingRow.Roles = new PermSegments(strip, _fonts, _relay, listingRow, _relay.OnRolePillPressed);
        listingRow.Roles.Grow(MaxRoles);

        listingRow.Kick = BuildAction(row, listingRow, "Kick", PermMetrics.KickRight, PermMetrics.KickWidth,
            _relay.OnKickPressed);
        listingRow.Ban = BuildAction(row, listingRow, "Ban", PermMetrics.BanRight, PermMetrics.BanWidth,
            _relay.OnTempBanPressed);
        return listingRow;
    }

    private Tag BuildTag(Slot row, string name, float left, float width, in color tint)
    {
        var host = SettingsUI.Child(row, name, new float2(0f, 0.5f), new float2(0f, 0.5f),
            new float2(left, -PermMetrics.TagBand * 0.5f), new float2(left + width, PermMetrics.TagBand * 0.5f));
        SettingsUI.Panel(host, DashTheme.Field, DashTheme.Outline, DashTheme.RadiusChip);
        var text = SettingsUI.FillLabel(host, "Text", _fonts.Medium, DashTheme.FontLabel, tint);
        host.ActiveSelf.Value = false;
        return new Tag { Slot = host, Text = text };
    }

    private SettingsChip BuildAction(Slot row, ListingRow listingRow, string name, float right, float width,
        Action<Button, UIInteractionContext> action)
    {
        var host = PermSegments.Band(row, name, right, width);
        var chip = SettingsChip.Build(host, _fonts.Medium, DashTheme.FontSmall, DashTheme.RadiusControl);
        _relay.Register(chip.Button, listingRow, -1);
        chip.Button.SetAction(action);
        host.ActiveSelf.Value = false;
        return chip;
    }

    internal sealed class Tag
    {
        public required Slot Slot;
        public required Text Text;
    }

    private sealed class UserRow : ListingRow
    {
        public required RoundedPanel Background;
        public required Slot NameColumn;
        public required Text Name;
        public required ProfileLink NameLink;
        public required Tag You;
        public required Tag HostTag;
        public required Text RoleText;
        public required Slot GroupMark;
        public required RoundedPanel GroupDot;
        public required Text GroupText;
        public required SessionPermissionsPanel Panel;
        public SettingsRowFit? Fit;

        public Slot Strip = null!;
        public PermSegments Roles = null!;
        public SettingsChip Kick = null!;
        public SettingsChip Ban = null!;

        private void Arrange(bool stacked, bool roster)
        {
            float inset = SettingsMetrics.RowInset;
            float band = PermMetrics.UserRowHeight;
            float half = PermMetrics.ControlBand * 0.5f;
            if (!stacked)
            {
                Box(NameColumn, float2.Zero, new float2(0f, 1f), new float2(inset, 0f), new float2(inset + PermMetrics.NameWidth, 0f));
                Box(GroupMark, new float2(1f, 0.5f), new float2(1f, 0.5f),
                    new float2(-(PermMetrics.GroupMarkRight + PermMetrics.GroupMarkWidth), -PermMetrics.TagBand * 0.5f),
                    new float2(-PermMetrics.GroupMarkRight, PermMetrics.TagBand * 0.5f));
                Box(Strip, new float2(1f, 0.5f), new float2(1f, 0.5f),
                    new float2(-(PermMetrics.StripRight + PermMetrics.StripWidth), -half), new float2(-PermMetrics.StripRight, half));
                Box(Kick.Slot, new float2(1f, 0.5f), new float2(1f, 0.5f),
                    new float2(-(PermMetrics.KickRight + PermMetrics.KickWidth), -half), new float2(-PermMetrics.KickRight, half));
                Box(Ban.Slot, new float2(1f, 0.5f), new float2(1f, 0.5f),
                    new float2(-(PermMetrics.BanRight + PermMetrics.BanWidth), -half), new float2(-PermMetrics.BanRight, half));
                return;
            }

            var top = new float2(0f, 1f);
            var topRight = float2.One;
            Box(NameColumn, top, top, new float2(inset, -band), new float2(inset + PermMetrics.NameWidth, 0f));
            Box(GroupMark, topRight, topRight,
                new float2(-(inset + PermMetrics.GroupMarkWidth), -(band + PermMetrics.TagBand) * 0.5f),
                new float2(-inset, -(band - PermMetrics.TagBand) * 0.5f));

            float line = (Fit?.Width ?? 0f) - inset * 2f;
            float scale = ControlsWidth > line && line > 0f ? line / ControlsWidth : 1f;
            float y0 = -(StackTop + PermMetrics.ControlBand);
            float y1 = -StackTop;
            float banRight = PermMetrics.BanRight;
            float kickRight = PermMetrics.BanRight + (PermMetrics.KickRight - PermMetrics.BanRight) * scale;
            float stripRight = PermMetrics.BanRight + (PermMetrics.StripRight - PermMetrics.BanRight) * scale;
            Box(Ban.Slot, topRight, topRight, new float2(-(banRight + PermMetrics.BanWidth * scale), y0), new float2(-banRight, y1));
            Box(Kick.Slot, topRight, topRight, new float2(-(kickRight + PermMetrics.KickWidth * scale), y0), new float2(-kickRight, y1));
            Box(Strip, topRight, topRight, new float2(-(stripRight + PermMetrics.StripWidth * scale), y0), new float2(-stripRight, y1));
        }

        private static void Box(Slot slot, in float2 anchorMin, in float2 anchorMax, in float2 offsetMin, in float2 offsetMax)
        {
            var rect = SettingsUI.Rect(slot);
            SettingsUI.SetAnchors(rect, anchorMin, anchorMax);
            SettingsUI.SetOffsets(rect, offsetMin, offsetMax);
        }

        public override void Bind(ListingItem item)
        {
            SettingsUI.SetPaint(Background, DashTheme.Surface, DashTheme.Outline);
            ListingStyle.SetText(Name, item.Label);

            var user = item.Tag as User;
            NameLink.Bind(user);
            bool stacked = Stacks(Fit, Panel, user);
            Arrange(stacked, user != null && !user.IsDestroyed && Panel.IsGroupActor(user));
            // controls changed since the list measured this row, took/lost the session or roster changed, so its
            // placed for
            // the other shape and the list measures again
            if (Fit != null)
            {
                var rect = SettingsUI.Rect(Slot);
                if (MathF.Abs(rect.OffsetMax.Value.y - rect.OffsetMin.Value.y - HeightOf(stacked)) > 0.5f)
                    Fit.MarkStale();
            }
            if (user == null || user.IsDestroyed)
            {
                ListingStyle.SetActive(You.Slot, false);
                ListingStyle.SetActive(HostTag.Slot, false);
                ListingStyle.SetActive(Strip, false);
                ListingStyle.SetActive(Kick.Slot, false);
                ListingStyle.SetActive(Ban.Slot, false);
                ListingStyle.SetActive(GroupMark, false);
                ListingStyle.SetText(RoleText, string.Empty);
                return;
            }

            bool isHostRow = Panel.IsHostUser(user);
            bool controls = !isHostRow && Panel.HasControls(user);
            bool roles = controls && Panel.MayGiveRoles(user);
            bool kick = controls && Panel.MayAct(user, ModerationAct.Kick);
            bool ban = controls && Panel.MayAct(user, ModerationAct.TempBan);

            ListingStyle.SetText(You.Text, PermissionLocale.You.Resolve());
            ListingStyle.SetActive(You.Slot, user.IsLocal);
            ListingStyle.SetText(HostTag.Text, PermissionLocale.RoleHost.Resolve());
            ListingStyle.SetActive(HostTag.Slot, isHostRow);

            bool onRoster = !isHostRow && Panel.IsGroupActor(user);
            ListingStyle.SetActive(GroupMark, onRoster);
            if (onRoster)
            {
                ListingStyle.SetText(GroupText, PermissionLocale.GroupMark.Resolve());
                ListingStyle.SetTextColor(GroupText, DashTheme.TextMuted);
                SettingsUI.SetPaint(GroupDot, DashTheme.TextMuted, color.Transparent);
            }

            ListingStyle.SetActive(Strip, roles);
            ListingStyle.SetActive(Kick.Slot, kick);
            ListingStyle.SetActive(Ban.Slot, ban);
            ListingStyle.SetActive(RoleText.Slot, !roles && !isHostRow);

            var role = Panel.RoleOf(user);
            if (!roles)
            {
                // their role only for a role allowed to see it, your own always
                bool sees = user.IsLocal || SessionModeration.SeesRoles(user.World, user.World?.LocalUser);
                ListingStyle.SetText(RoleText, isHostRow || !sees ? string.Empty : RoleLabels.Of(role));
                ListingStyle.SetTextColor(RoleText, DashTheme.TextDim);
            }
            else
            {
                // only the roles this machines user may hand out, up to its own
                var givable = Panel.GivableRoles();
                Roles.Grow(givable.Count);
                Roles.Layout(givable.Count);
                for (int i = 0; i < givable.Count; i++)
                    Roles.Paint(i, RoleLabels.Of(givable[i]), role != null && ReferenceEquals(role, givable[i]), true);
            }

            if (kick)
            {
                ListingStyle.SetText(Kick.Text, PermissionLocale.Kick.Resolve());
                Kick.SetPaint(PermPaint.DangerFill, PermPaint.DangerHover, DashTheme.Outline, DashTheme.Negative);
                Kick.SetInteractable(true);
            }
            if (ban)
            {
                ListingStyle.SetText(Ban.Text, PermissionLocale.TempBan.Resolve());
                Ban.SetPaint(PermPaint.DangerFill, PermPaint.DangerHover, DashTheme.Outline, DashTheme.Negative);
                Ban.SetInteractable(true);
            }
        }

    }
}

// SEGMENTED PILL ROW
internal sealed class PermPillRowTemplate : SettingsRowTemplate
{
    private const int InitialSegments = 6;

    private readonly SessionPermissionRelay _relay;

    public PermPillRowTemplate(SettingsFonts fonts, SessionPermissionRelay relay) : base(fonts)
        => _relay = relay;

    protected override float ControlHeight(ListingItem item)
        => PermSegments.BlockHeight(Fit, (item as ListingChoice)?.Options.Count ?? 0);

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row)
    {
        var shell = BuildShell(row, clickable: false);
        var strip = PermSegments.Strip(shell.Control);
        var listingRow = new PillRow { Shell = shell, Fit = Fit };
        listingRow.Segments = new PermSegments(strip, Fonts, _relay, listingRow, _relay.OnPillPressed);
        listingRow.Segments.Grow(InitialSegments);
        return listingRow;
    }

    private sealed class PillRow : ListingRow
    {
        public required SettingsRowShell Shell;
        public PermSegments Segments = null!;
        public SettingsRowFit? Fit;

        public override void Bind(ListingItem item)
        {
            Shell.Bind(item, useDetailAsHint: true);
            var choice = item as ListingChoice;
            int count = choice?.Options.Count ?? 0;
            Segments.Grow(count);
            Segments.Layout(Fit, count);
            int selected = choice?.Read() ?? -1;
            bool dimmed = (item as PermChoiceItem)?.Dimmed?.Invoke() ?? false;
            for (int i = 0; i < count; i++)
                Segments.Paint(i, choice!.Options[i], i == selected, item.Interactable, dimmed);
        }
    }
}

internal static class PermPaint
{
    public const float LitRing = 2f;

    public static readonly color DangerFill = DashTheme.Negative.WithAlpha(0.14f);
    public static readonly color DangerHover = DashTheme.Negative.WithAlpha(0.26f);
}

// THE ROLE MATRIX -xlinka
internal sealed class PermMatrixRowTemplate : ListingRowTemplate
{
    private const int MaxColumns = 6;

    private readonly SettingsFonts _fonts;
    private readonly SessionPermissionsPanel _panel;
    private readonly SessionPermissionRelay _relay;

    public PermMatrixRowTemplate(SettingsFonts fonts, SessionPermissionsPanel panel, SessionPermissionRelay relay)
    {
        _fonts = fonts;
        _panel = panel;
        _relay = relay;
    }

    public override float Height => PermMetrics.CapRowHeight;
    public override bool UsesRowBackground => false;
    public override void ConfigureRow(Slot row, ListingStyle style) { }

    public override float HeightFor(ListingItem item) => item is PermMatrixItem matrix
        ? matrix.Row switch
        {
            PermMatrixKind.Header => matrix.ShowReset
                ? PermMetrics.HeaderRowHeight + PermMetrics.ResetBand
                : PermMetrics.HeaderRowHeight,
            PermMatrixKind.Capability or PermMatrixKind.Feature => PermMetrics.CapRowHeight,
            _ => PermMetrics.ScaleRowHeight,
        }
        : PermMetrics.CapRowHeight;

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row)
    {
        var background = SettingsUI.Panel(row, DashTheme.Surface, DashTheme.Outline, DashTheme.RadiusControl);

        var labelColumn = SettingsUI.Column(row, "Label", SettingsMetrics.RowInset, PermMetrics.LabelWidth);
        var label = SettingsUI.FillLabel(labelColumn, "Text", _fonts.Body, DashTheme.FontBody, DashTheme.Text,
            TextHorizontalAlignment.Left, shrinkToFit: true);

        var cells = SettingsUI.Child(row, "Cells", float2.Zero, float2.One,
            new float2(PermMetrics.CellsLeft, 0f), new float2(-SettingsMetrics.RowInset, 0f));

        var listingRow = new MatrixRow
        {
            Background = background,
            Label = label,
            CellsRect = SettingsUI.Rect(cells),
            Cells = cells,
            Panel = _panel,
            Fonts = _fonts,
            Relay = _relay,
        };
        listingRow.Grow(MaxColumns);

        var resetHost = SettingsUI.Child(row, "Reset", new float2(1f, 1f), new float2(1f, 1f),
            new float2(-(SettingsMetrics.RowInset + PermMetrics.ResetWidth), -PermMetrics.ResetHeight),
            new float2(-SettingsMetrics.RowInset, 0f));
        listingRow.Reset = SettingsChip.Build(resetHost, _fonts.Medium, DashTheme.FontLabel, DashTheme.RadiusChip);
        resetHost.ActiveSelf.Value = false;
        _relay.Register(listingRow.Reset.Button, listingRow, -1);
        listingRow.Reset.Button.SetAction(_relay.OnResetCapsPressed);
        return listingRow;
    }

    internal sealed class Column
    {
        public required Slot Host;
        public required PermCell Single;
        public required PermSwitchCell Caps;
    }

    private sealed class MatrixRow : ListingRow
    {
        public required RoundedPanel Background;
        public required Text Label;
        public required RectTransform CellsRect;
        public required Slot Cells;
        public required SessionPermissionsPanel Panel;
        public required SettingsFonts Fonts;
        public required SessionPermissionRelay Relay;

        public SettingsChip Reset = null!;
        public readonly List<Column> Columns = new();

        // a host with more roles than columns gets more, built once and kept like the pill strips
        public void Grow(int count)
        {
            while (Columns.Count < count)
            {
                int i = Columns.Count;
                var host = SettingsUI.Child(Cells, "Cell", float2.Zero, float2.One, float2.Zero, float2.Zero);
                host.ActiveSelf.Value = false;

                var singleHost = SettingsUI.Child(host, "Single", float2.Zero, float2.One, float2.Zero, float2.Zero);
                var single = PermCell.Build(singleHost, Fonts);
                Relay.Register(single.Button, this, i);
                single.Button.SetAction(Relay.OnMatrixCellPressed);

                var capHost = SettingsUI.Child(host, "Caps", float2.Zero, float2.One, float2.Zero, float2.Zero);
                var caps = PermSwitchCell.Build(capHost, Fonts);
                Relay.Register(caps.Button, this, i);
                caps.Button.SetAction(Relay.OnCapTogglePressed);

                Columns.Add(new Column { Host = host, Single = single, Caps = caps });
            }
        }

        public override void Bind(ListingItem item)
        {
            var matrix = item as PermMatrixItem;
            var kind = matrix?.Row ?? PermMatrixKind.Capability;
            bool header = kind == PermMatrixKind.Header;
            bool showReset = header && (matrix?.ShowReset ?? false);

            SettingsUI.SetPaint(Background,
                header ? color.Transparent : DashTheme.Surface,
                header ? color.Transparent : DashTheme.Outline);
            ListingStyle.SetText(Label, item.Label);

            ListingStyle.SetActive(Reset.Slot, showReset);
            if (showReset)
            {
                ListingStyle.SetText(Reset.Text, PermissionLocale.CapsReset.Resolve());
                Reset.SetPaint(DashTheme.Surface, DashTheme.SurfaceHover, DashTheme.Outline, DashTheme.TextDim);
                Reset.SetInteractable(true);
            }

            bool switches = kind is PermMatrixKind.Capability or PermMatrixKind.Feature;
            float inset = header ? 0f : switches ? PermMetrics.CapInset : PermMetrics.ScaleInset;
            float top = showReset ? PermMetrics.ResetBand : 0f;
            SettingsUI.SetOffsets(CellsRect, new float2(PermMetrics.CellsLeft, inset),
                new float2(-SettingsMetrics.RowInset, -(inset + top)));

            var roles = Panel.AssignableRoles();
            Grow(roles.Count);
            int count = System.Math.Min(roles.Count, Columns.Count);
            for (int i = 0; i < Columns.Count; i++)
            {
                var column = Columns[i];
                bool used = i < count;
                ListingStyle.SetActive(column.Host, used);
                if (!used)
                    continue;

                var rect = SettingsUI.Rect(column.Host);
                SettingsUI.SetAnchors(rect, new float2(i / (float)count, 0f), new float2((i + 1) / (float)count, 1f));
                SettingsUI.SetOffsets(rect, float2.Zero, new float2(-PermMetrics.CellGap, 0f));
                BindColumn(column, matrix, kind, roles[i], item.Interactable);
            }
        }

        private void BindColumn(Column column, PermMatrixItem? matrix, PermMatrixKind kind,
            DataModelPermissionRole role, bool interactable)
        {
            bool capability = kind == PermMatrixKind.Capability;
            bool feature = kind == PermMatrixKind.Feature;
            ListingStyle.SetActive(column.Single.Slot, !capability && !feature);
            ListingStyle.SetActive(column.Caps.Slot, capability || feature);

            if (capability || feature)
            {
                // re-read every bind since mode ceiling, role change or a peers config delta move this with the item unchanged
                bool allowed;
                bool forced;
                DataModelPermissionToggle state;
                if (capability)
                {
                    var domain = matrix?.Domain ?? DataModelPermissionDomain.Spawn;
                    allowed = Panel.CapAllows(role, domain);
                    forced = Panel.ModeForcesOff(domain);
                    state = Panel.CapState(role.Name, domain);
                }
                else
                {
                    var which = matrix?.Feature ?? DataModelPermissionFeature.Kick;
                    allowed = Panel.FeatureAllows(role, which);
                    forced = Panel.ModeForcesOff(which);
                    state = Panel.FeatureState(role.Name, which);
                }
                column.Caps.Paint(
                    (allowed && !forced ? PermissionLocale.ToggleAllow : PermissionLocale.ToggleDeny).Resolve(),
                    allowed,
                    state,
                    forced,
                    interactable,
                    forced ? PermissionLocale.ForcedOffByMode.Resolve() : string.Empty,
                    DashTheme.Warning);
                return;
            }

            var cell = column.Single;
            if (kind == PermMatrixKind.Header)
            {
                cell.SetPaint(color.Transparent, color.Transparent, color.Transparent, DashTheme.TextMuted);
                ListingStyle.SetText(cell.Title, RoleLabels.Of(role));
                cell.SetNote(string.Empty, DashTheme.TextMuted);
                cell.SetInteractable(false);
                return;
            }

            bool minimum = kind == PermMatrixKind.MinScale;
            bool open = kind switch
            {
                PermMatrixKind.Voice => Panel.IsVoiceOpen(role.Name),
                PermMatrixKind.Tools => Panel.IsToolsOpen(role.Name),
                _ => Panel.IsScaleOpen(role.Name, minimum),
            };
            ListingStyle.SetText(cell.Title, kind switch
            {
                PermMatrixKind.Voice => Panel.VoiceText(role),
                PermMatrixKind.Tools => Panel.ToolsText(role),
                _ => Panel.ScaleText(role.Name, minimum),
            });
            cell.SetNote(string.Empty, DashTheme.TextMuted);
            cell.SetPaint(open ? DashTheme.AccentSoft : DashTheme.Surface,
                open ? DashTheme.AccentSoft : DashTheme.SurfaceHover,
                open ? DashTheme.Accent : DashTheme.Outline,
                interactable ? DashTheme.Text : DashTheme.TextDim);
            cell.SetInteractable(interactable);
        }
    }
}
