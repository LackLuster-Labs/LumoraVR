// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Helio.UI.Listing;

namespace Lumora.Core.Components.UI;

internal sealed class SettingsToggleTemplate : SettingsRowTemplate
{
    public SettingsToggleTemplate(SettingsFonts fonts) : base(fonts) { }

    protected override float Own(ListingItem item) => ToggleSwitch.TrackWidth;

    protected override float ControlHeight(ListingItem item) => ToggleSwitch.TrackHeight;

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row)
    {
        var shell = BuildShell(row, clickable: true);
        shell.Own = ToggleSwitch.TrackWidth;
        var listingRow = new ToggleRow { Shell = shell, Switch = ToggleSwitch.Build(shell.Control, Fonts.Body, worded: false) };

        // read the row's CURRENT item, never the one it was built for, this instance is recycled across the whole list
        shell.Click!.Clicked += (_, _) =>
        {
            if (listingRow.Item is not ListingToggle item || !item.Interactable)
                return;
            item.Write(!item.Read());
            // the write can refuse or clamp, rebind to show what the setting actually holds
            listingRow.Bind(item);
        };
        return listingRow;
    }

    private sealed class ToggleRow : ListingRow
    {
        public required SettingsRowShell Shell;
        public required ToggleSwitch Switch;

        public override void Bind(ListingItem item)
        {
            Shell.Bind(item, useDetailAsHint: true);
            Switch.SetValue(item is ListingToggle toggle && toggle.Read(), item.Interactable);
        }

        public override void Unbind() => Shell.Unbind();
    }
}
