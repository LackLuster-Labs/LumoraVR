// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Helio.UI.Listing;

namespace Lumora.Core.Components.UI;

internal sealed class VideoMemoryRowTemplate : SettingsRowTemplate
{
    public VideoMemoryRowTemplate(SettingsFonts fonts) : base(fonts) { }

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row)
    {
        var shell = BuildShell(row, clickable: false);
        shell.Control.AttachComponent<VideoMemoryMeter>().Build(Fonts);
        return new MeterRow { Shell = shell };
    }

    private sealed class MeterRow : ListingRow
    {
        public required SettingsRowShell Shell;

        public override void Bind(ListingItem item) => Shell.Bind(item, useDetailAsHint: true);

        public override void Unbind() => Shell.Unbind();
    }
}
