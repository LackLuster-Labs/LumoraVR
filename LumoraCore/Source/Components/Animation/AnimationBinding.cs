// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.IO;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Persistence;

namespace Lumora.Core.Components;

// Track indices are stable keys; list positions change when channels are reordered. Unbindable channels have no entry.
public sealed class AnimationBinding : SyncElement
{
    public override SyncMemberType MemberType => SyncMemberType.Object;

    public readonly Sync<int> TrackIndex = new();

    // replicates and persists like any other link
    public readonly AnyFieldDrive Target = new();

    // field value from before the clip first drove it, put back while the animator is switched off
    // runtime only, every peer reads it off the same replicated field
    internal object? Rest;

    public override void Initialize(World world, IWorldElement? parent)
    {
        base.Initialize(world, parent);
        SyncMemberDiscovery.DiscoverAndInitializeSyncMembers(this, world, this);
    }

    protected override void InternalEncodeFull(BinaryWriter writer, BinaryMessageBatch outboundMessage)
    {
    }

    protected override void InternalDecodeFull(BinaryReader reader, BinaryMessageBatch inboundMessage)
    {
    }

    protected override void InternalEncodeDelta(BinaryWriter writer, BinaryMessageBatch outboundMessage)
    {
    }

    protected override void InternalDecodeDelta(BinaryReader reader, BinaryMessageBatch inboundMessage)
    {
    }

    protected override void InternalClearDirty()
    {
    }

    public override DataTreeNode Save(SaveControl control)
    {
        var dictionary = new DataTreeDictionary();
        dictionary.Add("TrackIndex", TrackIndex.Save(control));
        dictionary.Add("Target", Target.Save(control));
        return dictionary;
    }

    public override void Load(DataTreeNode node, LoadControl control)
    {
        if (node is not DataTreeDictionary dictionary)
            return;
        if (dictionary.TryGetNode("TrackIndex") is { } trackIndexNode)
            TrackIndex.Load(trackIndexNode, control);
        if (dictionary.TryGetNode("Target") is { } targetNode)
            Target.Load(targetNode, control);
    }

    public override object? GetValueAsObject() => TrackIndex.Value;
}
