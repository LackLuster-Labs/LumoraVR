// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using Lumora.Core;
using Lumora.Warden;

namespace Lumora.Core.Networking.Sync;

public abstract class ConflictingSyncElement : SyncElement
{
    public override SyncMemberType MemberType => SyncMemberType.Dynamic;
    protected new enum InternalFlags
    {
        IsValid = 13,
        IsHostOnly = 14,
        DirectAccessOnly = 15,
        OwnUserOnly = 22,
        CorrectedWhileDriven = 24,
        END = 16
    }

    private bool _isValid
    {
        get => GetFlag((int)InternalFlags.IsValid);
        set => SetFlag((int)InternalFlags.IsValid, value);
    }

    // invalid = hit a conflict, waiting on resync
    public override bool IsValid => _isValid;

    public bool IsHostOnly
    {
        get => GetFlag((int)InternalFlags.IsHostOnly);
        private set => SetFlag((int)InternalFlags.IsHostOnly, value);
    }

    public bool DirectAccessOnly
    {
        get => GetFlag((int)InternalFlags.DirectAccessOnly);
        private set => SetFlag((int)InternalFlags.DirectAccessOnly, value);
    }

    public ulong LastHostVersion { get; private set; }

    // host tick on the host, sync tick on a client
    public ulong LastVersion { get; private set; }

    public ulong LastConfirmedTime { get; private set; }

    public User LastModifyingUser { get; private set; } = null!;

    // writer of what's being decoded now. host knows the sender, a guest reads it from the batch
    internal User? DecodingWriter => World is { IsAuthority: false } world ? world.Session?.Sync?.ApplyingWriter : LastModifyingUser;

    // authority is always confirmed, guests wait on the host
    public virtual bool IsConfirmed
    {
        get
        {
            if (World?.IsAuthority == true)
                return true;
            if (IsSyncDirty)
                return false;
            return LastVersion == LastConfirmedTime;
        }
    }

    public event Action Invalidated = null!;

    public ConflictingSyncElement()
    {
        _isValid = true;
    }

    public bool WasLastModifiedBy(User user)
    {
        if (user == LastModifyingUser)
            return true;
        if (user == World?.LocalUser && IsSyncDirty)
            return true;
        return false;
    }

    public void MarkHostOnly()
    {
        IsHostOnly = true;
        DirectAccessOnly = true;
        MarkInboundRules();
    }

    public void MarkDirectAccessOnly()
    {
        DirectAccessOnly = true;
    }

    // only the users own machine may write this from the wire, self-reported state like being live
    // other writes get refused on the host whatever the role. host writes on its own machine stay free
    public bool IsOwnUserOnly
    {
        get => GetFlag((int)InternalFlags.OwnUserOnly);
        private set => SetFlag((int)InternalFlags.OwnUserOnly, value);
    }

    public void MarkOwnUserOnly()
    {
        IsOwnUserOnly = true;
        MarkInboundRules();
    }

    protected override bool LoadReplicates => base.LoadReplicates && (!IsHostOnly || World?.IsAuthority == true);

    public override MessageValidity Validate(BinaryMessageBatch inboundMessage, BinaryReader reader, List<ValidationGroup.Rule> rules)
    {
        if (!IsValid)
            return MessageValidity.Conflict;

        if (IsDriven)
            return MessageValidity.Ignore;

        if (World?.IsAuthority == true)
        {
            // per-member rules before ordering, a hostile record cant pass just by turning up with a newer tick -xlinka
            var ruled = RunInboundRules(inboundMessage, reader, rules);
            if (ruled != MessageValidity.Valid)
                return ruled;

            bool messageNewer;
            if (inboundMessage.SenderUser != LastModifyingUser)
            {
                messageNewer = inboundMessage.SenderStateVersion >= LastHostVersion;
            }
            else
            {
                messageNewer = inboundMessage.SenderSyncTick > LastVersion;
            }

            bool grabHandoff = IsRigidGrabHandoff(inboundMessage, rules);
            if (!messageNewer && !grabHandoff)
                return MessageValidity.Conflict;

            var surface = this is IField ? DataModelPermissionSurface.Field : DataModelPermissionSurface.SyncElement;
            if (!AuthorizeDataModelMutation(
                    DataModelPermissionAction.Write | DataModelPermissionAction.Replicate,
                    surface,
                    inboundMessage.SenderUser,
                    isNetwork: true,
                    throwOnError: false))
            {
                return MessageValidity.Conflict;
            }

            return MessageValidity.Valid;
        }

        _isValid = IsConfirmed;
        if (!_isValid)
            return MessageValidity.Conflict;

        return MessageValidity.Valid;
    }

    // host-side check on the value a peer writes here, for a member whose owner sets a range like a users own root
    // scale
    // kept off the element so a plain member pays nothing. the reader sits at the value and can read freely
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ConflictingSyncElement, Func<BinaryReader, MessageValidity>> InboundValueChecks = new();

    public void CheckInboundValues(Func<BinaryReader, MessageValidity> check)
    {
        InboundValueChecks.AddOrUpdate(this, check);
        MarkInboundRules();
    }

