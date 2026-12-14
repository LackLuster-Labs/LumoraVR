// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.IO;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Persistence;

namespace Lumora.Core.Components.Utility;

public sealed class UserReferenceEntry<T> : SyncElement, IUserRow where T : class, IWorldElement
{
    public override SyncMemberType MemberType => SyncMemberType.Object;

    public readonly SyncRef<User> User = new();
    public readonly SyncRef<T> Reference = new();
    // who the row is for, see UserValueEntry
    public readonly Sync<string> UserKey = new(string.Empty);

    SyncRef<User> IUserRow.User => User;
    Sync<string> IUserRow.UserKey => UserKey;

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
        dictionary.Add("User", User.Save(control));
        dictionary.Add("Reference", Reference.Save(control));
        dictionary.Add("UserKey", UserKey.Save(control));
        return dictionary;
    }

    public override void Load(DataTreeNode node, LoadControl control)
    {
        if (node is not DataTreeDictionary dictionary)
            return;
        if (dictionary.TryGetNode("User") is { } userNode)
            User.Load(userNode, control);
        if (dictionary.TryGetNode("Reference") is { } refNode)
            Reference.Load(refNode, control);
        if (dictionary.TryGetNode("UserKey") is { } keyNode)
            UserKey.Load(keyNode, control);
    }

    public override object? GetValueAsObject() => Reference.Value;
}
