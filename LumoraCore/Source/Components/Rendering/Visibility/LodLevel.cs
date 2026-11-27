// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.IO;
using Helio.UI;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Persistence;
using Lumora.Script;

namespace Lumora.Core.Components;

public sealed class LodLevel : SyncElement
{
    public override SyncMemberType MemberType => SyncMemberType.Object;

    // metres from the group's slot at unit scale, past this the next level takes over
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> Distance = new();

    // ScreenHeight switching, share of the view height the group must fill to stay on this level, 0.25 = a quarter
    // below it the next level takes over, 0 = keep this level at any size
    [Range(0f, 1f, "0.000")]
    public readonly Sync<float> ScreenHeight = new();

    // everything renderable under each slot is included
    public readonly SyncRefList<Slot> Renderers = new();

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
        dictionary.Add("Distance", Distance.Save(control));
        dictionary.Add("ScreenHeight", ScreenHeight.Save(control));
        dictionary.Add("Renderers", Renderers.Save(control));
        return dictionary;
    }

    public override void Load(DataTreeNode node, LoadControl control)
    {
        if (node is not DataTreeDictionary dictionary)
            return;
        if (dictionary.TryGetNode("Distance") is { } distanceNode)
            Distance.Load(distanceNode, control);
        if (dictionary.TryGetNode("ScreenHeight") is { } heightNode)
            ScreenHeight.Load(heightNode, control);
        if (dictionary.TryGetNode("Renderers") is { } renderersNode)
            Renderers.Load(renderersNode, control);
    }

    public override object? GetValueAsObject() => Distance.Value;
}
