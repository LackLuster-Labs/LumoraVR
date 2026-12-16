// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Helio.UI.Listing;
using Lumora.Core.Input.Actions;

namespace Lumora.Core.Components.UI;

internal sealed class BindSheet
{
    public readonly BindPage Page;
    public readonly string Path;
    public readonly InputDeviceKind[] Devices;
    public readonly List<ListingItem> Above = new();
    public readonly List<ListingItem> Below = new();
    public readonly List<BindSection> Sections = new();
    public string Search = string.Empty;
    // the row with its extra buttons out, one at a time
    public BindRow? Drawer;

    public BindSheet(BindPage page, string path)
    {
        Page = page;
        Path = path;
        Devices = BindList.DevicesOf(page);
    }
}
