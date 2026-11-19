// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Persistence;

namespace Lumora.Core;

// keyed by durable identity not a SyncRef, a User worker only exists while connected so a ref saves as nothing
// AccountId when present, follows across machines, MachineId always
public sealed class PermissionRoleAssignment : SyncElement
{
    public override SyncMemberType MemberType => SyncMemberType.Object;

    public readonly Sync<string> MachineId = new();
    public readonly Sync<string> AccountId = new();
    public readonly Sync<string> Role = new();

    public override void Initialize(World world, IWorldElement? parent)
    {
        base.Initialize(world, parent);
        SyncMemberDiscovery.DiscoverAndInitializeSyncMembers(this, world, this);
        WorldPermissionConfig.LockToHost(MachineId, AccountId, Role);
    }

    protected override void InternalEncodeFull(BinaryWriter writer, BinaryMessageBatch outboundMessage) { }
    protected override void InternalDecodeFull(BinaryReader reader, BinaryMessageBatch inboundMessage) { }
    protected override void InternalEncodeDelta(BinaryWriter writer, BinaryMessageBatch outboundMessage) { }
    protected override void InternalDecodeDelta(BinaryReader reader, BinaryMessageBatch inboundMessage) { }
    protected override void InternalClearDirty() { }

    public override DataTreeNode Save(SaveControl control)
    {
        var dictionary = new DataTreeDictionary();
        dictionary.Add("MachineId", MachineId.Save(control));
        dictionary.Add("AccountId", AccountId.Save(control));
        dictionary.Add("Role", Role.Save(control));
        return dictionary;
    }

    public override void Load(DataTreeNode node, LoadControl control)
    {
        if (node is not DataTreeDictionary dictionary)
            return;
        if (dictionary.TryGetNode("MachineId") is { } machineNode)
            MachineId.Load(machineNode, control);
        if (dictionary.TryGetNode("AccountId") is { } accountNode)
            AccountId.Load(accountNode, control);
        if (dictionary.TryGetNode("Role") is { } roleNode)
            Role.Load(roleNode, control);
    }

    public override object? GetValueAsObject() => Role.Value;

    internal void OnAnyChange(Action handler)
        => WorldPermissionConfig.Subscribe(handler, MachineId, AccountId, Role);
}
