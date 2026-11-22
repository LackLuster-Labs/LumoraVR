// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Persistence;
using Lumora.Script;

namespace Lumora.Core.Components.Meshes;

// one tube of a MultiSegmentMesh, PointA to PointB in the meshs local space
public sealed class MultiSegmentPart : SyncElement
{
    public override SyncMemberType MemberType => SyncMemberType.Object;

    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> Radius = new();

    public readonly Sync<float3> PointA = new();

    public readonly Sync<float3> PointB = new();

    public override void Initialize(World world, IWorldElement? parent)
    {
        base.Initialize(world, parent);
        SyncMemberDiscovery.DiscoverAndInitializeSyncMembers(this, world, this);
    }

    public void Listen(Action changed)
    {
        Radius.OnChanged += _ => changed();
        PointA.OnChanged += _ => changed();
        PointB.OnChanged += _ => changed();
    }

    protected override void InternalEncodeFull(BinaryWriter writer, BinaryMessageBatch outboundMessage) { }
    protected override void InternalDecodeFull(BinaryReader reader, BinaryMessageBatch inboundMessage) { }
    protected override void InternalEncodeDelta(BinaryWriter writer, BinaryMessageBatch outboundMessage) { }
    protected override void InternalDecodeDelta(BinaryReader reader, BinaryMessageBatch inboundMessage) { }
    protected override void InternalClearDirty() { }

    public override DataTreeNode Save(SaveControl control)
    {
        var dictionary = new DataTreeDictionary();
        dictionary.Add("Radius", Radius.Save(control));
        dictionary.Add("PointA", PointA.Save(control));
        dictionary.Add("PointB", PointB.Save(control));
        return dictionary;
    }

    public override void Load(DataTreeNode node, LoadControl control)
    {
        if (node is not DataTreeDictionary dictionary)
            return;
        if (dictionary.TryGetNode("Radius") is { } radius)
            Radius.Load(radius, control);
        if (dictionary.TryGetNode("PointA") is { } pointA)
            PointA.Load(pointA, control);
        if (dictionary.TryGetNode("PointB") is { } pointB)
            PointB.Load(pointB, control);
    }

    public override object? GetValueAsObject() => Radius.Value;
}
