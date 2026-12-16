// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Persistence;
using Lumora.Script;

namespace Lumora.Core.Components.Interaction;

// one finger of a grab pose, degrees off a flat open hand. bend runs knuckle, middle, tip, a thumb starts at the joint
// off the wrist. spread fans away from the middle finger and takes the thumb round in front of the palm -xlinka
public sealed class GrabFinger : SyncElement, ISyncMemberCopy
{
    public override SyncMemberType MemberType => SyncMemberType.Object;

    // off leaves this finger to whatever poses it already
    public readonly Sync<bool> Posed = new(true);

    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float3> Bend;

    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> Spread;

    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> Twist = new();

    public GrabFinger() : this(float3.Zero, 0f) { }

    public GrabFinger(float3 bend, float spread)
    {
        Bend = new Sync<float3>(bend);
        Spread = new Sync<float>(spread);
    }

    private IEnumerable<(string Key, SyncElement Member)> Parts()
    {
        yield return ("Posed", Posed);
        yield return ("Bend", Bend);
        yield return ("Spread", Spread);
        yield return ("Twist", Twist);
    }

    public override void Initialize(World world, IWorldElement? parent)
    {
        base.Initialize(world, parent);
        SyncMemberDiscovery.DiscoverAndInitializeSyncMembers(this, world, this);
    }

    public void CopyFromSource(ISyncMember source, Action<ISyncMember, ISyncMember> copyChild)
    {
        if (source is not GrabFinger other || ReferenceEquals(other, this))
            return;
        copyChild(other.Posed, Posed);
        copyChild(other.Bend, Bend);
        copyChild(other.Spread, Spread);
        copyChild(other.Twist, Twist);
    }

    protected override void InternalEncodeFull(BinaryWriter writer, BinaryMessageBatch outboundMessage) { }
    protected override void InternalDecodeFull(BinaryReader reader, BinaryMessageBatch inboundMessage) { }
    protected override void InternalEncodeDelta(BinaryWriter writer, BinaryMessageBatch outboundMessage) { }
    protected override void InternalDecodeDelta(BinaryReader reader, BinaryMessageBatch inboundMessage) { }
    protected override void InternalClearDirty() { }

    public override DataTreeNode Save(SaveControl control)
    {
        var dictionary = new DataTreeDictionary();
        foreach (var (key, member) in Parts())
            dictionary.Add(key, member.Save(control));
        return dictionary;
    }

    public override void Load(DataTreeNode node, LoadControl control)
    {
        if (node is not DataTreeDictionary dictionary)
            return;
        foreach (var (key, member) in Parts())
        {
            if (dictionary.TryGetNode(key) is { } child)
                member.Load(child, control);
        }
    }

    public override object? GetValueAsObject() => Bend.Value;
}
