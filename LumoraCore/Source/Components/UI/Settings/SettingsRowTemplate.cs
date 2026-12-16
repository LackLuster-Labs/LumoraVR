// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

internal abstract class SettingsRowTemplate : ListingRowTemplate
{
    // for lists that dont measure
    private static readonly SettingsRowFit Loose = new();

    protected readonly SettingsFonts Fonts;

    protected SettingsRowTemplate(SettingsFonts fonts) => Fonts = fonts;

    public override float Height => SettingsMetrics.RowHeight;

    // rows next to each other are one card, SettingsUI.Card on the row's slot draws its part
    public override bool Joined => true;

    public SettingsRowFit? Fit { get; init; }

    protected SettingsRowFit Room => Fit ?? Loose;

    protected virtual bool HintFromDetail => true;

    protected virtual float ControlHeight(ListingItem item) => SettingsMetrics.ControlHeight;

    // see SettingsRowShell.Own for the values
    protected virtual float Own(ListingItem item) => 0f;

    // for rows whose hint is computed at bind time, so the height is measured for the shown hint
    protected virtual void PrepareHint(ListingItem item) { }

    protected virtual string HintOf(ListingItem item)
    {
        if (!HintFromDetail)
            return string.Empty;
        PrepareHint(item);
        return item.DetailText.IsEmpty ? string.Empty : item.Detail;
    }

    public override float HeightFor(ListingItem item)
    {
        float own = Own(item);
        var plan = Room.Plan(Fonts, item, own);
        return Room.RowHeight(Room.Words(Fonts, item.Label, HintOf(item), plan.Words), ControlHeight(item), own, plan.Stacked);
    }

    // rows paint their own part of the card, hover repaints without the views rebind overwriting it every tick -xlinka
    public override bool UsesRowBackground => false;

    // no layout controller, it would fight the virtual lists free-anchored placement
    public override void ConfigureRow(Slot row, ListingStyle style) { }

    protected SettingsRowShell BuildShell(Slot row, bool clickable)
    {
        var card = SettingsUI.Card(row);
        var middle = new float2(0f, 0.5f);
        var labels = SettingsUI.Child(row, "Labels", middle, middle, float2.Zero, float2.Zero);
        var label = SettingsUI.Label(labels, "Label", Fonts.Medium, SettingsMetrics.LabelSize, DashTheme.Text,
            TextHorizontalAlignment.Left, new float2(0f, 1f), float2.One, float2.Zero, float2.Zero);
        var hint = SettingsUI.Label(labels, "Hint", Fonts.Body, SettingsMetrics.HintSize, BigPaint.RowGlyph,
            TextHorizontalAlignment.Left, float2.Zero, new float2(1f, 0f), float2.Zero, float2.Zero);
        // words wrap at the size the row was measured at, shrinking them would draw something else than was measured
        foreach (var text in new[] { label, hint })
        {
            text.WordWrap.Value = true;
            text.HitTarget.Value = false;
        }
        hint.Slot.ActiveSelf.Value = false;
        var control = SettingsUI.Child(row, "Control", new float2(1f, 0f), float2.One, float2.Zero, float2.Zero);

        var shell = new SettingsRowShell
        {
            Card = card,
            Fonts = Fonts,
            LabelText = label,
            LabelRect = SettingsUI.Rect(label.Slot),
            HintText = hint,
            HintSlot = hint.Slot,
            HintRect = SettingsUI.Rect(hint.Slot),
            Control = control,
            LabelsRect = SettingsUI.Rect(labels),
            ControlRect = SettingsUI.Rect(control),
            Fit = Room,
        };
        if (clickable)
        {
            var button = row.AttachComponent<Button>();
            button.HoverEntered += _ => shell.SetHovered(true);
            button.HoverExited += _ => shell.SetHovered(false);
            shell.Click = button;
        }
        return shell;
    }
}
