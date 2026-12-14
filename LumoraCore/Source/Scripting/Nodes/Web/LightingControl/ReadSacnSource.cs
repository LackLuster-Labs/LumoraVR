// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.Network;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Network/sACN/Read Source", Capability.Web, Description = "Who a receiver heard last: the name it gave, its own words, its priority, whether it marked the data preview, its id and address. Found is false while nobody is being heard, and on any machine but the one handling the receiver.",
    Keywords = "sacn, e1.31, dmx, light, lighting, priority, source name, preview, cid")]
public sealed class ReadSacnSource : ReadNode
{
    [return: Port("found")]
    public static bool Run(SacnReceiver? receiver, out string name, out int priority, out bool preview, out string sourceId, out string address)
    {
        name = string.Empty;
        priority = 0;
        preview = false;
        sourceId = string.Empty;
        address = string.Empty;
        return receiver != null && receiver.TryReadSource(out name, out priority, out preview, out sourceId, out address);
    }
}
