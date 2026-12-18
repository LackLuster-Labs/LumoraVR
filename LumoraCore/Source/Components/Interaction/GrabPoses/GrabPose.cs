// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using Lumora.Core.Input;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Persistence;
using Lumora.Script;

namespace Lumora.Core.Components.Interaction;

// one way a hand holds an item. the place is the knuckle of the middle finger in the items space with the hands own
// axes, +Z along the fingers and +Y out of the back, so a big and a small hand both close on the same spot -xlinka
public sealed class GrabPose : SyncElement, ISyncMemberCopy
{
    public override SyncMemberType MemberType => SyncMemberType.Object;

    public const float DefaultBlendTime = 0.15f;

    public readonly Sync<string> Label = new(string.Empty);

    public readonly Sync<GrabPoseSide> Hand = new();

    public readonly Sync<GrabPoseMirror> MirrorAcross = new();

    // off only poses the fingers, the hand stays where it is held
    public readonly Sync<bool> PlacesHand = new(true);

    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float3> Position = new();

    public readonly Sync<floatQ> Rotation = new(floatQ.Identity);

    // degrees, the default is a loose half closed hand
    public readonly GrabFinger Thumb = new(new float3(5f, 20f, 15f), 30f);
    public readonly GrabFinger Index = new(new float3(30f, 32f, 18f), 0f);
    public readonly GrabFinger Middle = new(new float3(33f, 35f, 20f), 0f);
    public readonly GrabFinger Ring = new(new float3(35f, 37f, 22f), 0f);
    public readonly GrabFinger Pinky = new(new float3(37f, 38f, 22f), 0f);

    [Quantity(typeof(TimeKind))]
    public readonly Sync<float> BlendTime = new(DefaultBlendTime);

    public readonly Sync<bool> UseGroups = new(true);

    // no sliding while both ranges are empty
    public readonly Sync<float3> SlideAxis = new(float3.Up);

    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float3> SlideCentre = new();

    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> SlideMin = new();

    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> SlideMax = new();

    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> TurnMin = new();

    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> TurnMax = new();

    public readonly Sync<GrabPoseSlide> SlideWhen = new();

    // what the hand turns round, through SlideCentre. zero turns round the slide axis, as every pose made before had it
    public readonly Sync<float3> TurnAxis = new();

    public GrabFinger Finger(FingerType finger) => finger switch
    {
        FingerType.Thumb => Thumb,
        FingerType.Index => Index,
        FingerType.Middle => Middle,
        FingerType.Ring => Ring,
        _ => Pinky,
    };

    public bool Fits(Chirality side) => Hand.Value switch
    {
        GrabPoseSide.Left => side == Chirality.Left,
        GrabPoseSide.Right => side == Chirality.Right,
        _ => side is Chirality.Left or Chirality.Right,
    };

    public Chirality MadeFor => Hand.Value == GrabPoseSide.Left ? Chirality.Left : Chirality.Right;

    public bool Slides => SlideMax.Value > SlideMin.Value || TurnMax.Value > TurnMin.Value;

    public bool SlidesAlong => SlideMax.Value > SlideMin.Value;

    public bool TurnsRound => TurnMax.Value > TurnMin.Value;

    private IEnumerable<(string Key, SyncElement Member)> Parts()
    {
        yield return ("Label", Label);
        yield return ("Hand", Hand);
        yield return ("MirrorAcross", MirrorAcross);
        yield return ("PlacesHand", PlacesHand);
        yield return ("Position", Position);
        yield return ("Rotation", Rotation);
        yield return ("Thumb", Thumb);
        yield return ("Index", Index);
        yield return ("Middle", Middle);
        yield return ("Ring", Ring);
        yield return ("Pinky", Pinky);
        yield return ("BlendTime", BlendTime);
        yield return ("UseGroups", UseGroups);
        yield return ("SlideAxis", SlideAxis);
        yield return ("SlideCentre", SlideCentre);
        yield return ("SlideMin", SlideMin);
        yield return ("SlideMax", SlideMax);
        yield return ("TurnMin", TurnMin);
        yield return ("TurnMax", TurnMax);
        yield return ("SlideWhen", SlideWhen);
        yield return ("TurnAxis", TurnAxis);
    }

    internal IEnumerable<IField> Fields()
    {
        foreach (var (_, member) in Parts())
        {
            if (member is GrabFinger finger)
            {
                yield return finger.Posed;
                yield return finger.Bend;
                yield return finger.Spread;
                yield return finger.Twist;
            }
            else if (member is IField field)
                yield return field;
        }
    }

    public override void Initialize(World world, IWorldElement? parent)
    {
        base.Initialize(world, parent);
        SyncMemberDiscovery.DiscoverAndInitializeSyncMembers(this, world, this);
    }

    public void CopyFromSource(ISyncMember source, Action<ISyncMember, ISyncMember> copyChild)
    {
        if (source is not GrabPose other || ReferenceEquals(other, this))
            return;
        using var theirs = other.Parts().GetEnumerator();
        foreach (var (_, member) in Parts())
        {
            if (theirs.MoveNext())
                copyChild(theirs.Current.Member, member);
        }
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

    public override object? GetValueAsObject() => Label.Value;
}
