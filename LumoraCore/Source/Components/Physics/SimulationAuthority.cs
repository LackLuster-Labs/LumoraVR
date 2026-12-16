// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Lumora.Core.Components.Avatar;

namespace Lumora.Core.Components;

// host-selected priority is holder then wearer (or whoever a joint ties it to)/seat user then pusher then host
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
        ByBody.AddOrUpdate(body, this);
    }

    private static readonly ConditionalWeakTable<Component, SimulationAuthority> ByBody = new();

    internal static SimulationAuthority? Of(Component body) => ByBody.TryGetValue(body, out var authority) ? authority : null;

    // released here by this user, SimulatingUser still names them till the host updates but they dont run it any more
    private User? _letGoBy;

    public void LetGo(User? by)
    {
        if (_keepThrower || by == null)
            return;
        _letGoBy = by;
        Look();
    }

    public bool Gripped;

    public void Taken(User? by)
    {
        if (by != null && ReferenceEquals(_letGoBy, by))
            _letGoBy = null;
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

    // jointed bodies act as one group. the highest rank wins and a tie goes to the first body in reference order, so
    // one machine simulates them all and no joint is solved against a late pose
    // physics held ranks under held, it can be pulled on from any machine so it never
    // beats an item riding in a hand - xlinka
    private const int HeldRank = 5, GrippedRank = 4, WornRank = 3, SeatedRank = 2, PushedRank = 1;

    [ThreadStatic] private static List<RigidBody>? _claimGroup;
    [ThreadStatic] private static List<RigidBody>? _aheadGroup;
    [ThreadStatic] private static List<RigidBody>? _spreadGroup;

    private User? Wanted(World world)
    {
        var own = Claim(world, out int rank);
        if (rank < HeldRank && _body is RigidBody rigid && JointGraph.Linked(rigid))
            own = GroupClaim(world, rigid, own, rank);
        return own ?? world.LocalUser;
    }

    // what this body alone asks for, null when nobody does
    private User? Claim(World world, out int rank)
    {
        rank = 0;
        var slot = _body.Slot;
        if (slot == null)
            return null;
        _heldNow = Holder();
        if (_heldNow != null)
        {
            rank = HeldRank;
            return _heldNow;
        }
        if (Gripped && Gripper() is { } hand)
        {
            rank = GrippedRank;
            return hand;
        }
        if (slot.ActiveUser is { IsDestroyed: false } wearer)
        {
            rank = WornRank;
            return wearer;
        }
        // jointed to someones character it goes with them like something worn, only their machine has where they are
        // with no wait
        if (_body is RigidBody tied && JointGraph.TiedTo(tied) is { } rider)
        {
            rank = WornRank;
            return rider;
        }
        double now = Now(world);
        if (now - _seatCheckedAt > 2.0)
        {
            _seatCheckedAt = now;
            _seat = slot.GetComponentInParents<Seat>() ?? slot.GetComponentInChildren<Seat>(includeSelf: false);
        }
        if (_seat is { IsDestroyed: false } seat && seat.Occupant.Target is { IsDestroyed: false } sitter)
        {
            rank = SeatedRank;
            return sitter;
        }
        if (_toucher is { IsDestroyed: false } toucher)
        {
            bool keep = Touching(now)
                || (ReferenceEquals(_said.Target, toucher) && now - _touchedAt < PushedMost && !_settled());
            if (keep)
            {
                rank = PushedRank;
                return toucher;
            }
        }
        return null;
    }

    private static User? GroupClaim(World world, RigidBody self, User? own, int rank)
    {
        var group = _claimGroup ??= new List<RigidBody>();
        JointGraph.Group(self, group);
        User? best = null;
        int bestRank = 0;
        // two grips in one group, the user already simulating it keeps it
        var keeper = group.Count > 0 ? Of(group[0])?._said.Target : null;
        for (int i = 0; i < group.Count; i++)
        {
            var member = group[i];
            User? ask;
            int asks;
            if (ReferenceEquals(member, self))
            {
                ask = own;
                asks = rank;
            }
            else if (Of(member) is { } other)
                ask = other.Claim(world, out asks);
            else
                continue;
            if (ask != null && (asks > bestRank || (asks == GrippedRank && asks == bestRank && ReferenceEquals(ask, keeper))))
            {
                best = ask;
                bestRank = asks;
            }
        }
        group.Clear();
        return best;
    }

    // another body in the group is pushed here first, the whole group runs ahead with it
    private bool GroupAhead(World world)
    {
        if (_body is not RigidBody rigid || !JointGraph.Linked(rigid))
            return false;
        var group = _aheadGroup ??= new List<RigidBody>();
        JointGraph.Group(rigid, group);
        bool ahead = false;
        for (int i = 0; i < group.Count && !ahead; i++)
        {
            if (!ReferenceEquals(group[i], rigid) && Of(group[i]) is { } other)
                ahead = other.Ahead(world) || other.GrippedHere(world);
        }
        group.Clear();
        return ahead;
    }

    // the rest of the group decides again in the same update so the whole group changes hands at once, and
    // re-applies when running ahead here started or stopped
    private void Spread(bool changed, bool decided)
    {
        if (_body is not RigidBody rigid || !JointGraph.Linked(rigid))
            return;
        var group = _spreadGroup ??= new List<RigidBody>();
        JointGraph.Group(rigid, group);
        for (int i = 0; i < group.Count; i++)
        {
            if (ReferenceEquals(group[i], rigid) || Of(group[i]) is not { } other)
                continue;
            if (decided)
                other.Decide();
            other.Look();
            if (changed)
                other._changed?.Invoke();
        }
        group.Clear();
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
        return ((_localTouch | Gripped) && (Ahead(world) || GrippedHere(world))) || GroupAhead(world);
    }

    private User? Gripper() => _body is RigidBody { Gripped: { } item } ? item.PullingUser : null;

    // a local grab simulates here straight away, the host confirms it a round trip later. a different
    // user by then means they grabbed first. in a locked world jointed bodies wait for the host, the rest
    // of the group cant be moved here yet
    private bool GrippedHere(World world)
    {
        if (_body is not RigidBody { Gripped: not null } rigid || world.LocalUser is not { } local || !ReferenceEquals(Gripper(), local))
            return false;
        if (world.DataModelPermissions?.SocialLock == true && JointGraph.Linked(rigid))
            return false;
        double trip = (world.Session?.Connections?.PingToHost ?? 0) / 1000.0;
        return Now(world) - rigid.GrippedAt < System.Math.Max(0.25, trip * 2.0 + 0.1);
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
        bool ahead = (_localTouch | Gripped) && (Ahead(world) || GrippedHere(world));
        bool flipped = ahead != _ahead;
        if (flipped)
        {
            _ahead = ahead;
            _changed?.Invoke();
        }
        bool decided = world.IsAuthority && Decide();
        if (flipped || decided)
            Spread(flipped, decided);
        var said = _said.Target;
        bool hostHas = said == null || ReferenceEquals(said, world.IsAuthority ? world.LocalUser : HostOf(world));
        if (_localTouch || Touching(Now(world)) || !hostHas || _released != null || ahead)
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
