// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Lumora.Core;
using Lumora.Core.Logging;
using Lumora.Core.Networking;
using Lumora.Core.Persistence;

namespace Lumora.Core.Networking.Sync;

public delegate void SyncDictionaryElementEvent<K, T>(K key, T element, SyncElementDictionary<K, T> dictionary)
    where K : notnull
    where T : SyncElement, new();

public delegate void SyncDictionaryEvent<K, T>(SyncElementDictionary<K, T> dictionary)
    where K : notnull
    where T : SyncElement, new();

public interface ISyncDictionary
{
    IEnumerable Values { get; }
    IEnumerable<KeyValuePair<object, SyncElement>> BoxedEntries { get; }
}

// plain value types go in SyncValueDictionary
public class SyncElementDictionary<K, T> : ConflictingSyncElement, IEnumerable<KeyValuePair<K, T>>, ISyncDictionary, ISyncMemberCopy
    where K : notnull
    where T : SyncElement, new()
{
    public override SyncMemberType MemberType => SyncMemberType.Dictionary;
    private Dictionary<K, T> _elements;
    private bool _wasCleared;
    private Dictionary<K, T> _addedElements = null!;
    private HashSet<K> _removedElements = null!;

    public int Count
    {
        get
        {
            AuthorizeDataModelAccess(DataModelPermissionAction.Read | DataModelPermissionAction.CollectionEnumerate, DataModelPermissionSurface.Dictionary);
            return _elements.Count;
        }
    }

    IEnumerable ISyncDictionary.Values
    {
        get
        {
            AuthorizeDataModelAccess(DataModelPermissionAction.Read | DataModelPermissionAction.CollectionEnumerate, DataModelPermissionSurface.Dictionary);
            return _elements.Values;
        }
    }

    IEnumerable<KeyValuePair<object, SyncElement>> ISyncDictionary.BoxedEntries
    {
        get
        {
            AuthorizeDataModelAccess(DataModelPermissionAction.Read | DataModelPermissionAction.CollectionEnumerate, DataModelPermissionSurface.Dictionary);
            foreach (var kvp in _elements)
            {
                yield return new KeyValuePair<object, SyncElement>(kvp.Key!, kvp.Value);
            }
        }
    }

    public event SyncDictionaryElementEvent<K, T> ElementAdded = null!;

    public event SyncDictionaryElementEvent<K, T> ElementRemoved = null!;

    public event SyncDictionaryEvent<K, T> BeforeClear = null!;

    public event SyncDictionaryEvent<K, T> Cleared = null!;

    public SyncElementDictionary()
    {
        _elements = new Dictionary<K, T>();
    }

    private Dictionary<K, T> GetAddedElements()
    {
        if (_addedElements == null)
        {
            _addedElements = new Dictionary<K, T>();
        }
        return _addedElements;
    }

    private HashSet<K> GetRemovedElements()
    {
        if (_removedElements == null)
        {
            _removedElements = new HashSet<K>();
        }
        return _removedElements;
    }

    public T Add(K key)
    {
        return InternalAdd(null, key);
    }

    public bool Remove(K key)
    {
        return InternalRemove(key);
    }

    public int RemoveAll(Predicate<T> predicate)
    {
        var keysToRemove = new List<K>();
        foreach (var kvp in _elements)
        {
            if (predicate(kvp.Value))
            {
                keysToRemove.Add(kvp.Key);
            }
        }
        foreach (var key in keysToRemove)
        {
            Remove(key);
        }
        return keysToRemove.Count;
    }

    public void Clear()
    {
        InternalClear();
    }

    public T GetElement(K key)
    {
        AuthorizeDataModelAccess(DataModelPermissionAction.Read, DataModelPermissionSurface.Dictionary, key: key);
        return _elements[key];
    }

    public bool ContainsKey(K key)
    {
        AuthorizeDataModelAccess(DataModelPermissionAction.Read, DataModelPermissionSurface.Dictionary, key: key);
        return _elements.ContainsKey(key);
    }

    public bool TryGetElement(K key, out T element)
    {
        AuthorizeDataModelAccess(DataModelPermissionAction.Read, DataModelPermissionSurface.Dictionary, key: key);
        if (_elements.TryGetValue(key, out var found))
        {
            element = found;
            return true;
        }
        element = default!;
        return false;
    }

    public IEnumerator<KeyValuePair<K, T>> GetEnumerator()
    {
        AuthorizeDataModelAccess(DataModelPermissionAction.Read | DataModelPermissionAction.CollectionEnumerate, DataModelPermissionSurface.Dictionary);
        return _elements.GetEnumerator();
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        return GetEnumerator();
    }

    private T InternalAdd(RefID? id, K key, bool sync = true, bool change = true)
    {
        if (!IsLoading && !IsInInitPhase)
        {
            AuthorizeDataModelMutation(
                DataModelPermissionAction.Write | DataModelPermissionAction.Create | DataModelPermissionAction.CollectionAdd,
                DataModelPermissionSurface.Dictionary,
                key: key);
        }

        BeginModification();
        // a duplicate key or element Initialize can throw inside the block, unwound by hand and the dictionary stays
        // a
        // modification level deep for good, ffs -xlinka
        try
        {
            if (_elements.ContainsKey(key))
            {
                throw new ArgumentException($"The dictionary already contains key: {key}");
            }

            T element;
            using (World.ReferenceController.ElementAllocationScope(id ?? RefID.Null, IsLocalElement))
            {
                element = new T();
                element.Initialize(World, this);
            }

            InternalAddNode(element, key, sync, change);
            return element;
        }
        finally
        {
            EndModification();
        }
    }

    private void InternalAddNode(T element, K key, bool sync = true, bool change = true)
    {
        BeginModification();
        try
        {
            if (_elements.ContainsKey(key))
            {
                throw new ArgumentException($"SyncElementDictionary already contains given key: {key}, Element: {_elements[key]}");
            }

            _elements.Add(key, element);

            if (IsInInitPhase)
            {
                RegisterNewInitializable(element);
            }
            else
            {
                if (element.IsInInitPhase)
                {
                    element.EndInitPhase();
                }
                if (sync && GenerateSyncData)
                {
                    GetAddedElements().Add(key, element);
                    InvalidateSyncElement();
                }
            }

            if (change)
            {
                BlockModification();
                RunElementAdded(key, element);
                UnblockModification();
            }
        }
        finally
        {
            EndModification();
        }
    }

    private bool InternalRemove(K key, bool sync = true, bool change = true)
    {
        if (IsInInitPhase)
        {
            throw new InvalidOperationException("Cannot remove elements during initialization phase!");
        }

        if (!IsLoading)
        {
            AuthorizeDataModelMutation(
                DataModelPermissionAction.Write | DataModelPermissionAction.Destroy | DataModelPermissionAction.CollectionRemove,
                DataModelPermissionSurface.Dictionary,
                key: key);
        }

        BeginModification();
        try
        {
            if (_elements.TryGetValue(key, out var element))
            {
                bool moveToTrash = false;
                _elements.Remove(key);

                if (sync && GenerateSyncData)
                {
                    if (!GetAddedElements().Remove(key))
                    {
                        GetRemovedElements().Add(key);
                        moveToTrash = true;
                    }
                    InvalidateSyncElement();
                }

                if (change)
                {
                    BlockModification();
                    RunElementRemoved(key, element);
                    UnblockModification();
                }

                if (moveToTrash)
                {
                    World.ReferenceController.MoveToTrash(element, World.SyncTick);
                }
                else
                {
                    element.Dispose();
                }

                return true;
            }

            return false;
        }
        finally
        {
            EndModification();
        }
    }

    private void InternalClear(bool sync = true, bool change = true, bool forceTrash = false)
    {
        if (_elements.Count == 0)
        {
            return;
        }

        if (!IsLoading && !IsInInitPhase)
        {
            AuthorizeDataModelMutation(
                DataModelPermissionAction.Write | DataModelPermissionAction.Destroy | DataModelPermissionAction.CollectionClear,
                DataModelPermissionSurface.Dictionary);
        }

        BeginModification();
        try
        {
            if (change)
            {
                BlockModification();
                RunBeforeClear();
                UnblockModification();
            }

            foreach (var kvp in _elements)
            {
                if (sync || forceTrash)
                {
                    World.ReferenceController.MoveToTrash(kvp.Value, World.SyncTick);
                }
                else
                {
                    kvp.Value.Dispose();
                }
            }

            _elements.Clear();

            if (sync && GenerateSyncData)
            {
                _removedElements?.Clear();
                _removedElements = null!;
                _addedElements?.Clear();
                _addedElements = null!;
                _wasCleared = true;
                InvalidateSyncElement();
            }

            if (change)
            {
                BlockModification();
                RunCleared();
                UnblockModification();
            }
        }
        finally
        {
            EndModification();
        }
    }

    private void RunElementAdded(K key, T element)
    {
        try
        {
            ElementAdded?.Invoke(key, element, this);
        }
        catch (Exception ex)
        {
            Logger.Error($"Exception running ElementAdded. On Element:\n{this.ParentHierarchyToString()}\nException:\n{ex}");
        }
    }

    private void RunElementRemoved(K key, T element)
    {
        try
        {
            ElementRemoved?.Invoke(key, element, this);
        }
        catch (Exception ex)
        {
            Logger.Error($"Exception running ElementRemoved. On Element:\n{this.ParentHierarchyToString()}\nException:\n{ex}");
        }
    }

    private void RunCleared()
    {
        try
        {
            Cleared?.Invoke(this);
        }
        catch (Exception ex)
        {
            Logger.Error($"Exception running Cleared. On Element:\n{this.ParentHierarchyToString()}\nException:\n{ex}");
        }
    }

    private void RunBeforeClear()
    {
        try
        {
            BeforeClear?.Invoke(this);
        }
        catch (Exception ex)
        {
            Logger.Error($"Exception running BeforeClear. On Element:\n{this.ParentHierarchyToString()}\nException:\n{ex}");
        }
    }

    // PERSISTENCE
    // list of { Key, Value } entries like the object dictionary, so one swaps for the other with no format change -xlinka

    public override DataTreeNode Save(SaveControl control)
    {
        var list = new DataTreeList();
        foreach (var kvp in _elements)
        {
            if (kvp.Value is SyncElement { IsPersistent: false })
                continue;
            var entry = new DataTreeDictionary();
            entry.Add("Key", DataTreeCoder.Encode(kvp.Key));
            entry.Add("Value", kvp.Value.Save(control));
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
            if (entry.TryGetNode("Key") is not { } keyNode || entry.TryGetNode("Value") is not { } valueNode)
                continue;

            var key = DataTreeCoder.Decode<K>(keyNode);
            // a file with a duplicate key would throw out of the add and kill the whole load, first one wins
            if (_elements.ContainsKey(key))
                continue;

            Add(key).Load(valueNode, control);
        }
    }

    // entries live in a plain dictionary, not an element list, so the generic duplication walk finds nothing and a
    // clone comes out empty without this
    public void CopyFromSource(ISyncMember source, Action<ISyncMember, ISyncMember> copyChild)
    {
        if (source is not SyncElementDictionary<K, T> other || ReferenceEquals(other, this))
            return;

        Clear();
        foreach (var kvp in other._elements)
            copyChild(kvp.Value, Add(kvp.Key));
    }

    protected override void InternalEncodeFull(BinaryWriter writer, BinaryMessageBatch outboundMessage)
    {
        writer.Write7BitEncoded((ulong)_elements.Count);
        if (_elements.Count <= 0)
        {
            return;
        }

        RefID minId = _elements.Min(r => r.Value.ReferenceID);
        writer.Write7BitEncoded((ulong)minId);

        foreach (var kvp in _elements)
        {
            SyncCoder.Encode(writer, kvp.Key);
            writer.Write7BitEncoded((ulong)kvp.Value.ReferenceID - (ulong)minId);
        }
    }

    protected override void InternalDecodeFull(BinaryReader reader, BinaryMessageBatch inboundMessage)
    {
        InternalClear(sync: false, change: true, forceTrash: true);
        var count = reader.Read7BitEncoded();

        if (count == 0)
        {
            return;
        }

        RefID offset = new RefID(reader.Read7BitEncoded());
        var tick = inboundMessage is ConfirmationMessage confirm ? confirm.ConfirmTime : World.SyncTick;

        for (ulong i = 0; i < count; i++)
        {
            K key = SyncCoder.Decode<K>(reader);
            RefID id = new RefID(reader.Read7BitEncoded() + (ulong)offset);
            var restored = World.ReferenceController.TryRetrieveFromTrash(tick, id) as T;
            if (restored != null)
            {
                InternalAddNode(restored, key, sync: false);
            }
            else
            {
                InternalAdd(id, key, sync: false);
            }
        }
    }

    protected override void InternalEncodeDelta(BinaryWriter writer, BinaryMessageBatch outboundMessage)
    {
        writer.Write(_wasCleared);

        if (_removedElements != null)
        {
            writer.Write7BitEncoded((ulong)_removedElements.Count);
            foreach (var key in _removedElements)
            {
                SyncCoder.Encode(writer, key);
            }
        }
        else
        {
            writer.Write7BitEncoded(0UL);
        }

        if (_addedElements != null)
        {
            writer.Write7BitEncoded((ulong)_addedElements.Count);
            if (_addedElements.Count <= 0)
            {
                return;
            }

            RefID minId;
            if (_addedElements.Count > 1)
            {
                minId = _addedElements.Min(r => r.Value.ReferenceID);
                writer.Write7BitEncoded((ulong)minId);
            }
            else
            {
                minId = RefID.Null;
            }

            foreach (var kvp in _addedElements)
            {
                SyncCoder.Encode(writer, kvp.Key);
                writer.Write7BitEncoded((ulong)kvp.Value.ReferenceID - (ulong)minId);
            }
        }
        else
        {
            writer.Write7BitEncoded(0UL);
        }
    }

    protected override void InternalDecodeDelta(BinaryReader reader, BinaryMessageBatch inboundMessage)
    {
        if (reader.ReadBoolean())
        {
            InternalClear(sync: false);
        }

        var removeCount = reader.Read7BitEncoded();
        for (ulong i = 0; i < removeCount; i++)
        {
            K key = SyncCoder.Decode<K>(reader);
            InternalRemove(key, sync: false);
        }

        var addCount = reader.Read7BitEncoded();
        RefID offset;

        switch (addCount)
        {
            case 1:
                offset = RefID.Null;
                break;
            default:
                offset = new RefID(reader.Read7BitEncoded());
                break;
            case 0:
                return;
        }

        for (ulong i = 0; i < addCount; i++)
        {
            K key = SyncCoder.Decode<K>(reader);
            RefID id = new RefID(reader.Read7BitEncoded() + (ulong)offset);
            InternalAdd(id, key, sync: false);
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
            if (reader.ReadBoolean() &&
                !AuthorizeDataModelMutation(
                    DataModelPermissionAction.Write | DataModelPermissionAction.Destroy | DataModelPermissionAction.CollectionClear | DataModelPermissionAction.Replicate,
                    DataModelPermissionSurface.Dictionary,
                    syncMessage.SenderUser,
                    isNetwork: true,
                    throwOnError: false))
            {
                return MessageValidity.Conflict;
            }

            var removeCount = reader.Read7BitEncoded();
            for (ulong i = 0; i < removeCount; i++)
            {
                K key = SyncCoder.Decode<K>(reader);
                if (!AuthorizeDataModelMutation(
                        DataModelPermissionAction.Write | DataModelPermissionAction.Destroy | DataModelPermissionAction.CollectionRemove | DataModelPermissionAction.Replicate,
                        DataModelPermissionSurface.Dictionary,
                        syncMessage.SenderUser,
                        isNetwork: true,
                        key: key,
                        throwOnError: false))
                {
                    return MessageValidity.Conflict;
                }
            }

            var addCount = reader.Read7BitEncoded();
            RefID offset;
            switch (addCount)
            {
                case 1:
                    offset = RefID.Null;
                    break;
                case 0:
                    return MessageValidity.Valid;
                default:
                    offset = new RefID(reader.Read7BitEncoded());
                    break;
            }

            for (ulong i = 0; i < addCount; i++)
            {
                K key = SyncCoder.Decode<K>(reader);
                var id = new RefID(reader.Read7BitEncoded() + (ulong)offset);
                if (!IsCreatableBySender(syncMessage.SenderUser, id))
                {
                    return MessageValidity.Conflict;
                }
                if (!AuthorizeDataModelMutation(
                        DataModelPermissionAction.Write | DataModelPermissionAction.Create | DataModelPermissionAction.CollectionAdd | DataModelPermissionAction.Replicate,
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
        _wasCleared = false;
        _removedElements?.Clear();
        _removedElements = null!;
        _addedElements?.Clear();
        _addedElements = null!;
    }

    public override object GetValueAsObject() => null!;

    public override void Dispose()
    {
        foreach (var kvp in _elements)
        {
            kvp.Value?.Dispose();
        }
        _elements.Clear();
        _addedElements?.Clear();
        _removedElements?.Clear();

        ElementAdded = null!;
        ElementRemoved = null!;
        BeforeClear = null!;
        Cleared = null!;

        base.Dispose();
    }
}
