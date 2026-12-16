// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Math;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

// everything one persons card shows, rebuilt whenever the lists change
internal sealed class SocialEntry
{
    public string Key = string.Empty;
    public string? AccountId;
    public string Name = string.Empty;
    public color NameInk = DashTheme.Text;
    public string? Hash;
    public bool Moving;
    // null = no dot
    public string? Mode;
    public string Line = string.Empty;
    public bool LineLoud;
    public int Unread;
    // id of the request, ask or message the buttons answer
    public string Ref = string.Empty;
    public ChatMessageInfo? Message;
    public User? User;
    public readonly List<SocialDeed> Deeds = new();

    public SocialEntry Offer(SocialAct act, string label, color? hue, bool live = true, string tip = "")
    {
        Deeds.Add(new SocialDeed(act, label, hue, live, tip));
        return this;
    }
}
