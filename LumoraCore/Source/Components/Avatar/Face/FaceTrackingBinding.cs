// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Persistence;

namespace Lumora.Core.Components.Avatar;

public sealed class FaceTrackingBinding : SyncElement, ISyncMemberCopy
{
    public override SyncMemberType MemberType => SyncMemberType.Object;

    public readonly Sync<bool> Enabled = new(true);
    public readonly SyncRef<IField<float>> Target = new();
    public readonly Sync<FaceExpression> Expression = new();
    public readonly Sync<float> Min = new(0f);
    public readonly Sync<float> Max = new(1f);

    public override void Initialize(World world, IWorldElement? parent)
    {
        base.Initialize(world, parent);
        SyncMemberDiscovery.DiscoverAndInitializeSyncMembers(this, world, this);
    }

    public void CopyFromSource(ISyncMember source, Action<ISyncMember, ISyncMember> copyChild)
    {
        if (source is not FaceTrackingBinding other || ReferenceEquals(other, this))
            return;
        copyChild(other.Enabled, Enabled);
        copyChild(other.Target, Target);
        copyChild(other.Expression, Expression);
        copyChild(other.Min, Min);
        copyChild(other.Max, Max);
    }

    protected override void InternalEncodeFull(BinaryWriter writer, BinaryMessageBatch outboundMessage) { }
    protected override void InternalDecodeFull(BinaryReader reader, BinaryMessageBatch inboundMessage) { }
    protected override void InternalEncodeDelta(BinaryWriter writer, BinaryMessageBatch outboundMessage) { }
    protected override void InternalDecodeDelta(BinaryReader reader, BinaryMessageBatch inboundMessage) { }
    protected override void InternalClearDirty() { }

    public override DataTreeNode Save(SaveControl control)
    {
        var dictionary = new DataTreeDictionary();
        dictionary.Add("Enabled", Enabled.Save(control));
        dictionary.Add("Target", Target.Save(control));
        dictionary.Add("Expression", Expression.Save(control));
        dictionary.Add("Min", Min.Save(control));
        dictionary.Add("Max", Max.Save(control));
        return dictionary;
    }

    public override void Load(DataTreeNode node, LoadControl control)
    {
        if (node is not DataTreeDictionary dictionary)
            return;
        if (dictionary.TryGetNode("Enabled") is { } enabled)
            Enabled.Load(enabled, control);
        if (dictionary.TryGetNode("Target") is { } target)
            Target.Load(target, control);
        if (dictionary.TryGetNode("Expression") is { } expression)
            Expression.Load(expression, control);
        if (dictionary.TryGetNode("Min") is { } min)
            Min.Load(min, control);
        if (dictionary.TryGetNode("Max") is { } max)
            Max.Load(max, control);
    }

    public override object? GetValueAsObject() => Target.Target;
}
