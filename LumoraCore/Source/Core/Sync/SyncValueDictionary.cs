// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Lumora.Core.Networking;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Persistence;

namespace Lumora.Core;

// values stored inline. for keyed sub-elements use SyncElementDictionary
public class SyncValueDictionary<TKey, TValue> : ConflictingSyncElement, IEnumerable<KeyValuePair<TKey, TValue>>, ISyncMemberCopy, IChangeable
    where TKey : notnull
{
    private const byte OpSet = 0;
    private const byte OpRemove = 1;
    private const byte OpClear = 2;

    private struct DictOp
    {
        public byte Type;
        public TKey Key;
        public TValue Value;
    }

    private readonly Dictionary<TKey, TValue> _dict = new();
    private List<DictOp>? _pendingOps;

    public int Count
    {
        get
        {
            AuthorizeDataModelAccess(DataModelPermissionAction.Read | DataModelPermissionAction.CollectionEnumerate, DataModelPermissionSurface.Dictionary);
            return _dict.Count;
        }
    }
    public IEnumerable<TKey> Keys => EnumerateKeys();
    public IEnumerable<TValue> Values => EnumerateValues();

    public event Action<SyncValueDictionary<TKey, TValue>>? OnChanged;

    // untyped change event for the inspector rows
    public event Action<IChangeable>? Changed;

    private void NotifyChanged()
    {
        OnChanged?.Invoke(this);
        Changed?.Invoke(this);
    }
    public event Action<TKey, TValue>? OnKeyChanged;
    public event Action<TKey>? OnKeyRemoved;

    public TValue this[TKey key]
    {
        get
        {
            AuthorizeDataModelAccess(DataModelPermissionAction.Read, DataModelPermissionSurface.Dictionary, key: key);
            return _dict[key];
        }
        set => SetKey(key, value);
    }

    public void Add(TKey key, TValue value)
    {
        if (!AuthorizeDataModelMutation(DataModelPermissionAction.Write | DataModelPermissionAction.CollectionAdd, DataModelPermissionSurface.Dictionary, key: key))
            return;
        if (!BeginModification()) return;
        // listeners are component code and can throw any time. unwound by hand, a throw left the dictionary blocked
        // one level
        // deep and every later write got refused, fun -xlinka
        try
        {
            _dict.Add(key, value);
            (_pendingOps ??= new List<DictOp>()).Add(new DictOp { Type = OpSet, Key = key, Value = value });
            InvalidateSyncElement();
            BlockModification();
            try
            {
                OnKeyChanged?.Invoke(key, value);
                NotifyChanged();
            }
            finally
            {
                UnblockModification();
            }
        }
        finally
        {
            EndModification();
        }
    }

    public bool TryAdd(TKey key, TValue value)
    {
        if (_dict.ContainsKey(key)) return false;
        Add(key, value);
        return true;
    }

    public bool Remove(TKey key)
    {
        if (!_dict.ContainsKey(key)) return false;
        if (!AuthorizeDataModelMutation(DataModelPermissionAction.Write | DataModelPermissionAction.CollectionRemove, DataModelPermissionSurface.Dictionary, key: key))
            return false;
        if (!BeginModification()) return false;
        try
        {
            _dict.Remove(key);
            (_pendingOps ??= new List<DictOp>()).Add(new DictOp { Type = OpRemove, Key = key });
            InvalidateSyncElement();
            BlockModification();
            try
            {
                OnKeyRemoved?.Invoke(key);
                NotifyChanged();
            }
            finally
            {
                UnblockModification();
            }
        }
        finally
        {
            EndModification();
        }
        return true;
    }

    public bool ContainsKey(TKey key)
    {
        AuthorizeDataModelAccess(DataModelPermissionAction.Read, DataModelPermissionSurface.Dictionary, key: key);
        return _dict.ContainsKey(key);
    }

    public bool ContainsValue(TValue value)
    {
        AuthorizeDataModelAccess(DataModelPermissionAction.Read | DataModelPermissionAction.CollectionEnumerate, DataModelPermissionSurface.Dictionary, key: value);
        return _dict.ContainsValue(value);
    }

    public bool TryGetValue(TKey key, out TValue value)
    {
        AuthorizeDataModelAccess(DataModelPermissionAction.Read, DataModelPermissionSurface.Dictionary, key: key);
        if (_dict.TryGetValue(key, out var found))
        {
            value = found;
            return true;
        }
        value = default!;
        return false;
    }

    public TValue GetValueOrDefault(TKey key, TValue defaultValue = default!)
    {
        AuthorizeDataModelAccess(DataModelPermissionAction.Read, DataModelPermissionSurface.Dictionary, key: key);
        return _dict.TryGetValue(key, out var v) ? v : defaultValue;
    }

    // PERSISTENCE = DataTreeList of { Key, Value } entries, value types through the coder
    public override DataTreeNode Save(SaveControl control)
    {
        var list = new DataTreeList();
        foreach (var pair in this)
        {
            var entry = new DataTreeDictionary();
            entry.Add("Key", DataTreeCoder.Encode(pair.Key));
            entry.Add("Value", DataTreeCoder.Encode(pair.Value));
            list.Add(entry);
        }
        return list;
    }

    public override void Load(DataTreeNode node, LoadControl control)
    {
        if (node is not DataTreeList list)
            return;
        Clear();
        foreach (var child in list.Children)
        {
            if (child is not DataTreeDictionary entry)
                continue;
            var key = DataTreeCoder.Decode<TKey>(entry["Key"]);
            var value = DataTreeCoder.Decode<TValue>(entry["Value"]);
            Add(key, value);
        }
    }

    public void Clear()
    {
        if (_dict.Count == 0) return;
        if (!AuthorizeDataModelMutation(DataModelPermissionAction.Write | DataModelPermissionAction.CollectionClear, DataModelPermissionSurface.Dictionary))
            return;
        if (!BeginModification()) return;
        try
        {
            _dict.Clear();
            _pendingOps?.Clear();
            (_pendingOps ??= new List<DictOp>()).Add(new DictOp { Type = OpClear });
            InvalidateSyncElement();
            BlockModification();
            try
            {
                NotifyChanged();
            }
            finally
            {
                UnblockModification();
            }
        }
        finally
        {
            EndModification();
        }
    }

    // raw key/value pairs, no sync member, so the duplication walk cant reach them and a copy comes out empty
    public void CopyFromSource(ISyncMember source, Action<ISyncMember, ISyncMember> copyChild)
    {
        if (source is not SyncValueDictionary<TKey, TValue> other || ReferenceEquals(other, this))
            return;
        Clear();
        foreach (var pair in other._dict)
            Add(pair.Key, pair.Value);
    }

    private void SetKey(TKey key, TValue value)
    {
        var action = _dict.ContainsKey(key) ? DataModelPermissionAction.CollectionSet : DataModelPermissionAction.CollectionAdd;
        if (!AuthorizeDataModelMutation(DataModelPermissionAction.Write | action, DataModelPermissionSurface.Dictionary, key: key))
            return;
        if (!BeginModification()) return;
        try
        {
            _dict[key] = value;
            (_pendingOps ??= new List<DictOp>()).Add(new DictOp { Type = OpSet, Key = key, Value = value });
            InvalidateSyncElement();
            BlockModification();
            try
            {
                OnKeyChanged?.Invoke(key, value);
                NotifyChanged();
            }
            finally
            {
                UnblockModification();
            }
        }
        finally
        {
            EndModification();
        }
    }

    protected override void InternalEncodeFull(BinaryWriter writer, BinaryMessageBatch outboundMessage)
    {
        writer.Write7BitEncoded((ulong)_dict.Count);
        foreach (var kv in _dict)
        {
            SyncCoder.Encode(writer, kv.Key);
            SyncCoder.Encode(writer, kv.Value);
        }
    }

    protected override void InternalDecodeFull(BinaryReader reader, BinaryMessageBatch inboundMessage)
    {
        _dict.Clear();
        int count = (int)reader.Read7BitEncoded();
        for (int i = 0; i < count; i++)
        {
            var key = SyncCoder.Decode<TKey>(reader);
            var value = SyncCoder.Decode<TValue>(reader);
            _dict[key] = value;
        }
        BlockModification();
        try
        {
            NotifyChanged();
        }
        finally
        {
            UnblockModification();
        }
    }

    protected override void InternalEncodeDelta(BinaryWriter writer, BinaryMessageBatch outboundMessage)
    {
        if (_pendingOps == null || _pendingOps.Count == 0)
        {
            writer.Write(true); // isFull flag
            InternalEncodeFull(writer, outboundMessage);
            return;
        }
        writer.Write(false); // isFull flag
        writer.Write7BitEncoded((ulong)_pendingOps.Count);
        foreach (var op in _pendingOps)
        {
            writer.Write(op.Type);
            if (op.Type == OpSet)
            {
                SyncCoder.Encode(writer, op.Key);
                SyncCoder.Encode(writer, op.Value);
            }
            else if (op.Type == OpRemove)
            {
                SyncCoder.Encode(writer, op.Key);
            }
            // OpClear has no payload
        }
    }

    protected override void InternalDecodeDelta(BinaryReader reader, BinaryMessageBatch inboundMessage)
    {
        bool isFull = reader.ReadBoolean();
        if (isFull)
        {
            InternalDecodeFull(reader, inboundMessage);
            return;
        }
        int opCount = (int)reader.Read7BitEncoded();
        bool anyChanged = false;
        for (int i = 0; i < opCount; i++)
        {
            byte type = reader.ReadByte();
            if (type == OpSet)
            {
                var key = SyncCoder.Decode<TKey>(reader);
                var value = SyncCoder.Decode<TValue>(reader);
                _dict[key] = value;
                BlockModification();
                try
                {
                    OnKeyChanged?.Invoke(key, value);
                }
                finally
                {
                    UnblockModification();
                }
                anyChanged = true;
            }
            else if (type == OpRemove)
            {
                var key = SyncCoder.Decode<TKey>(reader);
                _dict.Remove(key);
                BlockModification();
                try
                {
                    OnKeyRemoved?.Invoke(key);
                }
                finally
                {
                    UnblockModification();
                }
                anyChanged = true;
            }
            else if (type == OpClear)
            {
                _dict.Clear();
                anyChanged = true;
            }
        }
        if (anyChanged)
        {
            BlockModification();
            try
            {
                NotifyChanged();
            }
            finally
            {
                UnblockModification();
            }
        }
    }

    public override MessageValidity Validate(BinaryMessageBatch syncMessage, BinaryReader reader, List<ValidationGroup.Rule> rules)
    {
        var validity = base.Validate(syncMessage, reader, rules);
        if (validity != MessageValidity.Valid || World?.IsAuthority != true)
        {
            return validity;
        }

        long position = reader.BaseStream.CanSeek ? reader.BaseStream.Position : -1;
        try
        {
            bool isFull = reader.ReadBoolean();
            if (isFull)
            {
                int count = (int)reader.Read7BitEncoded();
                for (int i = 0; i < count; i++)
                {
                    var key = SyncCoder.Decode<TKey>(reader);
                    _ = SyncCoder.Decode<TValue>(reader);
                    if (!AuthorizeDataModelMutation(
                            DataModelPermissionAction.Write | DataModelPermissionAction.CollectionSet | DataModelPermissionAction.Replicate,
                            DataModelPermissionSurface.Dictionary,
                            syncMessage.SenderUser,
                            isNetwork: true,
                            key: key,
                            throwOnError: false))
                    {
                        return MessageValidity.Conflict;
                    }
                }
                return MessageValidity.Valid;
            }

            int opCount = (int)reader.Read7BitEncoded();
            for (int i = 0; i < opCount; i++)
            {
                byte type = reader.ReadByte();
                if (type == OpSet)
                {
                    var key = SyncCoder.Decode<TKey>(reader);
                    _ = SyncCoder.Decode<TValue>(reader);
                    if (!AuthorizeDataModelMutation(
                            DataModelPermissionAction.Write | DataModelPermissionAction.CollectionSet | DataModelPermissionAction.Replicate,
                            DataModelPermissionSurface.Dictionary,
                            syncMessage.SenderUser,
                            isNetwork: true,
                            key: key,
                            throwOnError: false))
                    {
                        return MessageValidity.Conflict;
                    }
                }
                else if (type == OpRemove)
                {
                    var key = SyncCoder.Decode<TKey>(reader);
                    if (!AuthorizeDataModelMutation(
                            DataModelPermissionAction.Write | DataModelPermissionAction.CollectionRemove | DataModelPermissionAction.Replicate,
                            DataModelPermissionSurface.Dictionary,
                            syncMessage.SenderUser,
                            isNetwork: true,
                            key: key,
                            throwOnError: false))
                    {
                        return MessageValidity.Conflict;
                    }
                }
                else if (type == OpClear)
                {
                    if (!AuthorizeDataModelMutation(
                            DataModelPermissionAction.Write | DataModelPermissionAction.CollectionClear | DataModelPermissionAction.Replicate,
                            DataModelPermissionSurface.Dictionary,
                            syncMessage.SenderUser,
                            isNetwork: true,
                            throwOnError: false))
                    {
                        return MessageValidity.Conflict;
                    }
                }
                else
                {
                    return MessageValidity.Conflict;
                }
            }

            return MessageValidity.Valid;
        }
        catch
        {
            return MessageValidity.Conflict;
        }
        finally
        {
            if (position >= 0)
            {
                reader.BaseStream.Position = position;
            }
        }
    }

    protected override void InternalClearDirty()
    {
        _pendingOps?.Clear();
    }

    public override object? GetValueAsObject() => null;

    private IEnumerable<TKey> EnumerateKeys()
    {
        AuthorizeDataModelAccess(DataModelPermissionAction.Read | DataModelPermissionAction.CollectionEnumerate, DataModelPermissionSurface.Dictionary);
        foreach (var key in _dict.Keys)
        {
            yield return key;
        }
    }

    private IEnumerable<TValue> EnumerateValues()
    {
        AuthorizeDataModelAccess(DataModelPermissionAction.Read | DataModelPermissionAction.CollectionEnumerate, DataModelPermissionSurface.Dictionary);
        foreach (var value in _dict.Values)
        {
            yield return value;
        }
    }

    public IEnumerator<KeyValuePair<TKey, TValue>> GetEnumerator()
    {
        AuthorizeDataModelAccess(DataModelPermissionAction.Read | DataModelPermissionAction.CollectionEnumerate, DataModelPermissionSurface.Dictionary);
        return _dict.GetEnumerator();
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public override void Dispose()
    {
        OnChanged = null;
        OnKeyChanged = null;
        OnKeyRemoved = null;
        _dict.Clear();
        _pendingOps?.Clear();
        _pendingOps = null;
        base.Dispose();
    }
}
