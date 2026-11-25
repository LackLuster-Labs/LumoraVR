// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.IO;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Persistence;

namespace Lumora.Core.Components.Utility;

[ComponentCategory("Utility/Values")]
[DefaultUpdateOrder(-100)]
[ComponentGenericTypes(GenericTypeGroup.Values)]
public class PerUserValue<T> : Component, IAuthoredDefault
{
    // for users with no entry
    public readonly Sync<T> Default;

    public readonly Sync<bool> ClearOnUserLeave;

    // what a write to the driven field does. SetsOwn makes a toggle or slider on it a per-user control
    public readonly Sync<PerUserWrite> Writes;

    // replicates in full to every peer
    public readonly SyncList<UserValueEntry<T>> Overrides;

    // driven with the local user's value. holds unless writes are Dropped, so a write lands in Written
    public readonly HoldingFieldDrive<T> Target;

    private bool _hasLocal;
    private T _local = default!;
    // this users entry as it stood when a write was kept here instead of in the table
    private UserValueEntry<T>? _localEntry;
    private T _localSeen = default!;
    private ChangeFollow? _follow;

    // the field this machine drives, put back to Default once the drive moves off it
    private IField<T>? _driven;

    // attached this session with no field then pointed at one later, which is how a user sets it up by hand. that
    // first field gives Default its value
    private bool _takeDefault;
    private ulong _attachedUpdate;
    private bool _pointedLater;

    public static bool IsValidGenericType => DrivenValueTypes.IsPrimitive(typeof(T));

    public PerUserValue()
    {
        Default = new Sync<T>(this, SyncCoder.GetDefault<T>());
        ClearOnUserLeave = new Sync<bool>(this, true);
        Writes = new Sync<PerUserWrite>(this, PerUserWrite.SetsDefault);
        Overrides = new SyncList<UserValueEntry<T>>();
        // per-peer divergence is the point, this must never generate sync data
        Target = new HoldingFieldDrive<T>(this) { LocalValueOnly = true };
        Target.Holds = () => Writes.Value != PerUserWrite.Dropped;
        Target.SetupValueSetHook(Written);
    }

    private void Written(SyncField<T> field, T value)
    {
        var user = World?.LocalUser;
        if (user == null)
            return;
        if (Writes.Value == PerUserWrite.SetsDefault && !HasOwn(user))
        {
            Default.Value = value;
            Target.SetValue(ValueFor(user));
            return;
        }
        // kept here only when the table refuses it. kept on every write it outlives a removed entry and the old value
        // sticks through every later write -xlinka
        _hasLocal = !TrySetOverride(user, value);
        _local = value;
        _localEntry = FindOverride(user);
        _localSeen = _localEntry != null ? _localEntry.Value.Value : default!;
        Target.SetValue(value);
    }

    // an entry, or a write kept here when the table refused it
    private bool HasOwn(User user) => (_hasLocal && user == World?.LocalUser) || FindOverride(user) != null;

    // a refused value write returns quietly, so the entry is read back
    private bool TrySetOverride(User user, T value)
    {
        if (!Overrides.IsWriteAllowed())
            return false;
        try
        {
            return EqualityComparer<T>.Default.Equals(SetOverride(user, value).Value.Value, value);
        }
        catch (System.UnauthorizedAccessException)
        {
            return false;
        }
    }

    // the users entry came, went or changed since a write was kept here so the table wins
    private bool TableMoved(User? user)
    {
        var entry = FindOverride(user);
        if (!ReferenceEquals(entry, _localEntry))
            return true;
        return entry != null && !EqualityComparer<T>.Default.Equals(entry.Value.Value, _localSeen);
    }

    public UserValueEntry<T> SetOverride(User user, T value)
    {
        var entry = FindOverride(user);
        if (entry == null)
        {
            entry = Overrides.Add();
            entry.User.Target = user;
        }
        if (PerUserRows.KeyOf(user) is { } key && entry.UserKey.Value != key)
            entry.UserKey.Value = key;
        entry.Value.Value = value;
        return entry;
    }

    // raw target, by the time a leave lands the user reads as gone and Target gives null, which would leave the entry
    // there for good
    public void RemoveOverride(User user)
    {
        Overrides.RemoveAll(e => ReferenceEquals(e.User.RawTarget, user));
    }

    public UserValueEntry<T>? FindOverride(User? user)
    {
        if (user == null)
            return null;
        foreach (var entry in Overrides.Elements)
        {
            if (entry.User.Target == user)
                return entry;
        }
        return null;
    }

