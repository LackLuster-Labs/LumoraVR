// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.IO;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Persistence;

namespace Lumora.Core.Components;

// a spine bone between two parts blends both by Share, every other bone follows From alone
public sealed class RagdollBone : SyncElement
{
    public override SyncMemberType MemberType => SyncMemberType.Object;

    public readonly SyncRef<Slot> Bone = new();

    public readonly SyncRef<Slot> From = new();

    // set only for a bone between two parts
    public readonly SyncRef<Slot> To = new();

    public readonly Sync<float> Share = new(0f);

    // bone rotation in each parts local space, Turn under From and TurnTo under To
    public readonly Sync<floatQ> Turn = new(floatQ.Identity);
    public readonly Sync<floatQ> TurnTo = new(floatQ.Identity);

    // true only on the hips, they take the parts position too. every other bone only turns so it keeps its length
    public readonly Sync<bool> Moves = new(false);

    // parent local, what the bone goes back to when nothing animates it
    public readonly Sync<float3> StandPosition = new(float3.Zero);
    public readonly Sync<floatQ> StandRotation = new(floatQ.Identity);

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
        dictionary.Add("Bone", Bone.Save(control));
        dictionary.Add("From", From.Save(control));
        dictionary.Add("To", To.Save(control));
        dictionary.Add("Share", Share.Save(control));
        dictionary.Add("Turn", Turn.Save(control));
        dictionary.Add("TurnTo", TurnTo.Save(control));
        dictionary.Add("Moves", Moves.Save(control));
        dictionary.Add("StandPosition", StandPosition.Save(control));
        dictionary.Add("StandRotation", StandRotation.Save(control));
        return dictionary;
    }

    public override void Load(DataTreeNode node, LoadControl control)
    {
        if (node is not DataTreeDictionary dictionary)
            return;
        Read(dictionary, "Bone", Bone, control);
        Read(dictionary, "From", From, control);
        Read(dictionary, "To", To, control);
        Read(dictionary, "Share", Share, control);
        Read(dictionary, "Turn", Turn, control);
        Read(dictionary, "TurnTo", TurnTo, control);
        Read(dictionary, "Moves", Moves, control);
        Read(dictionary, "StandPosition", StandPosition, control);
        Read(dictionary, "StandRotation", StandRotation, control);
    }

    private static void Read(DataTreeDictionary from, string name, SyncElement member, LoadControl control)
    {
        if (from.TryGetNode(name) is { } node)
            member.Load(node, control);
    }

    public override object? GetValueAsObject() => Bone.Target;
}
