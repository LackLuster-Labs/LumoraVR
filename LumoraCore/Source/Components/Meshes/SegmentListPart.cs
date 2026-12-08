// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Persistence;
using Lumora.Script;

namespace Lumora.Core.Components.Meshes;

// one tube of a SegmentListMesh, From to To in the meshs local space
public sealed class SegmentListPart : SyncElement
{
    public override SyncMemberType MemberType => SyncMemberType.Object;

    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> Radius = new();

    [OldName("PointA")]
    public readonly Sync<float3> From = new();

    [OldName("PointB")]
    public readonly Sync<float3> To = new();

    public override void Initialize(World world, IWorldElement? parent)
    {
        base.Initialize(world, parent);
        SyncMemberDiscovery.DiscoverAndInitializeSyncMembers(this, world, this);
    }

    public void Listen(Action changed)
    {
        Radius.OnChanged += _ => changed();
        From.OnChanged += _ => changed();
        To.OnChanged += _ => changed();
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
        dictionary.Add("From", From.Save(control));
        dictionary.Add("To", To.Save(control));
        return dictionary;
    }

    public override void Load(DataTreeNode node, LoadControl control)
    {
        if (node is not DataTreeDictionary dictionary)
            return;
        if (dictionary.TryGetNode("Radius") is { } radius)
            Radius.Load(radius, control);
        // older saves wrote the ends as PointA and PointB -xlinka
        if ((dictionary.TryGetNode("From") ?? dictionary.TryGetNode("PointA")) is { } from)
            From.Load(from, control);
        if ((dictionary.TryGetNode("To") ?? dictionary.TryGetNode("PointB")) is { } to)
            To.Load(to, control);
    }

    public override object? GetValueAsObject() => Radius.Value;
}
