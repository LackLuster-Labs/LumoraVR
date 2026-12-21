// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// one account on a settings page, face and name the way the people lists show them, one button on the right - xlinka
internal sealed class SettingsPerson : ListingItem
{
    public string UserId = string.Empty;
    public color NameTint = DashTheme.Text;
    public string? AvatarHash;
    public bool Moving;
    // under the name, empty for none
    public string Line = string.Empty;
    public LocaleText Word;
    public Action? Press;

    public SettingsPerson(string key, string name) : base(key) => Label = name;
}
