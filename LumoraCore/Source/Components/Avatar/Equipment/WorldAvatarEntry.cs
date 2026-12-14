// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.IO;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Persistence;

namespace Lumora.Core.Components.Avatar;

// Host-local MaxUsers accounting lasts until the user leaves, including respawns and avatar changes.
public sealed class WorldAvatarEntry : SyncElement
{
    public override SyncMemberType MemberType => SyncMemberType.Object;

    public readonly SyncRef<Slot> Template = new();

    public readonly Sync<WorldAvatarFor> GoesTo = new(WorldAvatarFor.Everyone);

    // zero or less never comes up
    public readonly Sync<float> Weight = new(1f);

    public readonly Sync<int> MaxUsers = new(int.MaxValue);

    // keeps the wearer's own favourite from replacing it
    public readonly Sync<bool> KeepsFavouriteOff = new(true);

    private readonly HashSet<User> _givenTo = new();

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

    // a template inside a user's root is a body or what it holds, never the world's to hand out
    internal bool CanGoTo(User user)
    {
        if (Template.Target is not { IsDestroyed: false } template || !AvatarAssembler.IsWorldContent(template))
            return false;
        if (Weight.Value <= 0f || _givenTo.Count >= MaxUsers.Value)
            return false;
        return GoesTo.Value switch
        {
            WorldAvatarFor.HostOnly => user.IsHost,
            WorldAvatarFor.GuestsOnly => !user.IsHost,
            _ => true,
        };
    }

    internal void GiveTo(User user) => _givenTo.Add(user);

    internal void Release(User user) => _givenTo.Remove(user);

    public override DataTreeNode Save(SaveControl control)
    {
        var dictionary = new DataTreeDictionary();
        dictionary.Add("Template", Template.Save(control));
        dictionary.Add("GoesTo", GoesTo.Save(control));
        dictionary.Add("Weight", Weight.Save(control));
        dictionary.Add("MaxUsers", MaxUsers.Save(control));
        dictionary.Add("KeepsFavouriteOff", KeepsFavouriteOff.Save(control));
        return dictionary;
    }

    public override void Load(DataTreeNode node, LoadControl control)
    {
        if (node is not DataTreeDictionary dictionary)
            return;
        if (dictionary.TryGetNode("Template") is { } template)
            Template.Load(template, control);
        if (dictionary.TryGetNode("GoesTo") is { } goesTo)
            GoesTo.Load(goesTo, control);
        if (dictionary.TryGetNode("Weight") is { } weight)
            Weight.Load(weight, control);
        if (dictionary.TryGetNode("MaxUsers") is { } maxUsers)
            MaxUsers.Load(maxUsers, control);
        if (dictionary.TryGetNode("KeepsFavouriteOff") is { } keeps)
            KeepsFavouriteOff.Load(keeps, control);
    }

    public override object? GetValueAsObject() => Template.Target;
}
