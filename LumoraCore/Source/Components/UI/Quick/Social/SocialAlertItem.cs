// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI.Listing;

namespace Lumora.Core.Components.UI;

internal sealed class SocialAlertItem : ListingItem
{
    public const string KindAlert = "socialalert";

    public readonly SocialEntry Person;
    public readonly string When;

    public SocialAlertItem(SocialEntry person, string when) : base(person.Key)
    {
        Kind = KindAlert;
        Person = person;
        When = when;
    }
}
