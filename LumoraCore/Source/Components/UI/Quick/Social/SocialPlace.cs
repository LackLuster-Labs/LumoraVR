// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.WorldBrowsing;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

// one world friends are in right now, or the friends who are online and show no world
internal sealed class SocialPlace
{
    public enum Sort
    {
        World,
        Hidden,
        Nowhere,
    }

    public string Key = string.Empty;
    public Sort Kind;
    public string Name = string.Empty;
    public string Line = string.Empty;
    // null when nothing more is known about the world than its name
    public QuickWorldEntry? World;
    public LiveSession? Session;
    public readonly List<FriendInfo> Friends = new();
    public readonly List<SocialEntry> Entries = new();
    // the friend whose door the join button uses
    public FriendInfo? Way;
    public SocialDeed? Deed;
}
