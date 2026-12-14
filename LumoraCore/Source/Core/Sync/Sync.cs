// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Persistence;

namespace Lumora.Core;

public abstract class SyncField<T> : ConflictingSyncElement, IField<T>
{
    protected T _value;

    public Func<T, IField<T>, T>? LocalFilter;

    // flag check mask for hook bypass = init(5) + hookcallback(10) + loading(9)
    private const int HOOK_CHECK_FLAGS = 0x620;

    #region IField Implementation

    object IField.BoxedValue
    {
        get => Value!;
        set => Value = (T)value;
    }

    public Type ValueType => typeof(T);

    public virtual bool CanWrite => AllowsConfigWrite;

    #endregion

    #region Value Property

    // a set syncs over the network. driven/linked = value comes from the drive source. hooked and not modifiable =
    // calls the hook instead
    public virtual T Value
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _value;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        set
        {
            if (IsHooked && !ActiveLink!.IsModificationAllowed &&
                (_flags & HOOK_CHECK_FLAGS) == 0 &&
                ActiveLink is FieldHook<T> fieldHook && fieldHook.ValueSetHook != null)
            {
                try
                {
                    BeginHook();
                    fieldHook.ValueSetHook(this, value);
                    return;
                }
                finally
                {
                    EndHook();
                }
            }

            if (LocalFilter != null)
            {
                value = LocalFilter(value, this);
            }

            InternalSetValue(in value);
        }
    }

    // bypasses hooks
    public T DirectValue
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _value;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        set => InternalSetValue(in value);
    }

    #endregion

    #region Events

    public event SyncFieldEvent<T>? OnValueChange;

    public event Action<T>? OnChanged;

    public event Action<IChangeable>? Changed;

    #endregion

    #region Linking

    // link storage, ILinkable and UpdateLinkHierarchy live on SyncElement so every member type is drivable, not just
    // fields
    // this only adds the field's Changed event -xlinka

    protected override void OnLinkStateChanged()
    {
        base.OnLinkStateChanged();
        SyncElementChanged();
    }

    #endregion

    #region Internal Value Setting

    protected virtual bool InternalSetValue(in T value, bool sync = true, bool change = true)
    {
        if (!BeginModification(throwOnError: false))
            return false;

        // Changed handlers can throw, a text fields regenerates its mesh. without this the field stays blocked and
        // every
        // later write gets refused as "modification blocked". the exception still propagates -xlinka
        try
        {
            _value = value;
            Version++;

            if (sync && GenerateSyncData)
            {
                InvalidateSyncElement();
            }

            if (change)
            {
                BlockModification();
                try
                {
                    ValueChanged();
                }
                finally
                {
                    UnblockModification();
                }
            }
        }
        finally
        {
            EndModification();
        }

        return true;
    }

    protected virtual void ValueChanged()
    {
        SyncElementChanged();
        OnValueChange?.Invoke(this);
        OnChanged?.Invoke(_value);
    }

    protected void SyncElementChanged(IChangeable member = null!)
    {
        member = member ?? this;
        try
        {
            Changed?.Invoke(member);
        }
        catch (Exception ex)
        {
            Logging.Logger.Error($"Exception in SyncElementChanged: {ex}");
        }

        if (member == this)
        {
            WasChanged = true;
        }
    }

    // no equality check
    public void ForceSet(T value)
    {
        InternalSetValue(in value);
    }

    // silent = no network traffic but the local change event still queues the slots hook flush. per-frame callers
    // like IK, dynamic bones, tracking. without the equality check a resting avatar raises per bone per frame,
    // 173 slot flushes/frame measured, ridiculous. ForceSet for an event on an unchanged value -xlinka
    internal void SetValueSilently(T value, bool change = true)
    {
        if (SyncCoder.Equals(_value, value))
            return;

        InternalSetValue(in value, sync: false, change: change);
    }

    internal bool SetSimulatedValue(T value)
    {
        if (IsDisposed || IsLinked || IsConfigLocked || ModificationBlocked)
            return false;
        if (SyncCoder.Equals(_value, value))
            return true;
        _value = value;
        Version++;
        WasChanged = true;
        if (GenerateSyncData)
            InvalidateSyncElement();
        BlockModification();
        try
        {
            ValueChanged();
        }
        finally
        {
            UnblockModification();
        }
        return true;
    }

    // skips the IsDriven check so drives can push values
    internal void SetDrivenValue(T value)
    {
        if (SyncCoder.Equals(_value, value)) return;

        _value = value;
        Version++;
        WasChanged = true;

        if (GenerateSyncData)
        {
            InvalidateSyncElement();
        }

        ValueChanged();
    }

    // local only, for drives whose source replicates by itself and runs on every peer like avatar pose
    // broadcasting the result doubles the source traffic and fights the remote peers own computation
    internal void SetDrivenValueLocal(T value)
    {
        if (SyncCoder.Equals(_value, value)) return;

        _value = value;
        Version++;
        WasChanged = true;

        ValueChanged();
    }

    #endregion

    #region Constructors

    public SyncField()
    {
        _value = SyncCoder.GetDefault<T>();
    }

    protected SyncField(T init)
    {
        _value = init;
    }

    #endregion

    #region Encoding/Decoding

    // a drive that only shows over the field keeps the field's own value under it and that's what gets sent and saved
    // the shown one is per machine
    private T StoredValue => ResolveActiveLink() is IKeepsStoredValue<T> keeps ? keeps.Stored : _value;

    protected override void InternalEncodeFull(BinaryWriter writer, BinaryMessageBatch outboundMessage)
    {
        SyncCoder.Encode(writer, StoredValue);
    }

    protected override void InternalDecodeFull(BinaryReader reader, BinaryMessageBatch inboundMessage)
    {
        T value = SyncCoder.Decode<T>(reader);
        InternalSetValue(in value, sync: false);
    }

    protected override void InternalEncodeDelta(BinaryWriter writer, BinaryMessageBatch outboundMessage)
    {
        InternalEncodeFull(writer, outboundMessage);
    }

    protected override void InternalDecodeDelta(BinaryReader reader, BinaryMessageBatch inboundMessage)
    {
        InternalDecodeFull(reader, inboundMessage);
    }

    protected override void InternalClearDirty()
    {
    }

    public void Encode(BinaryWriter writer)
    {
        SyncCoder.Encode(writer, StoredValue);
    }

    public void Decode(BinaryReader reader)
    {
        T value = SyncCoder.Decode<T>(reader);
        InternalSetValue(in value, sync: false);
    }

    #endregion

    #region Disposal

    public override void Dispose()
    {
        OnValueChange = null;
        Changed = null;
        base.Dispose();
    }

    #endregion

    #region Utility

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static implicit operator T(SyncField<T> field) => field.Value;

    public override string ToString() => _value?.ToString() ?? "<null>";

    public override object? GetValueAsObject() => _value;

    public override DataTreeNode Save(SaveControl control)
    {
        if (!DataTreeCoder.IsSupported(typeof(T)))
            throw new NotSupportedException($"SyncField<{typeof(T).Name}> has no persistence coder.");
        return DataTreeCoder.Encode(StoredValue);
    }

    public override void Load(DataTreeNode node, LoadControl control)
    {
        var value = DataTreeCoder.Decode<T>(node);
        // no change events on load, only syncs into a running world
        InternalSetValue(in value, sync: LoadReplicates, change: false);
    }

    public override string ParentHierarchyToString()
    {
        var memberName = ((ISyncMember)this).Name ?? GetType().Name;
        if (_parent is Slot slot)
            return $"{slot.Name?.Value ?? "?"}/{memberName}";
        if (_parent != null)
            return $"{_parent.GetType().Name}/{memberName}";
        return memberName;
    }

    // WasChanged alias for hooks
    public bool IsDirty => WasChanged;

    public bool GetWasChangedAndClear()
    {
        bool changed = WasChanged;
        WasChanged = false;
        return changed;
    }

    #endregion
}

public class Sync<T> : SyncField<T>
{
    public new event Action<T>? OnChanged;

    public override T Value
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _value;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        set
        {
            if (!SyncCoder.Equals(_value, value))
            {
                base.Value = value;
            }
        }
    }

    protected override void ValueChanged()
    {
        base.ValueChanged();
        OnChanged?.Invoke(_value);
    }

    internal override bool DeltaIsCurrentValue => true;

    public Sync() : base()
    {
    }

    public Sync(T init) : base(init)
    {
    }

    public Sync(IWorldElement? owner, T init) : base(init)
    {
        _parent = owner;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static implicit operator T(Sync<T> field) => field.Value;
}
