// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading;
using Lumora.Core.Localization;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Networking.Web;

namespace Lumora.Core.Components.Network;

// only the handling machine opens connections after consent
// save the account identity rather than session user or machine name for host relinking - xlinka
public abstract class HandledConnection : Component
{
    [NonPersistent]
    public readonly SyncRef<User> HandlingUser = new();

    // world-supplied text for the prompt, shown as such, decides nothing
    public readonly Sync<string> AccessReason = new();

    [HideInInspector]
    protected readonly Sync<string> HandlingAccount = new();

    private bool _hadTarget;
    private int _seenAccessVersion;
    private int _decisions;
    private bool _asking;

    public bool ShouldAnyoneBeHandling => Slot.IsActive && Enabled.Value && HandlingUser.Target != null;

    public bool ShouldBeHandling
        => Slot.IsActive && Enabled.Value && HandlingUser.Target is { } user && ReferenceEquals(user, World.LocalUser);

    protected abstract bool IsConfigurationValid { get; }

    protected abstract bool IsHandling { get; }

    protected abstract void StartHandling();

    // while handling and still wanted, settings may have changed
    protected abstract void UpdateConfiguration();

    // also runs from OnDestroy, where SetStatus writes nothing
    protected abstract void StopHandling();

    // nobody handling, the host clears status a departed machine left set
    protected abstract void ClearStatus();

    // allows the running connection depends on. revoking one in settings ends it next frame, the user must not have
    // to wait for someone to leave the world
    protected virtual IReadOnlyList<AccessTarget>? Allowances => null;

    protected static WebAccess Access => ScriptWebClient.Shared.Access;

    protected static string Asker => "WebAccess.Asker.Object".AsLocale("a world object").Resolve();

    protected string Requester => "graph:" + ReferenceID.GetUserByte();

    public override void OnAwake()
    {
        base.OnAwake();
        HandlingAccount.MarkHostOnly();
    }

    public override void OnStart()
    {
        base.OnStart();
        Slot.ActiveChanged += SlotActiveChanged;
    }

    private void SlotActiveChanged(Slot slot) => MarkChangeDirty();

    public override void OnUserLeft(User user)
    {
        base.OnUserLeft(user);
        MarkChangeDirty();
    }

    public override void OnChanges()
    {
        base.OnChanges();
        KeepAccount();

        bool wanted = ShouldBeHandling && IsConfigurationValid;
        if (wanted != IsHandling)
        {
            if (wanted)
                StartHandling();
            else
                StopHandling();
        }
        else if (wanted)
            UpdateConfiguration();

        if (World.IsAuthority && !ShouldAnyoneBeHandling)
            ClearStatus();
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        WatchAccess();
        if (!World.IsAuthority)
            return;
        if (HandlingUser.Target == null)
            GiveBack();
        if (!ShouldAnyoneBeHandling)
            ClearStatus();
    }

    private void WatchAccess()
    {
        if (!IsHandling || _asking)
            return;
        int version = Access.Version;
        if (version == _seenAccessVersion)
            return;
        _seenAccessVersion = version;
        if (Allowances == null || Decisions() == _decisions)
            return;
        AccessChanged();
    }

    // re-asking returns decided answers at once, a socket only ever opens after an allow
    protected virtual void AccessChanged()
    {
        StopHandling();
        if (ShouldBeHandling && IsConfigurationValid)
            StartHandling();
    }

    // prompt pending. the answer gets stored before the caller sees it and cant read as a change, restarting on it
    // opens the bloody port twice
    protected void NoteAsking() => _asking = true;

    // world thread, answer applied. an allow revoked while the answer was in flight closes what it opened
    protected void NoteAnswered(bool opened)
    {
        _asking = false;
        _seenAccessVersion = Access.Version;
        _decisions = Decisions();
        if (opened && Allowances is { } targets)
        {
            foreach (var target in targets)
            {
                if (!Access.TryGetDecision(target, out bool allowed) || !allowed)
                {
                    AccessChanged();
                    return;
                }
            }
        }
    }

    // hands what an answer opened off the frame to the world thread. a closing world silently bins queued work,
    // cheers for that
    // so first one wins, the world thread takes it or the stop releases it, a closing world stops everything
    protected static void Deliver(World world, CancellationToken stop, Action take, Action letGo)
    {
        int settled = 0;
        world.RunSynchronously(() =>
        {
            if (Interlocked.Exchange(ref settled, 1) == 0)
                take();
        });
        stop.Register(() =>
        {
            if (Interlocked.Exchange(ref settled, 1) == 0)
                letGo();
        });
    }

    private int Decisions()
    {
        int decisions = 0;
        if (Allowances is { } targets)
        {
            foreach (var target in targets)
                decisions = decisions * 3 + (Access.TryGetDecision(target, out bool allowed) ? (allowed ? 2 : 1) : 0);
        }
        return decisions;
    }

    public override void OnDestroy()
    {
        if (Slot != null)
            Slot.ActiveChanged -= SlotActiveChanged;
        if (IsHandling)
            StopHandling();
        base.OnDestroy();
    }

    // a user leaving only dangles the ref, the account stays. clearing the ref on purpose clears the account too
    private void KeepAccount()
    {
        if (!World.IsAuthority)
            return;
        if (HandlingUser.Target is { } user)
        {
            _hadTarget = true;
            string account = user.AccountId.Value ?? string.Empty;
            if (HandlingAccount.Value != account)
                HandlingAccount.Value = account;
        }
        else if (_hadTarget && HandlingUser.Value.IsNull)
        {
            _hadTarget = false;
            HandlingAccount.Value = string.Empty;
        }
        else
            GiveBack();
    }

    private void GiveBack()
    {
        string account = HandlingAccount.Value;
        if (string.IsNullOrEmpty(account) || (_hadTarget && HandlingUser.Value.IsNull))
            return;
        foreach (var user in World.GetAllUsers())
        {
            if (user is { IsDestroyed: false } && user.AccountId.Value == account)
            {
                HandlingUser.Target = user;
                return;
            }
        }
    }

    // writes only on change and quietly, a refused status write must not log every frame
    protected void SetStatus<T>(Sync<T> field, T value)
    {
        if (IsDestroyed || World == null || World.IsDisposed || EqualityComparer<T>.Default.Equals(field.Value, value))
            return;
        if (field.IsWriteAllowedQuietly())
            field.Value = value;
    }
}