    // a write kept on this machine first, else the users entry, else Default
    public T ValueFor(User? user)
    {
        if (_hasLocal && user != null && user == World?.LocalUser)
            return _local;
        var entry = FindOverride(user);
        return entry != null ? entry.Value.Value : Default.Value;
    }

    // a fresh one leaves its field as it was. with Default at the types zero one on a buttons Interactable, Enabled
    // or slot would switch the bloody button off for everyone without an entry and no beam could press it
    // only on the attaching machine, never once Default or an entry is set, never for a packages own KeepDefault -xlinka
    public override void OnAttach()
    {
        base.OnAttach();
        _takeDefault = Target.Target == null;
        _attachedUpdate = World?.Time.UpdateIndex ?? 0;
        Default.OnChanged += _ => _takeDefault = false;
        Target.OnTargetChange += _ => _pointedLater |= (World?.Time.UpdateIndex ?? 0) != _attachedUpdate;
    }

    void IAuthoredDefault.KeepDefault() => _takeDefault = false;

    // a save from before Writes existed gets the mode it ran with then, the fresh default is for new ones -xlinka
    public override void Load(DataTreeNode node, LoadControl control)
    {
        base.Load(node, control);
        if (!Writes.ValueCameFromData)
            Writes.Value = PerUserWrite.Dropped;
    }

    // a released drive leaves the field as this machine last showed it then the host sends its copy to everyone, so
    // one users own value becomes the whole sessions
    // a button off for its presser goes off for all, fucking great. so reset to Default first, same on every machine
    public override void OnDestroy()
    {
        _follow?.Clear();
        Target.SetValue(Default.Value);
        base.OnDestroy();
    }

    private void FollowTarget()
    {
        var now = Target.Target;
        if (ReferenceEquals(now, _driven))
            return;
        var old = _driven;
        _driven = now;
        if (old is { IsDestroyed: false, IsDriven: false } && World?.IsAuthority == true)
        {
            try
            {
                old.Value = Default.Value;
            }
            catch (System.UnauthorizedAccessException)
            {
            }
        }
        if (_takeDefault && _pointedLater && Overrides.Count == 0 && now != null && Target.IsLinkValid)
        {
            _takeDefault = false;
            Default.Value = now.Value;
        }
    }

    public override void OnChanges()
    {
        base.OnChanges();
        FollowTarget();
        if (World is { IsAuthority: true } world)
            PerUserRows.NoteKeys(Overrides, world);
        if (_hasLocal && TableMoved(World?.LocalUser))
            _hasLocal = false;
        var follow = _follow ??= new ChangeFollow(this);
        follow.Begin();
        follow.AddList(Overrides);
        for (int i = 0; i < Overrides.Count; i++)
        {
            var entry = Overrides[i];
            if (entry == null)
                continue;
            follow.AddRef(entry.User);
            follow.Add(entry.Value);
        }
        follow.Add(Target.Target);
        follow.End();

        follow.BeginQuiet();
        try
        {
            Target.SetValue(ValueFor(World?.LocalUser));
        }
        finally
        {
            follow.EndQuiet();
        }
    }

    // a loaded or pasted one finds the people already here, the rows for nobody here are swept
    // started after a leave it never heard of, that row goes now too -xlinka
    public override void OnStart()
    {
        base.OnStart();
        if (World is { IsAuthority: true } world)
        {
            PerUserRows.RelinkAll(Overrides, world);
            PerUserRows.Sweep(Overrides, world, ClearOnUserLeave.Value);
        }
    }

    // on a join the table arrives before the local user is known. a returning person gets their row back
    public override void OnUserJoined(User user)
    {
        base.OnUserJoined(user);
        if (World is { IsAuthority: true } world)
        {
            PerUserRows.Relink(Overrides, world, user);
            PerUserRows.Sweep(Overrides, world, ClearOnUserLeave.Value);
        }
        MarkChangeDirty();
    }

    public override void OnUserLeft(User user)
    {
        // authority only, a list edit run on every machine fights itself. engine upkeep or the social freeze refuses
        // it and throws -xlinka
        if (World is not { IsAuthority: true } world)
            return;
        if (!ClearOnUserLeave.Value)
            PerUserRows.KeepKey(Overrides, world, user);
        else
        {
            using (world.DataModelPermissions?.EnterSystemBypass())
                RemoveOverride(user);
        }
        PerUserRows.Sweep(Overrides, world, ClearOnUserLeave.Value);
    }
}
