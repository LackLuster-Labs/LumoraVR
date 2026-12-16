// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI.Listing;
using Lumora.Core.Localization;

namespace Lumora.Core.Components.UI.Worlds;

internal sealed class SheetPicks : ListingItem
{
    public required IReadOnlyList<(string Id, string Word, string Tip)> Options;
    public required Func<string, bool> Picked;
    public required Action<string> Press;

    public SheetPicks(string key, LocaleText label) : base(key) => LabelText = label;
}
