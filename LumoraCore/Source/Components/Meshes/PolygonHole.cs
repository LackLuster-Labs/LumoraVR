// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.IO;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Persistence;

namespace Lumora.Core.Components.Meshes;

// one hole of a PolygonMesh, its corners in order either way round, under three is ignored
public sealed class PolygonHole : SyncElement
{
    public override SyncMemberType MemberType => SyncMemberType.Object;

    [OldName("HoleVertices")]
    public readonly SyncList<MeshCorner> Corners = new();

    public override void Initialize(World world, IWorldElement? parent)
    {
        base.Initialize(world, parent);
        SyncMemberDiscovery.DiscoverAndInitializeSyncMembers(this, world, this);
    }

    protected override void InternalEncodeFull(BinaryWriter writer, BinaryMessageBatch outboundMessage) { }
    protected override void InternalDecodeFull(BinaryReader reader, BinaryMessageBatch inboundMessage) { }
    protected override void InternalEncodeDelta(BinaryWriter writer, BinaryMessageBatch outboundMessage) { }
    protected override void InternalDecodeDelta(BinaryReader reader, BinaryMessageBatch inboundMessage) { }
    protected override void InternalClearDirty() { }

    public override DataTreeNode Save(SaveControl control)
    {
        var dictionary = new DataTreeDictionary();
        dictionary.Add("Corners", Corners.Save(control));
        return dictionary;
    }

    public override void Load(DataTreeNode node, LoadControl control)
    {
        // older saves wrote the list as HoleVertices -xlinka
        if (node is DataTreeDictionary dictionary && (dictionary.TryGetNode("Corners") ?? dictionary.TryGetNode("HoleVertices")) is { } corners)
            Corners.Load(corners, control);
    }

    public override object? GetValueAsObject() => null;
}
