// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// templates only fill the control column, the row owns all the geometry
internal sealed class SettingsRowShell
{
    public required CardRow Card;
    public required SettingsFonts Fonts;
    public required Text LabelText;
    public required RectTransform LabelRect;
    public required Text HintText;
    public required Slot HintSlot;
    public required RectTransform HintRect;
    public required Slot Control;
    public required RectTransform LabelsRect;
    public required RectTransform ControlRect;
    public required SettingsRowFit Fit;
    public Button? Click;

    // width the control needs at the right edge, 0 = the whole column, below 0 = no control
    public float Own;

    // as of the last Bind
    public bool Stacked { get; private set; }

    private bool _hovered;
    private bool _interactable = true;
    private ListingItem? _laidFor;
    private float _laidHeight;

    public void SetHovered(bool value)
    {
        if (_hovered == value)
            return;
        _hovered = value;
        Repaint();
    }

    // useDetailAsHint off for rows whose Detail IS the value like read-only status rows, on where its a second line
    // under the label
    public void Bind(ListingItem item, bool useDetailAsHint)
        => Bind(item, useDetailAsHint && !item.DetailText.IsEmpty ? item.Detail : string.Empty);

    public void Bind(ListingItem item, string hint)
    {
        _interactable = item.Interactable;
        string label = item.Label;
        ListingStyle.SetText(LabelText, label);
        ListingStyle.SetTextColor(LabelText, item.Interactable ? DashTheme.Text : DashTheme.TextMuted);
        ListingStyle.SetActive(HintSlot, hint.Length > 0);
        if (hint.Length > 0)
        {
            ListingStyle.SetText(HintText, hint);
            ListingStyle.SetTextColor(HintText, item.Interactable ? BigPaint.RowGlyph : DashTheme.TextMuted);
        }
        Arrange(item, label, hint);
        ListingStyle.SetInteractable(Click, item.Interactable);
        Repaint();
    }

    private void Arrange(ListingItem item, string label, string hint)
    {
        var plan = Fit.Plan(Fonts, item, Own);
        float inset = SettingsMetrics.RowInset, indent = Fit.IndentOf?.Invoke(item) ?? 0f, width = plan.Words;
        Stacked = plan.Stacked;
        var words = Fit.Words(Fonts, label, hint, width);
        // the words changed under the same item and take another line, the list has to make room
        if (ReferenceEquals(_laidFor, item) && _laidHeight != words.Height)
            Fit.MarkStale();
        _laidFor = item;
        _laidHeight = words.Height;

        ListingStyle.SetActive(Control, Own >= 0f);
        float left = inset + indent, half = words.Height * 0.5f;
        float controlWidth = plan.Control;
        if (plan.Stacked)
        {
            SettingsUI.SetAnchors(LabelsRect, new float2(0f, 1f), new float2(0f, 1f));
            SettingsUI.SetOffsets(LabelsRect, new float2(left, -(SettingsMetrics.RowPad + words.Height)), new float2(left + width, -SettingsMetrics.RowPad));
            float top = SettingsMetrics.RowPad + words.Height + SettingsMetrics.StackGap;
            SettingsUI.SetAnchors(ControlRect, new float2(Own > 0f ? 1f : 0f, 0f), float2.One);
            SettingsUI.SetOffsets(ControlRect, new float2(Own > 0f ? -(inset + controlWidth) : left, SettingsMetrics.RowPad), new float2(-inset, -top));
        }
        else
        {
            SettingsUI.SetAnchors(LabelsRect, new float2(0f, 0.5f), new float2(0f, 0.5f));
            SettingsUI.SetOffsets(LabelsRect, new float2(left, -half), new float2(left + width, half));
            SettingsUI.SetAnchors(ControlRect, new float2(1f, 0f), float2.One);
            SettingsUI.SetOffsets(ControlRect, new float2(-(inset + controlWidth), 0f), new float2(-inset, 0f));
        }
        SettingsUI.SetOffsets(LabelRect, new float2(0f, -words.Label), float2.Zero);
        SettingsUI.SetOffsets(HintRect, float2.Zero, new float2(0f, words.Hint));
    }

    public void Unbind() => _laidFor = null;

    public void Repaint()
        => SettingsUI.SetCard(Card, Click != null && _hovered && _interactable ? DashTheme.Surface : BigPaint.Card, BigPaint.CardRim);
}
