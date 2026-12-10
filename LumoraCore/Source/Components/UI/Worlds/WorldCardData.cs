// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Assets;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI.Worlds;

// what one card shows. keys say what a press opens, pub|W-id a published world's page, live|session id one live
// session's world, group|key a world known only from its sessions, open|n a world open here, recent|key a visit
internal sealed class WorldCardData
{
    public string Key = string.Empty;
    public string Name = string.Empty;
    public string Meta = string.Empty;
    public WorldMode? Mode;
    public string? Badge;
    public bool Highlighted;
    public IAssetProvider<TextureAsset>? Art;
    // host-announced group tag or empty, never guessed
    public string GroupTag = string.Empty;
    // null when no friends are in it
    public IReadOnlyList<FriendInfo>? Friends;
    public bool Mature;
    // the fullness strip, hidden while Capacity is 0
    public int People;
    public int Capacity;
    // the device badge id, empty when nobody said
    public string Platform = string.Empty;
    public IReadOnlyList<string>? Labels;
    // a second press on the card itself, Rejoin on a visit or Join on a friend's session
    public string? ActionLabel;
    public int ActionColour;
    public Action? Action;
    public Action? Close;
}
