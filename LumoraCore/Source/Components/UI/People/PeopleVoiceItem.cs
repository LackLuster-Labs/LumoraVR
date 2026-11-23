// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI.Listing;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

// Playback state comes through template Show, avoiding row rebinds every frame.
internal sealed class PeopleVoiceItem : ListingItem
{
    public ChatMessageInfo Message = new();
    public bool Mine;
    public string Meta = string.Empty;
    // 0 when not known yet -xlinka
    public double Seconds;
    // past its 30 days and not on this machine, nothing left to play -xlinka
    public bool Gone;
    public bool Sending;
    public bool Failed;

    public PeopleVoiceItem(string key) : base(key)
    {
        Kind = PeopleScreen.KindVoiceMessage;
    }
}
