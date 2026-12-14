// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Persistence;
using Lumora.Script;

namespace Lumora.Core.Components.Avatar;

public sealed class EyeGazeBone : SyncElement, ISyncMemberCopy
{
    public override SyncMemberType MemberType => SyncMemberType.Object;

    public readonly SyncRef<Slot> Eye = new();
    public readonly Sync<bool> Pivot = new();
    public readonly Sync<floatQ> Rest = new(new floatQ(0f, 0f, 0f, 0f));
    // x up y down z left w right with zero using the driver's limits - xlinka
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float4> Limits = new();
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> MaxSwing = new(-1f);
    public readonly Sync<float> MotionScale = new(1f);
    public readonly Sync<float> MotionExponent = new(1f);

    internal Slot? PendingEye, DrivenEye, RestEye, RestParent;
    internal bool RestPivot, RestKnown;
    internal floatQ FoundRest = floatQ.Identity, AppliedRest = floatQ.Identity, StoredFallback;
    internal float RestRecheck;
    internal int RestTries;

    public override void Initialize(World world, IWorldElement? parent)
    {
        base.Initialize(world, parent);
        SyncMemberDiscovery.DiscoverAndInitializeSyncMembers(this, world, this);
    }

    public void CopyFromSource(ISyncMember source, Action<ISyncMember, ISyncMember> copyChild)
    {
        if (source is not EyeGazeBone other || ReferenceEquals(other, this))
            return;
        copyChild(other.Eye, Eye);
        copyChild(other.Pivot, Pivot);
        copyChild(other.Rest, Rest);
        copyChild(other.Limits, Limits);
        copyChild(other.MaxSwing, MaxSwing);
        copyChild(other.MotionScale, MotionScale);
        copyChild(other.MotionExponent, MotionExponent);
    }

    protected override void InternalEncodeFull(BinaryWriter writer, BinaryMessageBatch outboundMessage) { }
    protected override void InternalDecodeFull(BinaryReader reader, BinaryMessageBatch inboundMessage) { }
    protected override void InternalEncodeDelta(BinaryWriter writer, BinaryMessageBatch outboundMessage) { }
    protected override void InternalDecodeDelta(BinaryReader reader, BinaryMessageBatch inboundMessage) { }
    protected override void InternalClearDirty() { }

    public override DataTreeNode Save(SaveControl control)
    {
        var dictionary = new DataTreeDictionary();
        dictionary.Add("Eye", Eye.Save(control));
        dictionary.Add("Pivot", Pivot.Save(control));
        dictionary.Add("Rest", Rest.Save(control));
        dictionary.Add("Limits", Limits.Save(control));
        dictionary.Add("MaxSwing", MaxSwing.Save(control));
        dictionary.Add("MotionScale", MotionScale.Save(control));
        dictionary.Add("MotionExponent", MotionExponent.Save(control));
        return dictionary;
    }

    public override void Load(DataTreeNode node, LoadControl control)
    {
        if (node is not DataTreeDictionary dictionary)
            return;
        if (dictionary.TryGetNode("Eye") is { } eye)
            Eye.Load(eye, control);
        if (dictionary.TryGetNode("Pivot") is { } pivot)
            Pivot.Load(pivot, control);
        if (dictionary.TryGetNode("Rest") is { } rest)
            Rest.Load(rest, control);
        if (dictionary.TryGetNode("Limits") is { } limits)
            Limits.Load(limits, control);
        if (dictionary.TryGetNode("MaxSwing") is { } maxSwing)
            MaxSwing.Load(maxSwing, control);
        if (dictionary.TryGetNode("MotionScale") is { } motionScale)
            MotionScale.Load(motionScale, control);
        if (dictionary.TryGetNode("MotionExponent") is { } motionExponent)
            MotionExponent.Load(motionExponent, control);
    }

    public override object? GetValueAsObject() => Eye.Target;
}
