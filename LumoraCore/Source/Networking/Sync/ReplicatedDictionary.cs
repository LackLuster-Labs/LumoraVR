// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Lumora.Core;

namespace Lumora.Core.Networking.Sync;

// Decode CREATES elements, a client's FullBatch builds the slots, users etc it doesn't have yet here
public abstract class ReplicatedDictionary<TKey, TValue> : SyncElement, IEnumerable<KeyValuePair<TKey, TValue>>
    where TKey : notnull
    where TValue : class, IWorldElement
{
    private struct AdditionRecord
    {
        public TKey Key;
        public TValue Value;
        public bool IsNewlyCreated;
    }

    protected Dictionary<TKey, TValue> _elements;
    private TKey _cachedLastKey = default!;
    private TValue _cachedLastValue = default!;
    private List<AdditionRecord> _pendingAdditions;
    private List<TKey> _pendingRemovals;

    public int Count
    {
        get
        {
            AuthorizeDataModelAccess(DataModelPermissionAction.Read | DataModelPermissionAction.CollectionEnumerate, DataModelPermissionSurface.ReplicatedDictionary);
            return _elements.Count;
        }
    }

    public TValue this[TKey key]
    {
        get
        {
            AuthorizeDataModelAccess(DataModelPermissionAction.Read, DataModelPermissionSurface.ReplicatedDictionary, key: key);
            if (EqualityComparer<TKey>.Default.Equals(key, _cachedLastKey))
                return _cachedLastValue;

            var result = _elements[key];
            _cachedLastKey = key;
            _cachedLastValue = result;
            return result;
        }
    }

    public Dictionary<TKey, TValue>.KeyCollection Keys
    {
        get
        {
            AuthorizeDataModelAccess(DataModelPermissionAction.Read | DataModelPermissionAction.CollectionEnumerate, DataModelPermissionSurface.ReplicatedDictionary);
            return _elements.Keys;
        }
    }

    public Dictionary<TKey, TValue>.ValueCollection Values
    {
        get
        {
            AuthorizeDataModelAccess(DataModelPermissionAction.Read | DataModelPermissionAction.CollectionEnumerate, DataModelPermissionSurface.ReplicatedDictionary);
            return _elements.Values;
        }
    }

    public override SyncMemberType MemberType => SyncMemberType.ReplicatedDictionary;

    public event Action<ReplicatedDictionary<TKey, TValue>, TKey, TValue, bool> OnElementAdded = null!;

    public event Action<ReplicatedDictionary<TKey, TValue>, TKey, TValue> OnElementRemoved = null!;

    protected ReplicatedDictionary()
    {
        _elements = new Dictionary<TKey, TValue>();
        _pendingAdditions = new List<AdditionRecord>();
        _pendingRemovals = new List<TKey>();
    }

    #region Abstract Methods - Must be implemented by derived classes

    protected abstract void EncodeKey(BinaryWriter writer, TKey key);

    // may write nothing, the slot collection's slot data goes separately
    protected abstract void EncodeElement(BinaryWriter writer, TValue element);

    protected abstract TKey DecodeKey(BinaryReader reader);

    // builds a new element, not only reads one. override CreateElementWithKey when construction needs the key
    protected abstract TValue DecodeElement(BinaryReader reader);

    protected virtual TValue CreateElementWithKey(TKey key, BinaryReader reader)
    {
        return DecodeElement(reader);
    }

    // skips the payload of an existing element. override it if the derived class writes one or the stream fucking desyncs
    protected virtual void SkipElement(BinaryReader reader)
    {
        // no-op, some replicators encode no element data
    }

    #endregion

    #region Public API

    public void Add(TKey key, TValue element, bool isNewlyCreated, bool skipSync = false)
    {
        InternalAdd(key, element, isNewlyCreated, !skipSync, triggerChanged: true);
    }

    public bool Remove(TKey key)
    {
        return InternalRemove(key, sync: true, triggerChanged: true);
    }

    // local-only removal, for a destroy every peer applies from the same records. sending it would only echo
    internal bool RemoveWithoutSync(TKey key)
    {
        return InternalRemove(key, sync: false, triggerChanged: true);
    }

    internal bool MayRemove(TKey key)
    {
        return AuthorizeDataModelMutation(
            DataModelPermissionAction.Write | DataModelPermissionAction.Destroy | DataModelPermissionAction.CollectionRemove,
            DataModelPermissionSurface.ReplicatedDictionary,
            key: key,
            throwOnError: false);
    }

    internal bool MayRemoveQuietly(TKey key, User? actor = null, bool unscoped = false)
    {
        return AllowsDataModelMutation(
            DataModelPermissionAction.Write | DataModelPermissionAction.Destroy | DataModelPermissionAction.CollectionRemove,
            DataModelPermissionSurface.ReplicatedDictionary,
            actor,
            key,
            unscoped);
    }

    protected User? RemovalSender { get; private set; }

    internal User? DecodingRemovalSender => RemovalSender;

    public void Clear()
    {
        var keysToRemove = new List<TKey>(_elements.Keys);
        foreach (var key in keysToRemove)
        {
            Remove(key);
        }
    }

    public bool TryGetValue(TKey key, out TValue value)
    {
        AuthorizeDataModelAccess(DataModelPermissionAction.Read, DataModelPermissionSurface.ReplicatedDictionary, key: key);
        if (_elements.TryGetValue(key, out var found))
        {
            value = found;
            return true;
        }
        value = default!;
        return false;
    }

    public bool ContainsKey(TKey key)
    {
        AuthorizeDataModelAccess(DataModelPermissionAction.Read, DataModelPermissionSurface.ReplicatedDictionary, key: key);
        return _elements.ContainsKey(key);
    }

    public Dictionary<TKey, TValue>.Enumerator GetEnumerator()
    {
        AuthorizeDataModelAccess(DataModelPermissionAction.Read | DataModelPermissionAction.CollectionEnumerate, DataModelPermissionSurface.ReplicatedDictionary);
        return _elements.GetEnumerator();
    }

    IEnumerator<KeyValuePair<TKey, TValue>> IEnumerable<KeyValuePair<TKey, TValue>>.GetEnumerator()
    {
        return GetEnumerator();
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        return GetEnumerator();
    }

    #endregion

    #region Internal Methods

    protected void InternalAdd(TKey key, TValue element, bool isNewlyCreated, bool sync, bool triggerChanged)
    {
        if (!IsLoading && !IsInInitPhase)
        {
            AuthorizeDataModelMutation(
                DataModelPermissionAction.Write | DataModelPermissionAction.Create | DataModelPermissionAction.CollectionAdd,
                DataModelPermissionSurface.ReplicatedDictionary,
                key: key);
        }

        _elements.Add(key, element);
        _cachedLastKey = key;
        _cachedLastValue = element;

        // a local collection never sends, so what came and went was only ever piling up on it -xlinka
        if (!IsInInitPhase && sync && !IsLocalElement)
        {
            _pendingAdditions.Add(new AdditionRecord
            {
                Key = key,
                Value = element,
                IsNewlyCreated = isNewlyCreated
            });
            InvalidateSyncElement();
        }

        if (triggerChanged)
        {
            RaiseElementAdded(key, element, isNewlyCreated);
        }
    }

    protected bool InternalRemove(TKey key, bool sync, bool triggerChanged)
    {
        if (_elements.TryGetValue(key, out var value))
        {
            if (!IsLoading && !IsInInitPhase)
            {
                AuthorizeDataModelMutation(
                    DataModelPermissionAction.Write | DataModelPermissionAction.Destroy | DataModelPermissionAction.CollectionRemove,
                    DataModelPermissionSurface.ReplicatedDictionary,
                    key: key);
            }

            _elements.Remove(key);

            if (EqualityComparer<TKey>.Default.Equals(key, _cachedLastKey))
            {
                _cachedLastKey = default!;
                _cachedLastValue = null!;
            }

            // same, and on a pack every dying card slot got a fresh list here that each young collection then scanned,
            // a quarter second stop by the end of a table's teardown -xlinka
            if (sync && !IsLocalElement)
            {
                _pendingRemovals.Add(key);
                InvalidateSyncElement();
            }

            if (triggerChanged)
            {
                RaiseElementRemoved(key, value);
            }

            return true;
        }
        return false;
    }

    private void RaiseElementAdded(TKey key, TValue element, bool isNewlyCreated)
    {
        OnElementAdded?.Invoke(this, key, element, isNewlyCreated);
    }

    private void RaiseElementRemoved(TKey key, TValue element)
    {
        OnElementRemoved?.Invoke(this, key, element);
    }

    #endregion

    #region Encoding/Decoding

    protected override void InternalEncodeFull(BinaryWriter writer, BinaryMessageBatch outboundMessage)
    {
        writer.Write7BitEncoded((ulong)_elements.Count);

        foreach (var kvp in _elements)
        {
            EncodeKey(writer, kvp.Key);
            EncodeElement(writer, kvp.Value);
        }
    }

    // a record adding many at once (a body's slots, a slot's components) grows the table once instead of doubling up to
    // it. the count is the sender's, so never past what the rest of the batch could hold at bytesEach an entry, and never
    // past MostReservedAtOnce, a forged count would keep that room for good. past it the table grows as it always did -xlinka
    private const int MostReservedAtOnce = 4096;

    private void MakeRoomFor(uint adding, BinaryReader reader, int bytesEach)
    {
        var stream = reader.BaseStream;
        if (adding < 2 || !stream.CanSeek)
            return;
        long fits = System.Math.Min((stream.Length - stream.Position) / bytesEach, MostReservedAtOnce);
        _elements.EnsureCapacity(_elements.Count + (int)System.Math.Min(adding, fits));
    }

    protected override void InternalDecodeFull(BinaryReader reader, BinaryMessageBatch inboundMessage)
    {
        uint count = (uint)reader.Read7BitEncoded();
        MakeRoomFor(count, reader, 1);

        Lumora.Core.Logging.Logger.Debug($"ReplicatedDictionary<{typeof(TKey).Name},{typeof(TValue).Name}>.DecodeFull: count={count}");

        // batch decode start, stops early parent fallbacks and init
        var refController = World?.ReferenceController;
        refController?.BeginBatchDecode();

        try
        {
            for (int i = 0; i < count; i++)
            {
                TKey key = DecodeKey(reader);

                if (_elements.ContainsKey(key) || SentAfter(key, inboundMessage))
                {
                    SkipElement(reader);
                    continue;
                }

                // already registered in the world, eg local user from JoinGrant, creating it again collides RefIDs
                if (key is RefID refId && refController?.ContainsObject(refId) == true)
                {
                    var existing = refController.GetObjectOrNull(refId);
                    if (existing is TValue existingElement)
                    {
                        InternalAdd(key, existingElement, isNewlyCreated: false, sync: false, triggerChanged: true);
                        SkipElement(reader);
                        continue;
                    }
                }

                TValue element = CreateElementWithKey(key, reader);
                if (element != null)
                {
                    InternalAdd(key, element, isNewlyCreated: false, sync: false, triggerChanged: true);
                }
            }
        }
        finally
        {
            // batch decode end, deferred init runs from here
            refController?.EndBatchDecode();
        }
    }

    protected override void InternalEncodeDelta(BinaryWriter writer, BinaryMessageBatch outboundMessage)
    {
        writer.Write7BitEncoded((ulong)_pendingAdditions.Count);
        foreach (var addition in _pendingAdditions)
        {
            writer.Write(addition.IsNewlyCreated);
            EncodeKey(writer, addition.Key);
            EncodeElement(writer, addition.Value);
        }

        writer.Write7BitEncoded((ulong)_pendingRemovals.Count);
        foreach (var key in _pendingRemovals)
        {
            EncodeKey(writer, key);
        }

        if (_pendingRemovals.Count > 0 && outboundMessage != null && World is { IsAuthority: false })
        {
            _sentRemovals ??= new Dictionary<TKey, ulong>();
            ulong tick = outboundMessage.SenderSyncTick;
            if (_sentRemovals.Count > MostSentRemovals && tick > StaleSentTicks)
                ForgetSentRemovals(tick - StaleSentTicks);
            var refs = World.ReferenceController;
            foreach (var key in _pendingRemovals)
            {
                _sentRemovals[key] = tick;
                // a refusal brings it back as a new object, refs here holding this one take that - xlinka
                if (key is RefID taken)
                    refs?.NoteTaken(in taken);
            }
        }
    }

    // GUEST. keys this machine took out, with the tick of the batch that sent them. a correction answers one batch,
    // and a key sent out after it is still on its way to the host. putting that back would leave an empty slot here
    // that the host is about to take out for everyone else - xlinka
    private Dictionary<TKey, ulong>? _sentRemovals;
    private const int MostSentRemovals = 4096;
    private const ulong StaleSentTicks = 1200;

    private bool SentAfter(TKey key, BinaryMessageBatch? inboundMessage)
        => _sentRemovals != null && inboundMessage is ConfirmationMessage confirm
            && _sentRemovals.TryGetValue(key, out ulong sentAt) && sentAt > confirm.ConfirmTime;

    private void ForgetSentRemovals(ulong upTo)
    {
        if (_sentRemovals is not { Count: > 0 } sent)
            return;
        List<TKey>? done = null;
        foreach (var pair in sent)
        {
            if (pair.Value <= upTo)
                (done ??= new List<TKey>()).Add(pair.Key);
        }
        if (done == null)
            return;
        foreach (var key in done)
            sent.Remove(key);
    }

    // the batch that sent them is answered, an earlier correction can no longer reach them - xlinka
    public override void Confirm(ulong confirmSyncTime)
    {
        base.Confirm(confirmSyncTime);
        ForgetSentRemovals(confirmSyncTime);
    }

    protected override void InternalDecodeDelta(BinaryReader reader, BinaryMessageBatch inboundMessage)
    {
        uint addCount = (uint)reader.Read7BitEncoded();
        // each add is at least its new-flag byte and one key byte
        MakeRoomFor(addCount, reader, 2);
        for (int i = 0; i < addCount; i++)
        {
            bool isNewlyCreated = reader.ReadBoolean();
            TKey key = DecodeKey(reader);

            if (_elements.ContainsKey(key))
            {
                SkipElement(reader);
                continue;
            }

            // already registered in the world, eg local user from JoinGrant
            if (key is RefID refId && World?.ReferenceController?.ContainsObject(refId) == true)
            {
                var existing = World.ReferenceController.GetObjectOrNull(refId);
                if (existing is TValue existingElement)
                {
                    InternalAdd(key, existingElement, isNewlyCreated, sync: false, triggerChanged: true);
                    SkipElement(reader);
                    continue;
                }
            }

            TValue element = CreateElementWithKey(key, reader);
            if (element != null)
            {
                InternalAdd(key, element, isNewlyCreated, sync: false, triggerChanged: true);
            }
        }

        uint removeCount = (uint)reader.Read7BitEncoded();
        RemovalSender = inboundMessage?.SenderUser;
        try
        {
            for (int i = 0; i < removeCount; i++)
            {
                TKey key = DecodeKey(reader);
                InternalRemove(key, sync: false, triggerChanged: true);
            }
        }
        finally
        {
            RemovalSender = null;
        }
    }

    public override MessageValidity Validate(BinaryMessageBatch syncMessage, BinaryReader reader, List<ValidationGroup.Rule> rules)
    {
        var validity = JudgeRecord(syncMessage, reader, out var refused);
        if (validity == MessageValidity.Valid && refused != null && !TakeAllowedRemovals(syncMessage, reader, refused))
            validity = MessageValidity.Conflict;
        if (validity != MessageValidity.Valid)
            NoteKeptRemovals(syncMessage, reader);
        return validity;
    }

    // HOST. removals refused only in part, the record goes on with the rest and the refused ones stay and go back whole
    // to the machine that sent them. refusing the lot would bring back a delete the host had no problem with, on the
    // senders machine and for good - xlinka
    private bool TakeAllowedRemovals(BinaryMessageBatch syncMessage, BinaryReader reader, List<TKey> refused)
    {
        if (syncMessage is not DeltaBatch batch || !reader.BaseStream.CanSeek)
            return false;
        long start = reader.BaseStream.Position;
        try
        {
            uint addCount = (uint)reader.Read7BitEncoded();
            for (int i = 0; i < addCount; i++)
            {
                _ = reader.ReadBoolean();
                DecodeKey(reader);
                SkipElement(reader);
            }
            long removalsAt = reader.BaseStream.Position;
            uint removeCount = (uint)reader.Read7BitEncoded();
            var asked = new List<TKey>((int)System.Math.Min(removeCount, 4096u));
            for (int i = 0; i < removeCount; i++)
                asked.Add(DecodeKey(reader));

            var kept = new HashSet<TKey>(refused);
            KeepAboveKept(asked, kept);
            var taken = new List<TKey>(asked.Count);
            foreach (var key in asked)
            {
                if (!kept.Contains(key))
                    taken.Add(key);
            }
            if (taken.Count == 0)
                return false;
            foreach (var key in kept)
            {
                if (key is not RefID)
                    return false;
            }

            using var rewritten = new MemoryStream();
            using (var writer = new BinaryWriter(rewritten, System.Text.Encoding.UTF8, leaveOpen: true))
            {
                reader.BaseStream.Position = start;
                writer.Write(reader.ReadBytes((int)(removalsAt - start)));
                writer.Write7BitEncoded((ulong)taken.Count);
                foreach (var key in taken)
                    EncodeKey(writer, key);
            }
            if (!batch.ReplaceDataRecord(start, ReferenceID, rewritten.GetBuffer().AsSpan(0, (int)rewritten.Length)))
                return false;
            foreach (var key in kept)
            {
                if (key is RefID id && _elements.ContainsKey(key))
                    batch.NoteKept(this, id);
            }
            return true;
        }
        catch
        {
            return false;
        }
        finally
        {
            reader.BaseStream.Position = start;
        }
    }

    // the record's other removals that have to stay with the kept ones, see ReplicatedSlotCollection
    protected virtual void KeepAboveKept(List<TKey> asked, HashSet<TKey> kept)
    {
    }

    // HOST. a refused record takes none of its removals here, and the sender already made them on its own machine. each
    // key still here goes on the batch so the sender gets back the whole of it, see SessionSyncManager.ReturnKept - xlinka
    protected void NoteKeptRemovals(BinaryMessageBatch syncMessage, BinaryReader reader)
    {
        if (syncMessage is not DeltaBatch batch || World?.IsAuthority != true || !reader.BaseStream.CanSeek)
            return;
        long position = reader.BaseStream.Position;
        try
        {
            uint addCount = (uint)reader.Read7BitEncoded();
            for (int i = 0; i < addCount; i++)
            {
                _ = reader.ReadBoolean();
                DecodeKey(reader);
                SkipElement(reader);
            }
            uint removeCount = (uint)reader.Read7BitEncoded();
            for (int i = 0; i < removeCount; i++)
            {
                TKey key = DecodeKey(reader);
                if (key is RefID id && _elements.ContainsKey(key))
                    batch.NoteKept(this, id);
            }
        }
        catch
        {
            // a record too broken to read again was refused whole, nothing of it applied here - xlinka
        }
        finally
        {
            reader.BaseStream.Position = position;
        }
    }

    // refused is the removals refused when the record is otherwise fine, null when none were
    private MessageValidity JudgeRecord(BinaryMessageBatch syncMessage, BinaryReader reader, out List<TKey>? refused)
    {
        refused = null;
        if (World?.IsAuthority != true)
        {
            return MessageValidity.Valid;
        }

        long position = reader.BaseStream.CanSeek ? reader.BaseStream.Position : -1;
        try
        {
            uint addCount = (uint)reader.Read7BitEncoded();
            for (int i = 0; i < addCount; i++)
            {
                _ = reader.ReadBoolean();
                TKey key = DecodeKey(reader);
                SkipElement(reader);

                if (key is RefID id && !IsCreatableBySender(syncMessage.SenderUser, id))
                {
                    return MessageValidity.Conflict;
                }

                if (!AuthorizeDataModelMutation(
                        DataModelPermissionAction.Write | DataModelPermissionAction.Create | DataModelPermissionAction.CollectionAdd | DataModelPermissionAction.Replicate,
                        DataModelPermissionSurface.ReplicatedDictionary,
                        syncMessage.SenderUser,
                        isNetwork: true,
                        key: key,
                        throwOnError: false))
                {
                    return MessageValidity.Conflict;
                }
            }

            uint removeCount = (uint)reader.Read7BitEncoded();
            for (int i = 0; i < removeCount; i++)
            {
                TKey key = DecodeKey(reader);
                if (!AuthorizeDataModelMutation(
                        DataModelPermissionAction.Write | DataModelPermissionAction.Destroy | DataModelPermissionAction.CollectionRemove | DataModelPermissionAction.Replicate,
                        DataModelPermissionSurface.ReplicatedDictionary,
                        syncMessage.SenderUser,
                        isNetwork: true,
                        key: key,
                        throwOnError: false))
                {
                    (refused ??= new List<TKey>()).Add(key);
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
        _pendingAdditions.Clear();
        _pendingRemovals.Clear();
    }

    #endregion

    #region Disposal

    public override void Dispose()
    {
        _elements.Clear();
        _pendingAdditions.Clear();
        _pendingRemovals.Clear();
        _sentRemovals = null;
        base.Dispose();
    }

    #endregion
}
