// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Networking.Streams;

public abstract class Stream : Worker, IStream
{
    protected readonly Sync<bool> _active = new();
    protected readonly Sync<ushort> _group = new();
    protected readonly Sync<string> _name = new();

    private bool _groupAssigned;
    private ushort? _oldGroup;
    private string _groupName = null!;

    public User Owner { get; private set; } = null!;

    public bool IsLocal => Owner == World?.LocalUser;

    public override bool IsPersistent => false;

    public abstract bool HasValidData { get; }

    public bool Active
    {
        get => _active.Value;
        set
        {
            CheckOwnership(allowJustAdded: false);
            _active.Value = value;
        }
    }

    public ushort GroupIndex => _group.Value;

    public string Group
    {
        get => _groupName ?? ("Group " + GroupIndex);
        set
        {
            CheckOwnership(allowJustAdded: false);
            _groupName = value;
            _group.Value = Owner.StreamGroupManager.GetGroupIndex(value);
        }
    }

    public string Name
    {
        get => _name.Value;
        set
        {
            CheckOwnership(allowJustAdded: false);
            _name.Value = value;
        }
    }

    public bool IsImplicit => Period != 0;

    // sync ticks
    public abstract uint Period { get; }

    public abstract uint Phase { get; }

    // worker pipeline wires every sync member, then OnInit, then the init phase ends. runs inside
    // User.OnStreamAdded's allocation block -xlinka
    internal void Initialize(User user)
    {
        Owner = user;
        InitializeWorker(user.World, user);
        OnInit();
        EndInitializationStageForMembers();
    }

    // no ownership checks, for setup during user init. after Initialize so members are wired
    internal void InitializeDefaults(bool active, string groupName)
    {
        _active.SetValueSilently(active, change: false);
        _groupName = groupName;
        if (Owner != null)
        {
            var groupIndex = Owner.StreamGroupManager.GetGroupIndex(groupName);
            _group.SetValueSilently(groupIndex, change: false);
            _oldGroup = groupIndex;
            Owner.StreamGroupManager.AssignToGroup(this, null);
            _groupAssigned = true;
        }

        // silent, no ownership check, no change handlers, but still sent. a peer already in the session gets this
        // stream by delta and drops data from an inactive one -xlinka
        _active.InvalidateSyncElement();
        _group.InvalidateSyncElement();
    }

    protected override void SyncMemberChanged(IChangeable member)
    {
        if (member != _group)
        {
            return;
        }

        if (Owner?.StreamGroupManager != null)
        {
            Owner.StreamGroupManager.AssignToGroup(this, _oldGroup);
            _groupAssigned = true;
            _oldGroup = GroupIndex;
        }

        if (World?.State == Lumora.Core.World.WorldState.Running && IsInitialized && _groupAssigned)
        {
            Owner?.StreamGroupManager?.StreamModified(this);
        }
    }

    public abstract bool IsExplicitUpdatePoint(ulong timePoint);

    public bool IsImplicitUpdatePoint(ulong timePoint)
    {
        if (!IsImplicit)
            return false;
        return (timePoint - Phase) % Period == 0;
    }

    protected void CheckOwnership(bool allowJustAdded = true)
    {
        if (World?.LocalUser != Owner && (Active || !Owner.WasStreamJustAdded(this) || !allowJustAdded))
        {
            throw new InvalidOperationException("A stream is changed by its owner only, apart from straight after it is added");
        }
    }

    public abstract void Encode(BinaryWriter writer);

    public abstract void Decode(BinaryReader reader, StreamMessage message);

    // every frame
    public virtual void Update()
    {
    }

    // members are wired, their init phase hasn't ended yet
    protected virtual void OnInit()
    {
    }

    public override string ParentHierarchyToString() => $"Stream:{GetType().Name}@{Owner?.UserName?.Value ?? "?"}";

    public override void Dispose()
    {
        // leave the send group before the fields dispose or the sender keeps encoding a dead RefID and receivers
        // cant decode the rest of the bloody group
        Owner?.StreamGroupManager?.RemoveStream(this);
        Owner = null!;
        base.Dispose();
    }
}
