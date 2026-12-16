// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI.Listing;

namespace Lumora.Core.Components.UI;

internal sealed class SocialPlaceItem : ListingItem
{
    public const string KindPlace = "socialplace";

    public readonly SocialPlace Place;
    public int Columns = 3;

    public SocialPlaceItem(SocialPlace place) : base("place." + place.Key)
    {
        Kind = KindPlace;
        Place = place;
    }
}
