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

    public PermMatrixItem(string key, PermMatrixKind row, LocaleText label) : base(key)
    {
        Row = row;
        LabelText = label;
        Kind = SessionPermissionsPanel.KindMatrix;
    }
}

// absolute columns anchored off the row edges, no layout controller, the virtual list owns the row rect and a
// controller would fight the free anchors
internal static class PermMetrics
{
    public const float NoteHeight = 26f;
    public const float HeaderRowHeight = 34f;
    public const float CapRowHeight = 38f;
    public const float ScaleRowHeight = 44f;

    public const float LabelWidth = 200f;
    public const float LabelNarrow = 128f;
    public const float NarrowUnder = 620f;
    public const float CellGap = 6f;
    public const float ScaleInset = 7f;
    public const float CapNoteHeight = 13f;

    public static float LabelOf(float width) => width < NarrowUnder ? LabelNarrow : LabelWidth;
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
            ListingStyle.SetTextColor(Text, item is GroupNoteItem note ? note.Tint : DashTheme.TextMuted);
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
internal sealed class PermCell
{
    public readonly Slot Slot;
    public readonly RoundedPanel Panel;
    public readonly Text Title;
    public readonly Text Note;
    public readonly Button Button;

    private readonly RectTransform _titleRect;
    private color _fill = DashTheme.Field;
    private color _hoverFill = DashTheme.Surface;
    private color _outline = BigPaint.CardRim;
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

        float half = ToggleSwitch.TrackWidth * 0.5f;
        var group = SettingsUI.Child(host, "Switch", new float2(0.5f, 0f), new float2(0.5f, 1f),
            new float2(-half, 0f), new float2(half, 0f));
        var toggle = ToggleSwitch.Build(group, fonts.Medium, worded: false);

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
        float half = ToggleSwitch.TrackWidth * 0.5f;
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

    public SettingsRowFit? Fit { get; init; }

    public override float Height => PermMetrics.CapRowHeight;
    public override bool Joined => true;
    public override bool UsesRowBackground => false;
    public override void ConfigureRow(Slot row, ListingStyle style) { }

    public override float HeightFor(ListingItem item) => item is PermMatrixItem matrix
        ? matrix.Row switch
        {
            PermMatrixKind.Header => PermMetrics.HeaderRowHeight,
            PermMatrixKind.Capability => PermMetrics.CapRowHeight + (_panel.ModeForcesOff(matrix.Domain) ? PermMetrics.CapNoteHeight : 0f),
            PermMatrixKind.Feature => PermMetrics.CapRowHeight + (_panel.ModeForcesOff(matrix.Feature) ? PermMetrics.CapNoteHeight : 0f),
            _ => PermMetrics.ScaleRowHeight,
        }
        : PermMetrics.CapRowHeight;

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row)
    {
        SettingsUI.Card(row);
        var label = SettingsUI.Label(row, "Label", _fonts.Medium, SettingsMetrics.LabelSize, DashTheme.Text, TextHorizontalAlignment.Left,
            float2.Zero, new float2(0f, 1f), new float2(SettingsMetrics.RowInset, 0f), float2.Zero).Shrinks();
        label.HitTarget.Value = false;
        var cells = SettingsUI.Child(row, "Cells", float2.Zero, float2.One, float2.Zero, float2.Zero);

        var listingRow = new MatrixRow
        {
            Label = label,
            CellsRect = SettingsUI.Rect(cells),
            Cells = cells,
            Panel = _panel,
            Fonts = _fonts,
            Relay = _relay,
            Fit = Fit,
        };
        listingRow.Grow(MaxColumns);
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
        public required Text Label;
        public required RectTransform CellsRect;
        public required Slot Cells;
        public required SessionPermissionsPanel Panel;
        public required SettingsFonts Fonts;
        public required SessionPermissionRelay Relay;
        public SettingsRowFit? Fit;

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
            ListingStyle.SetText(Label, item.Label);
            bool switches = kind is PermMatrixKind.Capability or PermMatrixKind.Feature;
            float inset = header || switches ? 0f : PermMetrics.ScaleInset;
            float label = PermMetrics.LabelOf(Fit is { Measured: true } ? Fit.Width : 900f);
            SettingsUI.SetOffsets(SettingsUI.Rect(Label.Slot), new float2(SettingsMetrics.RowInset, 0f), new float2(SettingsMetrics.RowInset + label, 0f));
            SettingsUI.SetOffsets(CellsRect, new float2(SettingsMetrics.RowInset + label + PermMetrics.CellGap, inset), new float2(-SettingsMetrics.RowInset + PermMetrics.CellGap, -inset));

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
                cell.SetPaint(color.Transparent, color.Transparent, color.Transparent, DashTheme.TextDim);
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
            cell.SetPaint(open ? BigPaint.On(SessionScreen.Hue) : DashTheme.Field,
                open ? BigPaint.On(SessionScreen.Hue, true) : DashTheme.Surface,
                open ? BigPaint.OnRim(SessionScreen.Hue) : BigPaint.CardRim,
                interactable ? DashTheme.Text : DashTheme.TextDim);
            cell.SetInteractable(interactable);
        }
    }
}
