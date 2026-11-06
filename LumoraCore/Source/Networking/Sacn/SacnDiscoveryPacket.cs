// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Networking.Sacn;

// one page of a source's universe list. name and list point into the datagram, dead once the consumer returns
public readonly ref struct SacnDiscoveryPacket
{
    public readonly Guid Source;
    public readonly ReadOnlySpan<byte> SourceName;
    public readonly byte Page;
    public readonly byte LastPage;
    public readonly ReadOnlySpan<byte> Universes;

    public SacnDiscoveryPacket(Guid source, ReadOnlySpan<byte> sourceName, byte page, byte lastPage, ReadOnlySpan<byte> universes)
    {
        Source = source;
        SourceName = sourceName;
        Page = page;
        LastPage = lastPage;
        Universes = universes;
    }
}
