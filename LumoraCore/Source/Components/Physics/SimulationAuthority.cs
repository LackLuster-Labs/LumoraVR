// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Lumora.Core.Components.Avatar;

namespace Lumora.Core.Components;

// host-selected priority is holder then wearer/seat user then pusher then host
// local holders and pushers take over straight away instead of waiting on the bloody host assignment - xlinka
internal sealed class SimulationAuthority
{
    private readonly Component _body;
    private readonly SyncRef<User> _said;
    private readonly Func<bool> _settled;
    private readonly Action? _changed;

    // keepThrower means a thrown soft body stays with the thrower a moment while its shape catches up
    // a rigid body goes to the host on release, the throw velocity is handed off there
    private readonly bool _keepThrower;

    public SimulationAuthority(Component body, SyncRef<User> said, Func<bool> settled, Action? changed = null, bool keepThrower = true)
    {
        _body = body;
        _said = said;
        _settled = settled;
        _changed = changed;
        _keepThrower = keepThrower;
        said.OnTargetChange += _ => _letGoBy = null;
    }

    // released here by this user, SimulatingUser still names them till the host updates but they dont run it any more
    private User? _letGoBy;

    public void LetGo(User? by)
    {
        if (_keepThrower || by == null)
            return;
        _letGoBy = by;
        Look();
    }

    // a touch counts this long after the last step it was seen in
    private const double TouchHold = 0.25;

    // pushed and let be, the pusher keeps it till it settles, this long at most
    private const double PushedMost = 5.0;

    // let go, the hand that threw it keeps it a moment while everyone else catches up with the throw it saw first
    private const double ReleaseGrace = 0.4;

    private User? _toucher;
    private double _touchedAt = double.NegativeInfinity;
    private User? _heldNow;
    private User? _lastHolder;
    private User? _released;
    private double _releasedAt = double.NegativeInfinity;
    private Seat? _seat;
    private double _seatCheckedAt = double.NegativeInfinity;
    private User? _host;
    private bool _localTouch;
    private double _localTouchSince;
    private bool _ahead;

    private World? World => _body.World;

    private static double Now(World world) => world.Time.TotalTime;

    public User? Holder()
    {
        var slot = _body.Slot;
        var root = slot?.ActiveUserRoot;
        if (root == null)
            return null;
        for (var s = slot; s != null; s = s.Parent)
        {
            if (ReferenceEquals(s, root.Slot))
                break;
            if (s.GetComponent<Grabbable>() is { IsDestroyed: false } grabbable && grabbable.Grabber?.OwningUser is { IsDestroyed: false } user)
                return user;
        }
        return null;
    }

    // a user's body hit this one this step. called on every machine that sees it, for the local user and remote
    // stand-ins
    // the current pusher keeps it while still pushing
    public void Touched(User user)
    {
        var world = World;
        if (world == null || user == null || user.IsDestroyed)
            return;
        double now = Now(world);
        bool current = _toucher is { IsDestroyed: false } && now - _touchedAt <= TouchHold;
        if (current && !ReferenceEquals(_toucher, user))
            return;
        _toucher = user;
        _touchedAt = now;
        Watch(world);
        if (ReferenceEquals(user, world.LocalUser) && !_localTouch)
        {
            _localTouch = true;
            _localTouchSince = now;
            _changed?.Invoke();
        }
    }

    private bool Touching(double now) => _toucher is { IsDestroyed: false } && now - _touchedAt <= TouchHold;

    private User? Wanted(World world)
    {
        var slot = _body.Slot;
        if (slot == null)
            return world.LocalUser;
        _heldNow = Holder();
        if (_heldNow != null)
            return _heldNow;
        if (slot.ActiveUser is { IsDestroyed: false } wearer)
            return wearer;
        double now = Now(world);
        if (now - _seatCheckedAt > 2.0)
        {
            _seatCheckedAt = now;
            _seat = slot.GetComponentInParents<Seat>() ?? slot.GetComponentInChildren<Seat>(includeSelf: false);
        }
        if (_seat is { IsDestroyed: false } seat && seat.Occupant.Target is { IsDestroyed: false } sitter)
            return sitter;
        if (_toucher is { IsDestroyed: false } toucher)
        {
            bool keep = Touching(now)
                || (ReferenceEquals(_said.Target, toucher) && now - _touchedAt < PushedMost && !_settled());
            if (keep)
                return toucher;
        }
        return world.LocalUser;
    }

