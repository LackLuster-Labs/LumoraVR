// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Networking.Sacn;

// Channels and the name point into the datagram, dead once the consumer returns. START code isnt in Channels
// SyncAddress = universe this data waits on for a sync, 0 for none
public readonly ref struct SacnDataPacket
{
    public readonly Guid Source;
    public readonly byte Priority;
    public readonly byte Sequence;
    public readonly bool IsPreview;
    public readonly bool IsTerminated;
    public readonly int Universe;
    public readonly byte StartCode;
    public readonly ReadOnlySpan<byte> Channels;
    public readonly ReadOnlySpan<byte> SourceName;
    public readonly int SyncAddress;
    public readonly bool ForceSync;

    public SacnDataPacket(Guid source, byte priority, byte sequence, bool isPreview, bool isTerminated, int universe, byte startCode, ReadOnlySpan<byte> channels,
        ReadOnlySpan<byte> sourceName, int syncAddress, bool forceSync)
    {
        Source = source;
        Priority = priority;
        Sequence = sequence;
        IsPreview = isPreview;
        IsTerminated = isTerminated;
        Universe = universe;
        StartCode = startCode;
        Channels = channels;
        SourceName = sourceName;
        SyncAddress = syncAddress;
        ForceSync = forceSync;
    }
}
