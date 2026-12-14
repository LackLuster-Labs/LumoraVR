// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using Lumora.Core;
using Lumora.Core.Persistence;

namespace Lumora.Core.Networking.Sync;

public interface ISyncMember : IDisposable
{
    RefID ReferenceID { get; }

    World? World { get; }

    int MemberIndex { get; set; }

    string? Name { get; set; }

    bool IsDirty { get; set; }

    ulong Version { get; set; }

    bool IsInInitPhase { get; }

    // allocates the RefID and registers with ReferenceController
    void Initialize(World world, IWorldElement parent);

    void EndInitPhase();

    void Encode(BinaryWriter writer);

    void Decode(BinaryReader reader);

    object? GetValueAsObject();

    // persistence tree, separate from the binary network path
    DataTreeNode Save(SaveControl control);

    void Load(DataTreeNode node, LoadControl control);
}
