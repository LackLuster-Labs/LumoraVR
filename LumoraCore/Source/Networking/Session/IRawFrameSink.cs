// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Networking.Session;

public interface IRawFrameSink
{
    // NETWORK DECODE THREAD, payload is only valid inside the call. copy what is kept and hand it off, never block
    void OnRawFrame(ulong fromUser, ushort sequence, ReadOnlySpan<byte> payload);

    // HOST, NETWORK DECODE THREAD. a viewer's frame to the stream's owner on its way through, before it goes on
    void OnPassing(ulong fromUser, ReadOnlySpan<byte> payload)
    {
    }

    // HOST, any thread. false while this user is to get none of the owner's frames
    bool Wants(ulong user) => true;
}
