// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

internal sealed class SettingsLabelTemplate : SettingsRowTemplate
{
    private const float ValueSize = 13f;
    private const float CopyWidth = 88f;

    public SettingsLabelTemplate(SettingsFonts fonts) : base(fonts) { }

    public bool CopyValue { get; init; }

    // a label without a reader that can't be pressed is a note, its detail belongs under it
    private static bool IsNote(ListingItem item) => item is ListingLabel { Read: null, Interactable: false };

    private static string ValueOf(ListingItem item)
        => IsNote(item) ? string.Empty : item is ListingLabel label ? label.Value : item.Detail;

    protected override string HintOf(ListingItem item)
        => !item.DetailText.IsEmpty && (IsNote(item) || item is ListingLabel { Read: not null }) ? item.Detail : string.Empty;

    private float CopyRoom => CopyValue ? CopyWidth + SettingsMetrics.ValueGap : 0f;

    // a short value only takes its own width, a long one gets the whole column
    protected override float Own(ListingItem item) => IsNote(item) ? -1f : OwnOf(ValueOf(item));

    private float OwnOf(string value)
    {
        float wide = Room.MeasureWidth(Fonts.Medium, value, ValueSize) + 2f + CopyRoom;
        return wide <= MathF.Min(SettingsMetrics.Column, Room.Inner - SettingsMetrics.Between - 130f) ? wide : 0f;
    }

    private float ValueHeight(ListingItem item, string value, float own)
        => MathF.Max(CopyValue ? SettingsMetrics.ControlBand : 0f, Room.Block(Fonts.Medium, value, ValueSize, Room.Plan(Fonts, item, own).Control - CopyRoom));

    protected override float ControlHeight(ListingItem item) => IsNote(item) ? 0f : ValueHeight(item, ValueOf(item), Own(item));

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row)
    {
        var shell = BuildShell(row, clickable: false);
        var value = SettingsUI.Label(shell.Control, "Value", Fonts.Medium, ValueSize, BigPaint.RowWord,
            TextHorizontalAlignment.Right, float2.Zero, float2.One, float2.Zero,
            new float2(CopyValue ? -(CopyWidth + SettingsMetrics.ValueGap) : 0f, 0f));
        value.WordWrap.Value = true;
        value.Ellipsis.Value = false;
        var listingRow = new LabelRow { Template = this, Shell = shell, Value = value };
        if (CopyValue)
        {
            var right = new float2(1f, 0.5f);
            var host = SettingsUI.Child(shell.Control, "Copy", right, right,
                new float2(-CopyWidth, -SettingsMetrics.ControlBand * 0.5f), new float2(0f, SettingsMetrics.ControlBand * 0.5f));
            listingRow.Copy = SettingsChip.Build(host, Fonts.Medium, DashTheme.FontSmall, DashTheme.RadiusControl);
            listingRow.Copy.Button.Clicked += (_, _) => listingRow.CopyToClipboard();
        }
        return listingRow;
    }

    private sealed class LabelRow : ListingRow
    {
        public required SettingsLabelTemplate Template;
        public required SettingsRowShell Shell;
        public required Text Value;
        public SettingsChip? Copy;

        private ListingItem? _feedbackItem;
        private string? _feedbackValue;
        private long _feedbackUntil;
        private bool _copyFailed;
        private ListingItem? _tallFor;
        private float _tall;

        public override void Unbind()
        {
            Shell.Unbind();
            _tallFor = null;
            _feedbackItem = null;
            _feedbackValue = null;
            _feedbackUntil = 0;
        }

        public void CopyToClipboard()
        {
            if (Item is not ListingLabel { Interactable: true } label)
                return;
            string value = label.Value;
            var clipboard = Engine.Current?.InputInterface?.ClipboardText;
            if (clipboard == null || string.IsNullOrWhiteSpace(value))
                return;
            _copyFailed = false;
            try
            {
                clipboard.SetText(value);
            }
            catch (Exception ex)
            {
                _copyFailed = true;
                Logging.Logger.Warn($"Settings: could not copy value: {ex.Message}");
            }
            _feedbackItem = label;
            _feedbackValue = value;
            _feedbackUntil = Environment.TickCount64 + 2000;
            Bind(label);
        }

        public override void Bind(ListingItem item)
        {
            string value = ValueOf(item);
            Shell.Own = IsNote(item) ? -1f : Template.OwnOf(value);
            Shell.Bind(item, Template.HintOf(item));
            var side = Shell.Stacked && Shell.Own == 0f ? TextHorizontalAlignment.Left : TextHorizontalAlignment.Right;
            if (Value.HorizontalAlignment.Value != side)
                Value.HorizontalAlignment.Value = side;
            ListingStyle.SetText(Value, Copy != null && string.IsNullOrEmpty(value) ? "-" : value);
            ListingStyle.SetTextColor(Value, item.Interactable ? BigPaint.RowWord : DashTheme.TextMuted);
            float tall = IsNote(item) ? 0f : Template.ValueHeight(item, value, Shell.Own);
            // the value came out at another height, the list has to make room
            if (ReferenceEquals(_tallFor, item) && tall != _tall)
                Shell.Fit.MarkStale();
            _tallFor = item;
            _tall = tall;
            if (Copy == null)
                return;
            bool feedback = ReferenceEquals(_feedbackItem, item) && _feedbackValue == value
                && Environment.TickCount64 < _feedbackUntil;
            var buttonLabel = !feedback ? "Settings.Row.Copy".AsLocale("Copy")
                : _copyFailed ? "Settings.Row.CopyFailed".AsLocale("Copy failed")
                : "Settings.Row.Copied".AsLocale("Copied");
            bool available = item is ListingLabel && item.Interactable && !string.IsNullOrWhiteSpace(value)
                && Engine.Current?.InputInterface?.ClipboardText != null;
            ListingStyle.SetText(Copy.Text, buttonLabel.Resolve());
            Copy.SetPaint(DashTheme.SurfaceHover, DashTheme.SurfacePressed, BigPaint.CardRim, available ? DashTheme.Text : DashTheme.TextMuted);
            Copy.SetInteractable(available);
        }
    }
}
