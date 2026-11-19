// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.IO;
using Lumora.Core.Components;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core;

public abstract class LinkBase<T> : SyncRef<T>, ILinkRef where T : class, ILinkable
{
    // SyncRef claims flag 16, 17 is the next free derived-class bit
    private const int LinkGrantedFlag = 17;

    private User? _grantedTo;

    protected LinkBase()
    {
        MarkInboundRules();
    }

    protected LinkBase(IWorldElement? owner) : base(owner)
    {
        MarkInboundRules();
    }

    private bool IsLinkGranted
    {
        get => GetFlag(LinkGrantedFlag);
        set => SetFlag(LinkGrantedFlag, value);
    }

    public abstract bool IsDriving { get; }

    public abstract bool IsHooking { get; }

    public virtual bool IsModificationAllowed => IsDriving;

    public bool WasLinkGranted => IsLinkGranted;

    // false until the target resolves, and false when the manager REFUSED it because another driver owns the target.
    // refused links are inert, they never write
    public bool IsLinkValid
    {
        get
        {
            if (State != ReferenceState.Available || !IsLinkGranted)
                return false;
            var target = Target;
            return target != null && ReferenceEquals(target.ActiveLink, this);
        }
    }

    public bool HasTarget => !Value.IsNull;

    // install the attach-time default only on a link the save didnt name. a broken drive saves as an explicit empty
    // reference so re-wiring on no target alone rebuilds the bloody thing every load. absent members take the
    // default, no migration -xlinka
    public bool ShouldApplyDefault => !HasTarget && !ValueCameFromData;

    ILinkable? ILinkRef.Target => Target;

    // authority side, the user whose write set up the current grant. null when not granted or authored on this machine
    public User? GrantedTo => _grantedTo;

    public bool TryLink(T? target)
    {
        if (target == null)
        {
            ReleaseLink();
            return true;
        }
        if (target.IsDestroyed)
            return false;

        var holder = target.DirectLink;
        if (holder != null && !ReferenceEquals(holder, this))
            return false;

        return ForceLink(target);
    }

    public bool ForceLink(T? target, bool undoable = false)
    {
        if (target == null)
        {
            ReleaseLink(undoable);
            return true;
        }
        if (target.IsDestroyed)
            return false;
        if (ReferenceEquals(Target, target))
            return true;

        IUndoBatch? holderStep = null;
        var holder = target.DirectLink;
        if (holder != null && !ReferenceEquals(holder, this))
        {
            var holderField = undoable ? holder as IField : null;
            object? holderBefore = holderField?.BoxedValue;
            holder.ReleaseLink();
            if (holderField != null && !holderField.IsDestroyed)
                holderStep = new FieldEditUndoBatch(holderField, holderBefore, holderField.BoxedValue, UndoLocale.ReleaseDrive);
        }

        // link undo value is the RefID not the driven value, undo re-points the ref and the restored target
        // re-requests
        // its grant through the normal path
        object? before = undoable ? Value : null;
        Target = target;
        bool linked = ReferenceEquals(Target, target);

        if (undoable && linked)
        {
            InspectorUndo.Record(World, CompositeUndoBatch.Combine(
                UndoLocale.TakeDrive,
                holderStep,
                new FieldEditUndoBatch(this, before, Value, UndoLocale.TakeDrive)));
        }
        return linked;
    }

    // clears the ref so the release replicates and persists like any ref write. thats why undo re-points the ref,
    // the restored target re-requests its grant
    public void ReleaseLink(bool undoable = false)
    {
        if (!undoable)
        {
            Target = null!;
            return;
        }

        object before = Value;
        Target = null!;
        if (Value.IsNull)
        {
            InspectorUndo.Record(World, new FieldEditUndoBatch(this, before, Value, UndoLocale.BreakDrive));
        }
    }

    // LinkManager only, after it confirmed nothing else drives the target. a link never grants itself
    public void GrantLink()
    {
        if (IsLinkGranted)
            return;
        IsLinkGranted = true;

        // LastModifyingUser null = authored on this machine, host drives fall under the gates roles not link
        // ownership -xlinka
        if (World?.IsAuthority == true)
            _grantedTo = LastModifyingUser;

        SyncElementChanged();
    }

    // keep the reference, clearing it turns an arbitration decision into a replicated persisted change
    // on another users component and thats a fucking mess -xlinka
    public void RevokeLink()
    {
        if (!IsLinkGranted)
            return;
        IsLinkGranted = false;
        _grantedTo = null;
        SyncElementChanged();
    }

    protected override bool InternalSetRefID(in RefID id, T prevTarget)
        => SetLinkValue(in id, prevTarget);

    protected override bool InternalSetValue(in RefID value, bool sync = true, bool change = true)
        => SetLinkValue(in value, Target, sync, change);

    // release before dropping the granted flag, SyncField.UpdateLinkHierarchy only registers the re-broadcast
    // while the departing link still reads as granted and driving. ordering trap -xlinka
    private bool SetLinkValue(in RefID value, T? prevTarget, bool sync = true, bool change = true)
    {
        prevTarget?.ReleaseLink(this);
        bool wasGranted = IsLinkGranted;
        var prevGrantee = _grantedTo;
        IsLinkGranted = false;
        _grantedTo = null;
        World?.LinkManager?.CancelLink(this);

        if (base.InternalSetValue(in value, sync, change))
            return true;

        // write refused by permissions or the ref itself being driven, put the old link back as it was and dont leave
        // the
        // target silently unlinked
        if (prevTarget != null)
        {
            prevTarget.Link(this);
            IsLinkGranted = wasGranted;
            _grantedTo = prevGrantee;
        }
        return false;
    }

    protected override void RunObjectAvailable()
    {
        if (IsDriving && RawTarget is SyncElement { IsDrivable: false })
        {
            InvalidateTarget();
            return;
        }

        World?.LinkManager?.RequestLink(this);
        base.RunObjectAvailable();
    }

    // validate claims against the arbitration ledger before applying or relaying authority state.
    // rejecting the claim later in LinkManager leaves the forged value in authority state - xlinka
    protected override MessageValidity ValidateInboundWrite(
        BinaryMessageBatch inboundMessage, BinaryReader reader, List<ValidationGroup.Rule> rules)
    {
        var host = base.ValidateInboundWrite(inboundMessage, reader, rules);
        if (host != MessageValidity.Valid)
            return host;

        var manager = World?.LinkManager;
        if (manager == null)
            return MessageValidity.Valid;

        var claimed = new RefID(reader.ReadUInt64());
        return manager.ValidateLinkWrite(this, in claimed, inboundMessage?.SenderUser, rules);
    }

    public override void Dispose()
    {
        World?.LinkManager?.CancelLink(this);
        if (Target != null && World is { IsDisposed: false })
        {
            Target.ReleaseLink(this);
        }
        IsLinkGranted = false;
        _grantedTo = null;
        base.Dispose();
    }
}

public class MemberDrive<T> : LinkBase<T> where T : class, ILinkable
{
    public MemberDrive()
    {
    }

    public MemberDrive(IWorldElement? owner) : base(owner)
    {
    }

    public override bool IsDriving => true;

    public override bool IsHooking => false;

    // refuses hand writes unlike FieldDrive/DriveRef, an insert into a driven list isnt overwritten next frame,
    // it survives as a structural edit and the collection disagrees with its driver -xlinka
    public override bool IsModificationAllowed => false;

    // null releases the current target
    public void DriveTarget(T? target)
    {
        Target = target!;
    }
}
