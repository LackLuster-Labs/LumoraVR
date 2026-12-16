// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI.Listing;

namespace Lumora.Core.Components.UI;

// shown when there is nobody to list, with one button
internal sealed class SocialNoteItem : ListingItem
{
    public const string KindNote = "socialnote";

    public readonly string Words;
    public string Icon = "friends";
    public string Button = string.Empty;
    public Action? Press;
    // small and left aligned, for a note under a list that isnt empty
    public bool Aside;
    public bool Loud;

    public SocialNoteItem(string key, string words) : base(key)
    {
        Kind = KindNote;
        Words = words;
        Interactable = false;
    }
}
