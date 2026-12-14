// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.IO;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Persistence;

namespace Lumora.Core.Components.Utility;

// PerUserValue for a reference field, same per-peer divergence
[ComponentCategory("Utility/Values")]
[DefaultUpdateOrder(-100)]
[ComponentGenericTypes(GenericTypeGroup.WorldElements, typeof(Component))]
public class PerUserReference<T> : Component, IAuthoredDefault where T : class, IWorldElement
{
    // for users with no entry
    public readonly SyncRef<T> Default;

    public readonly Sync<bool> ClearOnUserLeave;

    // replicates in full to every peer
    public readonly SyncList<UserReferenceEntry<T>> Overrides;

    // driven with the local user's target. holds unless writes are Dropped, so a write lands in Written
    public readonly HoldingDriveRef<T> Target;

    // what a write to the driven ref does, same as PerUserValue
    public readonly Sync<PerUserWrite> Writes;

    private bool _hasLocal;
    private T? _local;
    // this users entry as it stood when a write was kept here instead of in the table, see PerUserValue
    private UserReferenceEntry<T>? _localEntry;
    private T? _localSeen;

    public PerUserReference()
    {
        Default = new SyncRef<T>(this);
        ClearOnUserLeave = new Sync<bool>(this, true);
        Overrides = new SyncList<UserReferenceEntry<T>>();
        Target = new HoldingDriveRef<T>(this) { LocalValueOnly = true };
        Writes = new Sync<PerUserWrite>(this, PerUserWrite.SetsDefault);
        Target.Holds = () => Writes.Value != PerUserWrite.Dropped;
        Target.RefSetHook = Written;
    }

    private void Written(SyncRef<T> reference, T value)
    {
        var user = World?.LocalUser;
        if (user == null)
            return;
        if (Writes.Value == PerUserWrite.SetsDefault && !HasOwn(user))
        {
            Default.Target = value;
            Target.SetValue(TargetFor(user));
            return;
        }
        // kept here only when the table refused it, same as PerUserValue
        _hasLocal = !TrySetOverride(user, value);
        _local = value;
        _localEntry = FindOverride(user);
        _localSeen = _localEntry?.Reference.Target;
        Target.SetValue(value);
    }

    private bool HasOwn(User user) => (_hasLocal && user == World?.LocalUser) || FindOverride(user) != null;

    private bool TrySetOverride(User user, T? target)
    {
        if (!Overrides.IsWriteAllowed())
            return false;
        try
        {
            return ReferenceEquals(SetOverride(user, target).Reference.Target, target);
        }
        catch (System.UnauthorizedAccessException)
        {
            return false;
        }
    }

    private bool TableMoved(User? user)
    {
        var entry = FindOverride(user);
        if (!ReferenceEquals(entry, _localEntry))
            return true;
        return entry != null && !ReferenceEquals(entry.Reference.Target, _localSeen);
    }

    // a write kept on this machine first, else the users entry, else Default
    public T? TargetFor(User? user)
    {
        if (_hasLocal && user != null && user == World?.LocalUser)
            return _local;
        var entry = FindOverride(user);
        return entry != null ? entry.Reference.Target : Default.Target;
    }

    public UserReferenceEntry<T> SetOverride(User user, T? target)
    {
        var entry = FindOverride(user);
        if (entry == null)
        {
            entry = Overrides.Add();
            entry.User.Target = user;
        }
        if (PerUserRows.KeyOf(user) is { } key && entry.UserKey.Value != key)
            entry.UserKey.Value = key;
        entry.Reference.Target = target!;
        return entry;
    }

    // raw target, see PerUserValue
    public void RemoveOverride(User user)
    {
        Overrides.RemoveAll(e => ReferenceEquals(e.User.RawTarget, user));
    }

    public UserReferenceEntry<T>? FindOverride(User? user)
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

    // the reference this machine drives, put back to Default once the drive moves off it, see PerUserValue
    private SyncRef<T>? _driven;

    // attached this session with no reference yet then pointed at one in a later update, that first one gives Default
    // its target. see PerUserValue
    private bool _takeDefault;
    private ulong _attachedUpdate;
    private bool _pointedLater;

    public override void OnAttach()
    {
        base.OnAttach();
        _takeDefault = Target.Target == null;
        _attachedUpdate = World?.Time.UpdateIndex ?? 0;
        Default.OnTargetChange += _ => _takeDefault = false;
        Target.OnTargetChange += _ => _pointedLater |= (World?.Time.UpdateIndex ?? 0) != _attachedUpdate;
    }

    void IAuthoredDefault.KeepDefault() => _takeDefault = false;

    // a save from before Writes existed keeps Dropped, see PerUserValue
    public override void Load(DataTreeNode node, LoadControl control)
    {
        base.Load(node, control);
        if (!Writes.ValueCameFromData)
            Writes.Value = PerUserWrite.Dropped;
    }

    public override void OnDestroy()
    {
        Target.SetValue(Default.Target);
        base.OnDestroy();
    }

    public override void OnUpdate(float delta)
    {
        FollowTarget();
        if (World is { IsAuthority: true } world)
            PerUserRows.NoteKeys(Overrides, world);
        if (_hasLocal && TableMoved(World?.LocalUser))
            _hasLocal = false;
        Target.SetValue(TargetFor(World?.LocalUser)!);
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
                old.Target = Default.Target;
            }
            catch (System.UnauthorizedAccessException)
            {
            }
        }
        if (_takeDefault && _pointedLater && Overrides.Count == 0 && now != null && Target.IsLinkValid)
        {
            _takeDefault = false;
            Default.Target = now.Target;
        }
    }

    // a loaded or pasted one finds the people already here, a returning person gets their row back, see PerUserValue
    public override void OnStart()
    {
        base.OnStart();
        if (World is { IsAuthority: true } world)
        {
            PerUserRows.RelinkAll(Overrides, world);
            PerUserRows.Sweep(Overrides, world, ClearOnUserLeave.Value);
        }
    }

    public override void OnUserJoined(User user)
    {
        base.OnUserJoined(user);
        if (World is { IsAuthority: true } world)
        {
            PerUserRows.Relink(Overrides, world, user);
            PerUserRows.Sweep(Overrides, world, ClearOnUserLeave.Value);
        }
    }

    public override void OnUserLeft(User user)
    {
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
