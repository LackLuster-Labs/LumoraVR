// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.IO;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Persistence;

namespace Lumora.Core.Components.Avatar;

// Only the host writes this selection. The wearer creates the copy in its own RefID space.
public sealed class WorldAvatarPick : SyncElement
{
    public override SyncMemberType MemberType => SyncMemberType.Object;

    public readonly SyncRef<User> Wearer = new();

    public readonly SyncRef<Slot> Body = new();

    // null when the world has avatars and none could go to this body
    public readonly SyncRef<Slot> Template = new();

    public readonly Sync<bool> KeepsFavouriteOff = new(false);

    public override void Initialize(World world, IWorldElement? parent)
    {
        base.Initialize(world, parent);
        SyncMemberDiscovery.DiscoverAndInitializeSyncMembers(this, world, this);
        Wearer.MarkHostOnly();
        Body.MarkHostOnly();
        Template.MarkHostOnly();
        KeepsFavouriteOff.MarkHostOnly();
    }

    protected override void InternalEncodeFull(BinaryWriter writer, BinaryMessageBatch outboundMessage) { }
    protected override void InternalDecodeFull(BinaryReader reader, BinaryMessageBatch inboundMessage) { }
    protected override void InternalEncodeDelta(BinaryWriter writer, BinaryMessageBatch outboundMessage) { }
    protected override void InternalDecodeDelta(BinaryReader reader, BinaryMessageBatch inboundMessage) { }
    protected override void InternalClearDirty() { }

    public override DataTreeNode Save(SaveControl control)
    {
        var dictionary = new DataTreeDictionary();
        dictionary.Add("Wearer", Wearer.Save(control));
        dictionary.Add("Body", Body.Save(control));
        dictionary.Add("Template", Template.Save(control));
        dictionary.Add("KeepsFavouriteOff", KeepsFavouriteOff.Save(control));
        return dictionary;
    }

    public override void Load(DataTreeNode node, LoadControl control)
    {
        if (node is not DataTreeDictionary dictionary)
            return;
        if (dictionary.TryGetNode("Wearer") is { } wearer)
            Wearer.Load(wearer, control);
        if (dictionary.TryGetNode("Body") is { } body)
            Body.Load(body, control);
        if (dictionary.TryGetNode("Template") is { } template)
            Template.Load(template, control);
        if (dictionary.TryGetNode("KeepsFavouriteOff") is { } keeps)
            KeepsFavouriteOff.Load(keeps, control);
    }

    public override object? GetValueAsObject() => Template.Target;
}
