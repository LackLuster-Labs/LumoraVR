// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Helio.UI.Listing;

namespace Lumora.Core.Components.UI;

internal sealed class SettingsProseTemplate : SettingsRowTemplate
{
    public SettingsProseTemplate(SettingsFonts fonts) : base(fonts) { }

    protected override float Own(ListingItem item) => -1f;

    protected override string HintOf(ListingItem item) => item is ListingLabel label ? label.Value : item.Detail;

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row)
    {
        var shell = BuildShell(row, clickable: false);
        shell.Own = -1f;
        return new ProseRow { Template = this, Shell = shell };
    }

    private sealed class ProseRow : ListingRow
    {
        public required SettingsProseTemplate Template;
        public required SettingsRowShell Shell;

        public override void Bind(ListingItem item) => Shell.Bind(item, Template.HintOf(item));

        public override void Unbind() => Shell.Unbind();
    }
}
