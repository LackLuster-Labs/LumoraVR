// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Helio.UI.Listing;

namespace Lumora.Core.Components.UI;

internal sealed class SettingsDropdownTemplate : SettingsRowTemplate
{
    public SettingsDropdownTemplate(SettingsFonts fonts) : base(fonts) { }

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row)
    {
        var shell = BuildShell(row, clickable: false);
        DropdownRow? made = null;
        var drop = SettingsDropButton.Build(SettingsDropButton.Host(shell.Control), Fonts.Medium, () =>
        {
            if (made?.Item is ListingChoice choice)
                SettingsDropButton.Open(view, made.Slot, choice);
        });
        return made = new DropdownRow { Shell = shell, Drop = drop };
    }

    private sealed class DropdownRow : ListingRow
    {
        public required SettingsRowShell Shell;
        public required SettingsDropButton Drop;

        public override void Bind(ListingItem item)
        {
            Shell.Bind(item, useDetailAsHint: true);
            if (item is ListingChoice choice)
                Drop.Show(choice);
        }

        public override void Unbind() => Shell.Unbind();
    }
}
