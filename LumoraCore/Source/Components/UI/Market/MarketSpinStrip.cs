// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI.Listing;
using Lumora.Core.Assets;
using Lumora.Core.Localization;

namespace Lumora.Core.Components.UI.Market;

// a row of turntable frames out of the 6x6 sheet, so the publisher sees what people will spin before it goes up
internal sealed class MarketSpinStrip : ListingItem
{
    public const int Columns = 6;

    public required Func<IAssetProvider<TextureAsset>?> Sheet;
    public int Frames = Columns * Columns;
    // frames made so far while the turntable is still being taken, Frames when done
    public int Made;
    public readonly List<(LocaleText Word, string Icon, Action Press)> Buttons = new();

    public MarketSpinStrip(string key, in LocaleText label) : base(key) => LabelText = label;
}
