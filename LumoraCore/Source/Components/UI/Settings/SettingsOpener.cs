// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// a row that opens, the rows at Inside show under it. with Read and Write set it also has a switch
internal sealed class SettingsOpener : ListingItem
{
    public required string Inside;
    // short text on the right while the row is closed
    public Func<string>? Now;
    // its colour, the usual row word colour when null - xlinka
    public Func<color>? NowInk;
    public Func<bool>? Read;
    public Action<bool>? Write;
    public bool Open;
    public SettingsOpener? Within;

    public SettingsOpener(string key, LocaleText label) : base(key) => LabelText = label;
}
