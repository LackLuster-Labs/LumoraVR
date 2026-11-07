// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Nexus.Transport;

public static class NetworkLimits
{
    public const int MaxControlMessagePayload = 1 * 1024 * 1024;

    public const int MaxStreamMessageData = 256 * 1024;

    public const int MaxStreamEntriesPerMessage = 256;

    public const int MaxStreamEntryData = 64 * 1024;

    // a transfer streams to disk a chunk at a time, so this bounds the file a peer can make us write, not memory
    public const long MaxAssetTransferTotalBytes = 64L * 1024 * 1024 * 1024;

    public const int MaxAssetChunkBytes = 256 * 1024;

    public const int MaxLanAnnouncementBytes = 64 * 1024;

    public const int MaxPendingConnections = 64;

    public const int MaxPendingPerIP = 4;

    public const int MaxAssetUriBytes = 4 * 1024;

    // declared file extension of a transferred asset. real ones are 4 or 5 bytes, this cap only stops a peer making
    // us allocate on a declared length
    public const int MaxAssetFormatBytes = 64;

    // sized for codec frames (Opus 60 ms is ~960 B at 128 kbps), 4 KB is plenty of headroom
    public const int MaxRawFrameBytes = 4 * 1024;

    // caps the peer-declared uncompressed length so a crafted frame can't force a huge allocation
    // big enough that a full world state batch in one frame never gets rejected
    public const int MaxDecompressedFrameBytes = 16 * 1024 * 1024;
}
