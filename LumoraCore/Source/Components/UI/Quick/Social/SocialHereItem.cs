// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI.Listing;

namespace Lumora.Core.Components.UI;

internal sealed class SocialHereItem : ListingItem
{
    public const string KindHere = "socialhere";

    public readonly SocialEntry Person;
    // not enough width, the controls go under the name
    public bool Stacked;

    public SocialHereItem(SocialEntry person) : base(person.Key)
    {
        Kind = KindHere;
        Person = person;
    }
}
