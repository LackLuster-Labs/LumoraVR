// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Persistence;

namespace Lumora.Core.Components;

public sealed class MeshBoneBinding : SyncElement, ISyncMemberCopy
{
    public override SyncMemberType MemberType => SyncMemberType.Object;
    public readonly Sync<string> SourceName = new("");
    public readonly SyncRef<Slot> Bone = new();
    public readonly Sync<float4x4> Correction = new(float4x4.Identity);

    public override void Initialize(World world, IWorldElement? parent)
    {
        base.Initialize(world, parent);
        SyncMemberDiscovery.DiscoverAndInitializeSyncMembers(this, world, this);
    }

    public void CopyFromSource(ISyncMember source, Action<ISyncMember, ISyncMember> copyChild)
    {
        if (source is not MeshBoneBinding other || ReferenceEquals(other, this))
            return;
        copyChild(other.SourceName, SourceName);
        copyChild(other.Bone, Bone);
        copyChild(other.Correction, Correction);
    }

    protected override void InternalEncodeFull(BinaryWriter writer, BinaryMessageBatch outboundMessage) { }
    protected override void InternalDecodeFull(BinaryReader reader, BinaryMessageBatch inboundMessage) { }
    protected override void InternalEncodeDelta(BinaryWriter writer, BinaryMessageBatch outboundMessage) { }
    protected override void InternalDecodeDelta(BinaryReader reader, BinaryMessageBatch inboundMessage) { }
    protected override void InternalClearDirty() { }

    public override DataTreeNode Save(SaveControl control)
    {
        var saved = new DataTreeDictionary();
        saved.Add("SourceName", SourceName.Save(control));
        saved.Add("Bone", Bone.Save(control));
        saved.Add("Correction", Correction.Save(control));
        return saved;
    }

    public override void Load(DataTreeNode node, LoadControl control)
    {
        if (node is not DataTreeDictionary saved)
            return;
        if (saved.TryGetNode("SourceName") is { } name)
            SourceName.Load(name, control);
        if (saved.TryGetNode("Bone") is { } bone)
            Bone.Load(bone, control);
        if (saved.TryGetNode("Correction") is { } correction)
            Correction.Load(correction, control);
    }

    public override object? GetValueAsObject() => Bone.Target;
}
