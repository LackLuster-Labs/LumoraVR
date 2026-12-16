// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Localization;

namespace Lumora.Core.Components.UI;

internal sealed class SettingsActionTemplate : SettingsRowTemplate
{
    private const float ButtonHeight = 32f;
    private const float ButtonPad = 32f;
    private const float ButtonLeast = 92f;
    private const float ButtonMost = 240f;

    private static readonly LocaleText Apply = "Settings.Row.Apply".AsLocale("Apply");

    public SettingsActionTemplate(SettingsFonts fonts) : base(fonts) { }

    private static LocaleText WordOf(ListingItem item) => item is ListingAction action ? action.ButtonLabel : Apply;

    protected override float Own(ListingItem item)
        => System.Math.Clamp(Room.MeasureWidth(Fonts.Medium, WordOf(item).Resolve(), DashTheme.FontSmall) + ButtonPad, ButtonLeast, ButtonMost);

    protected override float ControlHeight(ListingItem item) => ButtonHeight;

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row)
    {
        var shell = BuildShell(row, clickable: false);
        var chip = SettingsChip.Build(SettingsUI.Band(shell.Control, "Button", ButtonHeight, 0f, 0f), Fonts.Medium, DashTheme.FontSmall, DashTheme.RadiusControl);
        var listingRow = new ActionRow { Template = this, Shell = shell, Chip = chip };
        chip.Button.Clicked += (_, _) =>
        {
            if (listingRow.Item is ListingAction action && action.Interactable)
                action.Invoke();
        };
        return listingRow;
    }

    private sealed class ActionRow : ListingRow
    {
        public required SettingsActionTemplate Template;
        public required SettingsRowShell Shell;
        public required SettingsChip Chip;

        public override void Bind(ListingItem item)
        {
            Shell.Own = Template.Own(item);
            Shell.Bind(item, useDetailAsHint: true);
            ListingStyle.SetText(Chip.Text, WordOf(item).Resolve());
            // destructive = negative-colored text, not a red slab. the row stays neutral, the word is the warning
            Chip.SetPaint(DashTheme.SurfaceHover, DashTheme.SurfacePressed, BigPaint.CardRim, !item.Interactable
                ? DashTheme.TextMuted
                : item is ListingAction { Destructive: true } ? DashTheme.Negative : DashTheme.Text);
            Chip.SetInteractable(item.Interactable);
        }

        public override void Unbind() => Shell.Unbind();
    }
}
