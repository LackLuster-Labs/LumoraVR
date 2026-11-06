// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Core.Networking.Osc;

// time tag is carried, never scheduled on, messages apply on arrival
public sealed class OscBundle : OscPacket
{
    public ulong TimeTag { get; }

    public IReadOnlyList<OscPacket> Elements { get; }

    public OscBundle(ulong timeTag, IReadOnlyList<OscPacket> elements)
    {
        TimeTag = timeTag;
        Elements = elements;
    }

    public override byte[] ToBytes()
    {
        var writer = new OscWriter();
        writer.Write(this);
        return writer.ToArray();
    }

    public override void CollectMessages(List<OscMessage> into)
    {
        foreach (var element in Elements)
            element.CollectMessages(into);
    }
}
