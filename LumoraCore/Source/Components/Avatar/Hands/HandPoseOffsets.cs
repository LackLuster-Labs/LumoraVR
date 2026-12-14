// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using Lumora.Core.Input;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Persistence;
using Lumora.Script;

namespace Lumora.Core.Components.Avatar;

// degrees. curl adds the same bend at every joint of the finger, splay turns it at the knuckle
// nested so a modifier carries one per side
public sealed class HandPoseOffsets : SyncElement
{
    public override SyncMemberType MemberType => SyncMemberType.Object;

    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> ThumbCurl = new();
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> IndexCurl = new();
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> MiddleCurl = new();
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> RingCurl = new();
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> PinkyCurl = new();
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> ThumbSplay = new();
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> IndexSplay = new();
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> MiddleSplay = new();
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> RingSplay = new();
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> PinkySplay = new();

    public override void Initialize(World world, IWorldElement? parent)
    {
        base.Initialize(world, parent);
        SyncMemberDiscovery.DiscoverAndInitializeSyncMembers(this, world, this);
    }

    public void Apply(floatQ[] hierarchyRotations)
    {
        const float toRadians = MathF.PI / 180f;
        HandPoseHelper.ModifyPose(hierarchyRotations,
            ThumbCurl.Value * toRadians, IndexCurl.Value * toRadians, MiddleCurl.Value * toRadians,
            RingCurl.Value * toRadians, PinkyCurl.Value * toRadians,
            ThumbSplay.Value * toRadians, IndexSplay.Value * toRadians, MiddleSplay.Value * toRadians,
            RingSplay.Value * toRadians, PinkySplay.Value * toRadians);
    }

    protected override void InternalEncodeFull(BinaryWriter writer, BinaryMessageBatch outboundMessage) { }
    protected override void InternalDecodeFull(BinaryReader reader, BinaryMessageBatch inboundMessage) { }
    protected override void InternalEncodeDelta(BinaryWriter writer, BinaryMessageBatch outboundMessage) { }
    protected override void InternalDecodeDelta(BinaryReader reader, BinaryMessageBatch inboundMessage) { }
    protected override void InternalClearDirty() { }

    public override DataTreeNode Save(SaveControl control)
    {
        var dictionary = new DataTreeDictionary();
        dictionary.Add("ThumbCurl", ThumbCurl.Save(control));
        dictionary.Add("IndexCurl", IndexCurl.Save(control));
        dictionary.Add("MiddleCurl", MiddleCurl.Save(control));
        dictionary.Add("RingCurl", RingCurl.Save(control));
        dictionary.Add("PinkyCurl", PinkyCurl.Save(control));
        dictionary.Add("ThumbSplay", ThumbSplay.Save(control));
        dictionary.Add("IndexSplay", IndexSplay.Save(control));
        dictionary.Add("MiddleSplay", MiddleSplay.Save(control));
        dictionary.Add("RingSplay", RingSplay.Save(control));
        dictionary.Add("PinkySplay", PinkySplay.Save(control));
        return dictionary;
    }

    public override void Load(DataTreeNode node, LoadControl control)
    {
        if (node is not DataTreeDictionary dictionary)
            return;
        LoadMember(dictionary, "ThumbCurl", ThumbCurl, control);
        LoadMember(dictionary, "IndexCurl", IndexCurl, control);
        LoadMember(dictionary, "MiddleCurl", MiddleCurl, control);
        LoadMember(dictionary, "RingCurl", RingCurl, control);
        LoadMember(dictionary, "PinkyCurl", PinkyCurl, control);
        LoadMember(dictionary, "ThumbSplay", ThumbSplay, control);
        LoadMember(dictionary, "IndexSplay", IndexSplay, control);
        LoadMember(dictionary, "MiddleSplay", MiddleSplay, control);
        LoadMember(dictionary, "RingSplay", RingSplay, control);
        LoadMember(dictionary, "PinkySplay", PinkySplay, control);
    }

    public override object? GetValueAsObject() => null;

    private static void LoadMember(DataTreeDictionary dictionary, string name, SyncElement member, LoadControl control)
    {
        if (dictionary.TryGetNode(name) is { } child)
            member.Load(child, control);
    }
}
