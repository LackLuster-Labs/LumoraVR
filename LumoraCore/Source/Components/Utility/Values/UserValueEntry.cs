// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.IO;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Persistence;

namespace Lumora.Core.Components.Utility;

public sealed class UserValueEntry<T> : SyncElement, IUserRow
{
    public override SyncMemberType MemberType => SyncMemberType.Object;

    public readonly SyncRef<User> User = new();
    public readonly Sync<T> Value = new();
    // who the row is for, kept while they are away so a rejoin or a reload finds the row again, see PerUserRows
    public readonly Sync<string> UserKey = new(string.Empty);

    SyncRef<User> IUserRow.User => User;
    Sync<string> IUserRow.UserKey => UserKey;

    public override void Initialize(World world, IWorldElement? parent)
    {
        base.Initialize(world, parent);
        SyncMemberDiscovery.DiscoverAndInitializeSyncMembers(this, world, this);
    }

    // members sync as their own SyncElements, the container has no payload
    protected override void InternalEncodeFull(BinaryWriter writer, BinaryMessageBatch outboundMessage) { }
    protected override void InternalDecodeFull(BinaryReader reader, BinaryMessageBatch inboundMessage) { }
    protected override void InternalEncodeDelta(BinaryWriter writer, BinaryMessageBatch outboundMessage) { }
    protected override void InternalDecodeDelta(BinaryReader reader, BinaryMessageBatch inboundMessage) { }
    protected override void InternalClearDirty() { }

    public override DataTreeNode Save(SaveControl control)
    {
        var dictionary = new DataTreeDictionary();
        dictionary.Add("User", User.Save(control));
        dictionary.Add("Value", Value.Save(control));
        dictionary.Add("UserKey", UserKey.Save(control));
        return dictionary;
    }

    public override void Load(DataTreeNode node, LoadControl control)
    {
        if (node is not DataTreeDictionary dictionary)
            return;
        if (dictionary.TryGetNode("User") is { } userNode)
            User.Load(userNode, control);
        if (dictionary.TryGetNode("Value") is { } valueNode)
            Value.Load(valueNode, control);
        if (dictionary.TryGetNode("UserKey") is { } keyNode)
            UserKey.Load(keyNode, control);
    }

    public override object? GetValueAsObject() => Value.Value;
}
