// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.IO;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Persistence;

namespace Lumora.Core.Components.Rig;

public sealed class ReachHubChain : SyncElement
{
    public override SyncMemberType MemberType => SyncMemberType.Object;

    public readonly SyncRef<ReachChain> Chain = new();

    public readonly Sync<float> Pull = new(1f);

    public readonly Sync<float> Pin = new(1f);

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
        dictionary.Add("Chain", Chain.Save(control));
        dictionary.Add("Pull", Pull.Save(control));
        dictionary.Add("Pin", Pin.Save(control));
        return dictionary;
    }

    public override void Load(DataTreeNode node, LoadControl control)
    {
        if (node is not DataTreeDictionary dictionary)
            return;
        if (dictionary.TryGetNode("Chain") is { } chain)
            Chain.Load(chain, control);
        if (dictionary.TryGetNode("Pull") is { } pull)
            Pull.Load(pull, control);
        if (dictionary.TryGetNode("Pin") is { } pin)
            Pin.Load(pin, control);
    }

    public override object? GetValueAsObject() => Chain.Target;
}
