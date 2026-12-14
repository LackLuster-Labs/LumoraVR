// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using Lumora.Core.Networking;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Persistence;

// DOES NOT REPLICATE, on purpose. empty encode/decode, peers copy stays empty. preservation is local-file only -xlinka
public sealed class SyncRawData : SyncElement, ISyncMemberCopy
{
    private DataTreeNode? _node;

    public override SyncMemberType MemberType => SyncMemberType.Object;

    public DataTreeNode? Node => _node;

    public bool IsEmpty => _node == null;

    public void SetNode(DataTreeNode? node) => _node = node;

    protected override void InternalEncodeFull(BinaryWriter writer, BinaryMessageBatch outboundMessage) { }
    protected override void InternalDecodeFull(BinaryReader reader, BinaryMessageBatch inboundMessage) { }
    protected override void InternalEncodeDelta(BinaryWriter writer, BinaryMessageBatch outboundMessage) { }
    protected override void InternalDecodeDelta(BinaryReader reader, BinaryMessageBatch inboundMessage) { }
    protected override void InternalClearDirty() { }

    // null payload still writes a node, a missing member means a build before this member existed, not empty
    public override DataTreeNode Save(SaveControl control)
        => _node ?? new DataTreeValue((IConvertible?)null);

    public override void Load(DataTreeNode node, LoadControl control)
        => _node = node is DataTreeValue { IsNull: true } ? null : node;

    // the node is read-only, clones share it, no deep copy of what can be a component's whole member set
    public void CopyFromSource(ISyncMember source, Action<ISyncMember, ISyncMember> copyChild)
    {
        if (source is SyncRawData other && !ReferenceEquals(other, this))
            _node = other._node;
    }

    public override object? GetValueAsObject() => _node;

    public override string ToString() => _node == null ? "<empty>" : $"raw {_node.NodeType}";
}
