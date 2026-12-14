// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Persistence;

namespace Lumora.Core.Components.Utility;

public sealed class PointSpace : SyncElement, ISyncMemberCopy
{
    public override SyncMemberType MemberType => SyncMemberType.Object;

    public readonly SyncRef<Slot> Origin = new();
    public readonly Sync<bool> UseParent = new();
    public readonly Sync<PointSpaceFallback> Fallback = new(PointSpaceFallback.World);
    public readonly SyncRef<PointSpace> Override = new();

    public override void Initialize(World world, IWorldElement? parent)
    {
        base.Initialize(world, parent);
        SyncMemberDiscovery.DiscoverAndInitializeSyncMembers(this, world, this);
    }

    public Slot? Resolve()
    {
        PointSpace chosen = this;
        PointSpace? slow = this, fast = this;
        while (Next(chosen) is { } next)
        {
            chosen = next;
            slow = Next(slow);
            fast = Next(Next(fast));
            // a broken override chain falls back to this record's own space - xlinka
            if (fast != null && ReferenceEquals(slow, fast))
                return ResolveOwn();
        }
        return chosen.ResolveOwn();
    }

    private static PointSpace? Next(PointSpace? space)
        => space?.Override.Target is { IsDestroyed: false } next ? next : null;

    private Slot? ResolveOwn()
    {
        var origin = Origin.Target;
        if (origin == null || origin.IsDestroyed)
        {
            var user = World?.LocalUser?.Root is { IsDestroyed: false } root ? root.Slot : null;
            origin = Fallback.Value switch
            {
                PointSpaceFallback.LocalUserParent => user?.Parent,
                PointSpaceFallback.LocalUser => user,
                _ => null,
            };
        }
        if (origin == null || origin.IsDestroyed)
            return null;
        var resolved = UseParent.Value ? origin.Parent : origin;
        return resolved is { IsDestroyed: false } ? resolved : null;
    }

    public float3 ToGlobal(float3 point) => Resolve() is { } origin ? origin.LocalPointToGlobal(point) : point;

    public void CopyFromSource(ISyncMember source, Action<ISyncMember, ISyncMember> copyChild)
    {
        if (source is not PointSpace other || ReferenceEquals(other, this))
            return;
        copyChild(other.Origin, Origin);
        copyChild(other.UseParent, UseParent);
        copyChild(other.Fallback, Fallback);
        copyChild(other.Override, Override);
    }

    protected override void InternalEncodeFull(BinaryWriter writer, BinaryMessageBatch outboundMessage) { }
    protected override void InternalDecodeFull(BinaryReader reader, BinaryMessageBatch inboundMessage) { }
    protected override void InternalEncodeDelta(BinaryWriter writer, BinaryMessageBatch outboundMessage) { }
    protected override void InternalDecodeDelta(BinaryReader reader, BinaryMessageBatch inboundMessage) { }
    protected override void InternalClearDirty() { }

    public override DataTreeNode Save(SaveControl control)
    {
        var data = new DataTreeDictionary();
        data.Add(nameof(Origin), Origin.Save(control));
        data.Add(nameof(UseParent), UseParent.Save(control));
        data.Add(nameof(Fallback), Fallback.Save(control));
        data.Add(nameof(Override), Override.Save(control));
        return data;
    }

    public override void Load(DataTreeNode node, LoadControl control)
    {
        if (node is not DataTreeDictionary data)
            return;
        if (data.TryGetNode(nameof(Origin)) is { } origin)
            Origin.Load(origin, control);
        if (data.TryGetNode(nameof(UseParent)) is { } parent)
            UseParent.Load(parent, control);
        if (data.TryGetNode(nameof(Fallback)) is { } fallback)
            Fallback.Load(fallback, control);
        if (data.TryGetNode(nameof(Override)) is { } redirect)
            Override.Load(redirect, control);
    }

    public override object? GetValueAsObject() => Resolve();
}
