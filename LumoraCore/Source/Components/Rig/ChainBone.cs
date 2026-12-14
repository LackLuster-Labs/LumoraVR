// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.IO;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Persistence;
using Lumora.Script;

namespace Lumora.Core.Components.Rig;

// Zero rest rotation means unset; retain the pose present when the solver starts.
public sealed class ChainBone : SyncElement
{
    public override SyncMemberType MemberType => SyncMemberType.Object;

    public readonly SyncRef<Slot> Bone = new();

    public readonly Sync<float> Weight = new(1f);

    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float3> RestPosition = new(float3.Zero);

    public readonly Sync<floatQ> RestRotation = new(new floatQ(0f, 0f, 0f, 0f));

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
        dictionary.Add("Weight", Weight.Save(control));
        dictionary.Add("RestPosition", RestPosition.Save(control));
        dictionary.Add("RestRotation", RestRotation.Save(control));
        return dictionary;
    }

    public override void Load(DataTreeNode node, LoadControl control)
    {
        if (node is not DataTreeDictionary dictionary)
            return;
        if (dictionary.TryGetNode("Bone") is { } bone)
            Bone.Load(bone, control);
        if (dictionary.TryGetNode("Weight") is { } weight)
            Weight.Load(weight, control);
        if (dictionary.TryGetNode("RestPosition") is { } position)
            RestPosition.Load(position, control);
        if (dictionary.TryGetNode("RestRotation") is { } rotation)
            RestRotation.Load(rotation, control);
    }

    public override object? GetValueAsObject() => Bone.Target;

    // stores where the bone sits now as the pose it goes back to
    public void TakeRest()
    {
        if (Bone.Target is not { IsDestroyed: false } bone)
            return;
        RestPosition.Value = bone.LocalPosition.Value;
        RestRotation.Value = bone.LocalRotation.Value;
    }
}
