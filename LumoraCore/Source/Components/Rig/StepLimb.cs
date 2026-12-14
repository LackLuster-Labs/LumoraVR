// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.IO;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Persistence;
using Lumora.Script;

namespace Lumora.Core.Components.Rig;

// StepRig.Limbs order: left arm, right arm, left leg, right leg.
public sealed class StepLimb : SyncElement
{
    public override SyncMemberType MemberType => SyncMemberType.Object;

    public readonly SyncRef<Slot> Target = new();

    public readonly SyncRef<Slot> BendGoal = new();

    public readonly Sync<float> PositionWeight = new(0f);

    public readonly Sync<float> RotationWeight = new(0f);

    public readonly Sync<float> BendGoalWeight = new(0f);

    // turns the bend plane about the limbs own line
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> Swivel = new(0f);

    // legs only, how far the knee follows the foot target turn over the pelvis turn
    public readonly Sync<float> BendToTarget = new(0.5f);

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
        dictionary.Add("Target", Target.Save(control));
        dictionary.Add("BendGoal", BendGoal.Save(control));
        dictionary.Add("PositionWeight", PositionWeight.Save(control));
        dictionary.Add("RotationWeight", RotationWeight.Save(control));
        dictionary.Add("BendGoalWeight", BendGoalWeight.Save(control));
        dictionary.Add("Swivel", Swivel.Save(control));
        dictionary.Add("BendToTarget", BendToTarget.Save(control));
        return dictionary;
    }

    public override void Load(DataTreeNode node, LoadControl control)
    {
        if (node is not DataTreeDictionary dictionary)
            return;
        if (dictionary.TryGetNode("Target") is { } target)
            Target.Load(target, control);
        if (dictionary.TryGetNode("BendGoal") is { } bendGoal)
            BendGoal.Load(bendGoal, control);
        if (dictionary.TryGetNode("PositionWeight") is { } position)
            PositionWeight.Load(position, control);
        if (dictionary.TryGetNode("RotationWeight") is { } rotation)
            RotationWeight.Load(rotation, control);
        if (dictionary.TryGetNode("BendGoalWeight") is { } bend)
            BendGoalWeight.Load(bend, control);
        if (dictionary.TryGetNode("Swivel") is { } swivel)
            Swivel.Load(swivel, control);
        if (dictionary.TryGetNode("BendToTarget") is { } toTarget)
            BendToTarget.Load(toTarget, control);
    }

    public override object? GetValueAsObject() => Target.Target;
}
