// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI.Listing;
using Lumora.Core.Localization;

namespace Lumora.Core.Components.UI.Worlds;

internal sealed class SheetPicture : ListingItem
{
    public required Func<QuickWorldEntry> Read;
    public readonly List<(LocaleText Word, string Icon, Action Press)> Buttons = new();

    public SheetPicture(string key, LocaleText label) : base(key) => LabelText = label;
}
