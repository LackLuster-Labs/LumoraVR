// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Persistence;

namespace Lumora.Core;

public delegate void ReferenceEvent<T>(SyncRef<T> reference) where T : class, IWorldElement;

public sealed class SyncRef : SyncRef<IWorldElement>
{
    public override IWorldElement Target
    {
        get => base.Target;
        set => base.Target = value;
    }
}

public class SyncRef<T> : SyncField<RefID>, ISyncRef<T>, ISyncRef, IWorldElementReceiver, IReadableRef<T>, IUnresolvedReference
    where T : class, IWorldElement
{
    // delta is the target id only
    internal override bool DeltaIsCurrentValue => true;

    public SyncRef()
    {
        State = ReferenceState.Null;
    }

    public SyncRef(IWorldElement? owner) : base()
    {
        State = ReferenceState.Null;
        // don't set _world here, GenerateSyncData returns true before the RefID is allocated. _parent is for Initialize()
        _parent = owner;
    }

    public SyncRef(IWorldElement? owner, T? defaultTarget) : base()
    {
        State = ReferenceState.Null;
        // no _world here either, _parent is for Initialize()
        _parent = owner;
        // not Target either, it could sync before the RefID is allocated. set it after Initialize()
    }

    private const int PreassignedFlag = 16;

    // target never turned up on load, its saved id is kept in UnresolvedReferences. never 24, ConflictingSyncElement
    // keeps corrected while driven there and sharing it means a guests drive letting go wipes the kept id and a kept id
    // makes the release skip its wait for the hosts value -xlinka
    private const int UnresolvedFlag = 26;

    private T _target = null!;
    private ReferenceState _state;

    private bool IsPreassigned
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => GetFlag(PreassignedFlag);
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        set => SetFlag(PreassignedFlag, value);
    }

    private Func<User?, RefID, T?, bool>? _remoteSetCheck;

    public void CheckRemoteSets(Func<User?, RefID, T?, bool> check)
    {
        _remoteSetCheck = check;
        MarkInboundRules();
    }

    protected override MessageValidity ValidateInboundWrite(
        BinaryMessageBatch inboundMessage, BinaryReader reader, List<ValidationGroup.Rule> rules)
    {
        var validity = base.ValidateInboundWrite(inboundMessage, reader, rules);
        if (validity != MessageValidity.Valid || _remoteSetCheck == null)
            return validity;

        // stream position restored so a subclass reads the same value after this
        long position = reader.BaseStream.CanSeek ? reader.BaseStream.Position : -1;
        RefID claimed;
        try
        {
            claimed = new RefID(reader.ReadUInt64());
        }
        finally
        {
            if (position >= 0)
                reader.BaseStream.Position = position;
        }

        if (claimed.IsNull)
            return MessageValidity.Valid;

        var sender = inboundMessage?.SenderUser;
        if (_remoteSetCheck(sender, claimed, World?.ReferenceController?.GetObjectOrNull(in claimed) as T))
            return MessageValidity.Valid;

        return MessageValidity.Conflict;
    }

    public ReferenceState State
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get
        {
            if (_state == ReferenceState.Available && _target != null && _target.IsDestroyed)
            {
                return ReferenceState.Removed;
            }
            return _state;
        }
        private set => _state = value;
    }

    public T RawTarget => _target;

    // raw field, unfiltered, so callers can inspect a removed target. Target would give null -xlinka
    IWorldElement ISyncRef.RawTarget => RawTarget;

    public void Clear() => Target = null!;

    public virtual T Target
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get
        {
            if (_target == null || _target.IsDestroyed)
            {
                return null!;
            }
            return _target;
        }
        set
        {
            if (IsHooked && !IsWithinHookCallback && ActiveLink is RefHook<T> refHook &&
                !ActiveLink.IsModificationAllowed && !IsInInitPhase && !IsLoading && refHook.RefSetHook != null)
            {
                try
                {
                    BeginHook();
                    refHook.RefSetHook(this, value);
                    return;
                }
                finally
                {
                    EndHook();
                }
            }

            if (value == _target)
            {
                return;
            }

            if (value == null)
            {
                Value = RefID.Null;
                return;
            }

            // no world check while World is null during pre-init construction, it runs after Initialize()
            if (World != null && value.World != World)
            {
                if (value.IsDestroyed)
                {
                    throw new ArgumentException(
                        $"Target is destroyed!\nReference:\n{this.ParentHierarchyToString()}\n" +
                        $"Target:\n{value.ParentHierarchyToString()}");
                }
                throw new ArgumentException(
                    $"Target belongs to a different world.\nTarget World: {value.World}\n" +
                    $"Reference World: {World}\nTarget:\n{value.ParentHierarchyToString()}");
            }

            // no local check while World is null, IsLocalElement needs the ReferenceID that Initialize() sets
            if (World != null && value.IsLocalElement && !IsLocalElement)
            {
                throw new ArgumentException(
                    $"Cannot reference local targets from non-local reference.\n" +
                    $"Target: {value.ParentHierarchyToString()}\nReference: {this.ParentHierarchyToString()}");
            }

            T prevTarget = _target;
            _target = value;
            IsPreassigned = true;

            RefID id = value.ReferenceID;
            if (!InternalSetRefID(in id, prevTarget))
            {
                _target = prevTarget;
            }

            IsPreassigned = false;
        }
    }

    public bool IsTargetRemoved => _target != null && _target.IsDestroyed;

    public Type TargetType => typeof(T);

    // saves the target's stable GUID, not a raw RefID. on load it resolves to the target's new RefID, deferred until
    // the target loads
    public override DataTreeNode Save(SaveControl control)
        => Value.IsNull && GetFlag(UnresolvedFlag) && UnresolvedReferences.TryGet(this, out var kept)
            ? DataTreeValue.RawString(kept.ToString())
            : control.SaveReference(Value);

    void IUnresolvedReference.KeepUnresolved(Guid id)
    {
        if (!Value.IsNull)
            return;
        SetFlag(UnresolvedFlag, true);
        UnresolvedReferences.Keep(this, id);
    }

    public override void Load(DataTreeNode node, LoadControl control) => control.RequestReference(node, this);

    IWorldElement ISyncRef.Target
    {
        get => Target;
        set
        {
            if (value == null)
            {
                Target = null!;
                return;
            }

            if (value is T typed)
            {
                Target = typed;
                return;
            }

            throw new InvalidOperationException(
                $"Target is of type {value.GetType()}, expected: {typeof(T)}");
        }
    }

    public event ReferenceEvent<T> OnReferenceChange = null!;
    public event ReferenceEvent<T> OnObjectAvailable = null!;
    public event ReferenceEvent<T> OnTargetChange = null!;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static implicit operator T(SyncRef<T> reference) => (reference?.Target) ?? null!;

    public bool TrySet(IWorldElement target)
    {
        if (target == null)
        {
            Target = null!;
            return true;
        }

        if (target is T typed)
        {
            Target = typed;
            return true;
        }

        return false;
    }

    protected virtual bool InternalSetRefID(in RefID id, T prevTarget)
    {
        return InternalSetValue(id);
    }

    protected override void ValueChanged()
    {
        if (GetFlag(UnresolvedFlag))
        {
            SetFlag(UnresolvedFlag, false);
            UnresolvedReferences.Drop(this);
        }

        T prevTarget = _target;
        _target = null!;

        RunReferenceChanged();

        if (Value.IsNull)
        {
            State = ReferenceState.Null;
            RunTargetChanged();
        }
        else
        {
            State = ReferenceState.Waiting;

            if (IsPreassigned && prevTarget != null)
            {
                SetTarget(prevTarget);
            }
            else
            {
                var refId = Value;
                World?.ReferenceController?.RequestObject(in refId, this);
            }
        }

        // base events fire LAST after State/Target settle, or a Changed/OnValueChange handler reads the mid-update
        // null and shits itself -xlinka
        base.ValueChanged();
    }

    void IWorldElementReceiver.OnWorldElementAvailable(IWorldElement element)
    {
        if (Value.IsNull || element == null)
            return;

        if (element.ReferenceID == Value && Target == null)
        {
            SetTarget(element);
        }
    }

    private void SetTarget(IWorldElement element)
    {
        _target = (element as T)!;

        if (_target == null)
        {
            State = ReferenceState.Invalid;
            RunTargetInvalid();
        }
        else if (!_target.IsDestroyed)
        {
            State = ReferenceState.Available;
            RunObjectAvailable();
        }
        else
        {
            State = ReferenceState.Removed;
            RunTargetChanged();
        }
    }

    protected void InvalidateTarget()
    {
        _target = null!;
        State = ReferenceState.Invalid;
    }

    protected virtual void RunReferenceChanged()
    {
        OnReferenceChange?.Invoke(this);
    }

    protected virtual void RunObjectAvailable()
    {
        OnObjectAvailable?.Invoke(this);
        RunTargetChanged();
    }

    protected virtual void RunTargetInvalid()
    {
    }

    private void RunTargetChanged()
    {
        OnTargetChange?.Invoke(this);
    }

    public override void Dispose()
    {
        _target = null!;
        OnReferenceChange = null!;
        OnObjectAvailable = null!;
        OnTargetChange = null!;
        base.Dispose();
    }

    public override string ToString()
    {
        return $"SyncRef<{typeof(T).Name}>({Value}, State={State}, Target={_target?.ToString() ?? "null"})";
    }
}

public interface ISyncRef
{
    RefID Value { get; set; }
    IWorldElement Target { get; set; }
    // unfiltered, not nulled when the target is removed like Target is. lets you inspect a Removed ref -xlinka
    IWorldElement RawTarget { get; }
    Type TargetType { get; }
    ReferenceState State { get; }
    void Clear();
    bool TrySet(IWorldElement target);
}

public interface ISyncRef<T> : ISyncRef where T : class, IWorldElement
{
    new T Target { get; set; }
}

public interface IReadableRef<out T> : IWorldElement where T : class, IWorldElement
{
    T Target { get; }
}