    // host only, sets the simulating user. true when it changed
    public bool Decide()
    {
        var world = World;
        if (world == null || !world.IsAuthority || _body.IsDestroyed)
            return false;
        var wanted = Wanted(world);
        var said = _said.Target;
        double now = Now(world);
        if (_heldNow != null)
            _lastHolder = _heldNow;
        else if (_lastHolder != null)
        {
            _released = _lastHolder;
            _releasedAt = now;
            _lastHolder = null;
        }
        if (_keepThrower && _released != null && ReferenceEquals(said, _released) && !said!.IsDestroyed && !ReferenceEquals(wanted, said)
            && now - _releasedAt < ReleaseGrace && !_settled())
            return false;
        _released = null;
        if (ReferenceEquals(wanted, said))
            return false;
        using (world.DataModelPermissions?.EnterSystemBypass())
            _said.Target = wanted!;
        return true;
    }

    // true when this machine simulates it, named, or the host with nobody named, or holding or pushing it here
    public bool Runs()
    {
        var world = World;
        var local = world?.LocalUser;
        if (world == null || local == null)
            return false;
        var said = _said.Target;
        if (said is { IsDestroyed: true } || (said != null && ReferenceEquals(said, _letGoBy)))
            said = null;
        if (ReferenceEquals(said, local) || (said == null && world.IsAuthority))
            return true;
        if (_body.Slot?.ActiveUser == local && ReferenceEquals(Holder(), local))
            return true;
        return Ahead(world);
    }

    // PUSHED HERE FIRST
    // the local user's push runs here for one round trip before the host confirms
    // if the host still names someone else by then, they pushed first as the host saw it and it's theirs
    private bool Ahead(World world)
    {
        // a locked world only takes a bodys motion from whoever the host named on it, no running ahead there
        if (!_localTouch || !ReferenceEquals(_toucher, world.LocalUser) || world.DataModelPermissions?.SocialLock == true)
            return false;
        double now = Now(world);
        if (!Touching(now))
            return false;
        double trip = (world.Session?.Connections?.PingToHost ?? 0) / 1000.0;
        return now - _localTouchSince < System.Math.Max(0.25, trip * 2.0 + 0.1);
    }

    // the user whose stream this machine follows when it doesn't simulate
    public User? Source()
    {
        var world = World;
        if (world == null)
            return null;
        var said = _said.Target;
        if (said is { IsDestroyed: true } || (said != null && ReferenceEquals(said, _letGoBy)))
            said = null;
        return said ?? HostOf(world);
    }

    public User? HostOf(World world)
    {
        if (_host is { IsDestroyed: false } known && known.IsHost)
            return known;
        _host = null;
        foreach (var user in world.GetAllUsers())
        {
            if (user != null && !user.IsDestroyed && user.IsHost)
            {
                _host = user;
                break;
            }
        }
        return _host;
    }

    // WATCHED
    // a body someone else may be simulating is checked every frame until it's back with the host and at rest. an
    // untouched body costs nothing
    private bool _watched;

    // something that might change the simulating user happened, a grab or seat, recheck from the next frame
    public void Look()
    {
        if (World is { } world)
            Watch(world);
    }

    private void Watch(World world)
    {
        if (_watched)
            return;
        _watched = true;
        Watcher.For(world).Add(this);
    }

    // false once there is nothing left to look after
    private bool Tick()
    {
        var world = World;
        if (world == null || _body.IsDestroyed)
            return false;
        if (_localTouch && !Touching(Now(world)))
        {
            _localTouch = false;
            _changed?.Invoke();
        }
        bool ahead = Ahead(world);
        if (ahead != _ahead)
        {
            _ahead = ahead;
            _changed?.Invoke();
        }
        if (world.IsAuthority)
            Decide();
        var said = _said.Target;
        bool hostHas = said == null || ReferenceEquals(said, world.IsAuthority ? world.LocalUser : HostOf(world));
        if (_localTouch || Touching(Now(world)) || !hostHas || _released != null)
            return true;
        _watched = false;
        return false;
    }

    private sealed class Watcher
    {
        private static readonly ConditionalWeakTable<World, Watcher> All = new();
        private readonly World _world;
        private readonly List<SimulationAuthority> _bodies = new();
        private readonly Action _tick;
        private bool _queued;

        private Watcher(World world)
        {
            _world = world;
            _tick = Tick;
        }

        public static Watcher For(World world) => All.GetValue(world, static w => new Watcher(w));

        public void Add(SimulationAuthority body)
        {
            _bodies.Add(body);
            Queue();
        }

        private void Queue()
        {
            if (_queued || _world.IsDisposed)
                return;
            _queued = true;
            _world.RunInUpdates(1, _tick);
        }

        private void Tick()
        {
            _queued = false;
            for (int i = _bodies.Count - 1; i >= 0; i--)
            {
                if (!_bodies[i].Tick())
                    _bodies.RemoveAt(i);
            }
            if (_bodies.Count > 0)
                Queue();
        }
    }
}
