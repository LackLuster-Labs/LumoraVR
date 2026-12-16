// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Helio.UI.Listing;

namespace Lumora.Core.Components.UI;

internal sealed class SocialCardsItem : ListingItem
{
    public const string KindWide = "socialcards";

    public readonly List<SocialEntry> People = new();
    public int Columns = 1;

    public SocialCardsItem(string key) : base(key) => Kind = KindWide;
}
