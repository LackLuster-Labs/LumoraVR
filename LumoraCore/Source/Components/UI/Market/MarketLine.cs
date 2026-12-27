// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI.Market;

// one listing or code of your own store: picture, name, a state chip, the facts, and what you can do to it
internal sealed class MarketLine : ListingItem
{
    // a picture hash, empty for a line without one
    public string? Picture;
    public string Icon = "market";
    public string Chip = string.Empty;
    public color ChipInk = DashTheme.TextDim;
    // a second chip after the first, empty for none
    public string Also = string.Empty;
    public color AlsoInk = DashTheme.TextDim;
    // a line under the facts in its own colour, empty for none
    public string Note = string.Empty;
    public color NoteInk = DashTheme.TextDim;
    // a press on the picture and words, null leaves them still
    public Action? Open;
    public readonly List<(LocaleText Word, string Icon, Action Press)> Buttons = new();
    // by button index, what it says in its other state. it takes the wider of the two so the buttons left of it keep
    // one column down the list whichever it says
    public readonly Dictionary<int, LocaleText> OtherWord = new();

    public MarketLine(string key, string title, string facts) : base(key)
    {
        LabelText = LocaleText.Plain(title);
        DetailText = LocaleText.Plain(facts);
    }
}
