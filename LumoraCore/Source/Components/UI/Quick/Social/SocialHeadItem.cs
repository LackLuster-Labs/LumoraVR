// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI.Listing;

namespace Lumora.Core.Components.UI;

internal sealed class SocialHeadItem : ListingItem
{
    public const string KindHead = "socialhead";

    public readonly string Words;

    public SocialHeadItem(string key, string words) : base(key)
    {
        Kind = KindHead;
        Words = words;
        Interactable = false;
    }
}
