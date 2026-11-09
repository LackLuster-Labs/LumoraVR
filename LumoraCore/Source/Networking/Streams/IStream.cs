// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.IO;

namespace Lumora.Core.Networking.Streams;

// high frequency unreliable sync for transforms, audio, tracking
public interface IStream : IWorker, IWorldElement
{
    bool IsImplicit { get; }

    bool HasValidData { get; }

    string Name { get; set; }

    string Group { get; set; }

    ushort GroupIndex { get; }

    // stream ticks at the worlds network rate, 0 = explicit updates only
    uint Period { get; }

    uint Phase { get; }

    bool Active { get; set; }

    User Owner { get; }

    bool IsLocal { get; }

    bool IsImplicitUpdatePoint(ulong timePoint);

    bool IsExplicitUpdatePoint(ulong timePoint);

    void Encode(BinaryWriter writer);

    void Decode(BinaryReader reader, Sync.StreamMessage message);

    void Update();
}
