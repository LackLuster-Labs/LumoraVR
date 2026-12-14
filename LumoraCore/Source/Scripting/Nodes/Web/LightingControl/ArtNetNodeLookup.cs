// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.Network;
using Lumora.Core.Networking.ArtNet;

namespace Lumora.Core.Scripting;

// bind index 0 and 1 both mean the root
internal static class ArtNetNodeLookup
{
    public static ArtPollReplyPacket? Find(ArtNetSender? sender, string? address, int bindIndex)
    {
        if (sender == null || string.IsNullOrEmpty(address))
            return null;
        foreach (var node in sender.KnownNodes())
        {
            if (node.Address == address && (node.Reply.BindIndex == bindIndex || (node.Reply.BindIndex <= 1 && bindIndex <= 1)))
                return node.Reply;
        }
        return null;
    }
}
