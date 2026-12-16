// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI.Listing;

namespace Lumora.Core.Components.UI;

internal sealed class SocialChatItem : ListingItem
{
    public const string KindChat = "socialchat";

    public readonly SocialEntry Person;
    public string When = string.Empty;
    public bool Open;

    public SocialChatItem(SocialEntry person) : base(person.Key)
    {
        Kind = KindChat;
        Person = person;
    }
}
