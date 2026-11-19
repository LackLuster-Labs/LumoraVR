// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Persistence;

namespace Lumora.Core;

// Id is immutable identity used by saves, wire data and scripts; Label is display-only
// an empty label retains a built-in role's name - xlinka
public sealed class PermissionRoleDefinition : SyncElement
{
    public override SyncMemberType MemberType => SyncMemberType.Object;

    public readonly Sync<string> Id = new();
    public readonly Sync<string> Label = new();
    public readonly Sync<string> ActsLike = new();

    public override void Initialize(World world, IWorldElement? parent)
    {
        base.Initialize(world, parent);
        SyncMemberDiscovery.DiscoverAndInitializeSyncMembers(this, world, this);
        WorldPermissionConfig.LockToHost(Id, Label, ActsLike);
    }

    protected override void InternalEncodeFull(BinaryWriter writer, BinaryMessageBatch outboundMessage) { }
    protected override void InternalDecodeFull(BinaryReader reader, BinaryMessageBatch inboundMessage) { }
    protected override void InternalEncodeDelta(BinaryWriter writer, BinaryMessageBatch outboundMessage) { }
    protected override void InternalDecodeDelta(BinaryReader reader, BinaryMessageBatch inboundMessage) { }
    protected override void InternalClearDirty() { }

    public override DataTreeNode Save(SaveControl control)
    {
        var dictionary = new DataTreeDictionary();
        dictionary.Add("Id", Id.Save(control));
        dictionary.Add("Label", Label.Save(control));
        dictionary.Add("ActsLike", ActsLike.Save(control));
        return dictionary;
    }

    public override void Load(DataTreeNode node, LoadControl control)
    {
        if (node is not DataTreeDictionary dictionary)
            return;
        PermissionRoleCapEntry.LoadMember(dictionary, "Id", Id, control);
        PermissionRoleCapEntry.LoadMember(dictionary, "Label", Label, control);
        PermissionRoleCapEntry.LoadMember(dictionary, "ActsLike", ActsLike, control);
    }

    public override object? GetValueAsObject() => Id.Value;

    internal void OnAnyChange(Action handler)
        => WorldPermissionConfig.Subscribe(handler, Id, Label, ActsLike);
}