    protected override MessageValidity ValidateInboundWrite(
        BinaryMessageBatch inboundMessage, BinaryReader reader, List<ValidationGroup.Rule> rules)
    {
        if (InboundValueChecks.TryGetValue(this, out var check))
        {
            MessageValidity judged;
            try { judged = check(reader); }
            catch (Exception) { judged = MessageValidity.Conflict; }
            if (judged != MessageValidity.Valid)
                return judged;
        }

        if (!IsHostOnly && !IsConfigLocked)
        {
            var sender = inboundMessage?.SenderUser;
            var owner = Parent as User ?? (Parent as UserComponent)?.User;
            if (!IsOwnUserOnly || (owner != null && ReferenceEquals(sender, owner)))
                return MessageValidity.Valid;
            return MessageValidity.Conflict;
        }

        return MessageValidity.Conflict;
    }

    private bool IsRigidGrabHandoff(BinaryMessageBatch batch, List<ValidationGroup.Rule> rules)
    {
        if (World == null || batch.SenderUser == null || Parent is not Slot slot
            || slot.GetComponent<Components.RigidBody>() == null
            || slot.GrabSurface is not Components.IGrabHolderSurface holder)
            return false;
        if (!ReferenceEquals(this, slot.ParentSlotRef) && !ReferenceEquals(this, slot.LocalPosition)
            && !ReferenceEquals(this, slot.LocalRotation) && !ReferenceEquals(this, slot.LocalScale))
            return false;
        if (!((IPermissionWorldFacts)World).BatchClaimsGrab((IPermissionGrabSurface)slot, batch.SenderUser))
            return false;
        // physics can advance before the claim arrives so parent and relative pose have to follow the accepted claim -xlinka
        rules.Add(new ValidationGroup.Rule(holder.GrabHolderRefId, mustExist: true));
        return LastModifyingUser == World.LocalUser && batch.SenderUser != LastModifyingUser;
    }

    public override void Invalidate()
    {
        if (World?.IsAuthority != true)
        {
            _isValid = false;
            Invalidated?.Invoke();
        }
    }

    // updates a guest waits for the host's value on a field a drive released
    private const int CorrectionWaitUpdates = 300;

    // driven values never cross the wire so a guest takes the hosts value once the drive releases, only if ones
    // coming
    // a drive only this machine has tells the host nothing, and the hosts value can land before the links removal
    // does
    // anything else that leaves it waiting times out, a field never goes dead -xlinka
    protected override void DriveLetGo(ILinkRef link)
    {
        if (World?.IsAuthority != false || link is IWorldElement { ReferenceID.IsLocalID: true })
            return;
        if (GetFlag((int)InternalFlags.CorrectedWhileDriven))
        {
            SetFlag((int)InternalFlags.CorrectedWhileDriven, false);
            return;
        }
        Invalidate();
        World.RunInUpdates(CorrectionWaitUpdates, () =>
        {
            if (!IsDisposed && !IsDriven)
                _isValid = true;
        });
    }

    public override void Confirm(ulong confirmSyncTime)
    {
        if (confirmSyncTime <= LastConfirmedTime)
            throw new InvalidOperationException("Invalid confirmation: time must be greater than last confirmed time");
        LastConfirmedTime = confirmSyncTime;
    }

    public override void EncodeFull(BinaryWriter writer, BinaryMessageBatch outboundMessage)
    {
        base.EncodeFull(writer, outboundMessage);
        if (World?.IsAuthority == true)
        {
            _isValid = true;
        }
    }

    public override void DecodeFull(BinaryReader reader, BinaryMessageBatch inboundMessage)
    {
        base.DecodeFull(reader, inboundMessage);
        _isValid = true;
        SetFlag((int)InternalFlags.CorrectedWhileDriven, IsDriven);
        LastHostVersion = inboundMessage.SenderStateVersion;
    }

    public override void EncodeDelta(BinaryWriter writer, BinaryMessageBatch outboundMessage)
    {
        if (!IsValid)
            throw new InvalidOperationException("Cannot Delta Encode an invalid SyncElement!");

        if (World?.IsAuthority == true)
        {
            LastHostVersion = World.StateVersion;
            LastVersion = World.StateVersion;
            LastModifyingUser = World.LocalUser;
        }
        else
        {
            LastVersion = World?.SyncTick ?? 0;
        }

        base.EncodeDelta(writer, outboundMessage);
    }

    public override void DecodeDelta(BinaryReader reader, BinaryMessageBatch inboundMessage)
    {
        if (World?.IsAuthority == true)
        {
            LastModifyingUser = inboundMessage.SenderUser;
            LastVersion = inboundMessage.SenderSyncTick;
            LastHostVersion = World.StateVersion;
        }
        else
        {
            LastHostVersion = inboundMessage.SenderSyncTick;
        }

        base.DecodeDelta(reader, inboundMessage);
    }

    public override void Dispose()
    {
        LastModifyingUser = null!;
        Invalidated = null!;
        base.Dispose();
    }
}
