// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI.Market;

// a card at the top of a sheet that says why something can't go ahead, with what fixes it beside the words
internal sealed class MarketNotice : ListingItem
{
    public string Icon = "alert";
    public color Ink = DashTheme.Warning;
    public readonly List<(LocaleText Word, string Icon, Action Press)> Buttons = new();

    public MarketNotice(string key, in LocaleText words) : base(key) => LabelText = words;
}
