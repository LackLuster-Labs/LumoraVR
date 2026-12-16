// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI.Listing;
using Lumora.Core.Localization;

namespace Lumora.Core.Components.UI.Worlds;

// a multi line text row, its box sits under the name
internal sealed class SheetArea : ListingItem
{
    public required Func<string> Read;
    public required Action<string> Write;
    public LocaleText Placeholder;
    public int MaxLength;
    public float Tall = 76f;

    public SheetArea(string key, LocaleText label) : base(key) => LabelText = label;
}
