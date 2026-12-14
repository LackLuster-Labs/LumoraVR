// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using Lumora.Core.Components.Scripting;
using Lumora.Core.Components.Touch;
using Lumora.Core.Input;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// request body changes on the owner because host writes are refused or overwritten
// host-only numbered requests run after scripts; the owner applies and acknowledges the newest, clearing older requests
// coalesce per-frame movement per kind; other requests beyond MaxAsksPerSecond drop and warn - xlinka
public sealed class ScriptUserAsks
{
    // same cap as a touch relay for the same reason, one users machine on the other end
    public const int MaxAsksPerSecond = TouchRelay.MaxActivationsPerSecond;

    // seconds in the relay, older requests are too stale to apply
    public const double KeepSeconds = 2.0;

    internal struct Request
    {
        public ScriptUserAskKind Kind;
        public float3 Vector;
        public floatQ Rotation;
        public float Amount;
        public float Seconds;
        public string? Text;
        public Slot? Target;
        public bool Flag;
        public Chirality Side;

        public Request(ScriptUserAskKind kind)
        {
            this = default;
            Kind = kind;
            Rotation = floatQ.Identity;
        }
    }

    private sealed class Person
    {
        public readonly List<Request> Waiting = new();
        public double WindowStart = double.NegativeInfinity;
        public int WindowCount;
    }

    private readonly World _world;
    private readonly List<ScriptUserRelay> _relays = new();
    private readonly Dictionary<User, Person> _people = new();
    private readonly Dictionary<int, double> _sentAt = new();
    private readonly List<User> _gone = new();
    private readonly List<int> _stale = new();
    private int _nextId;
    private bool _waiting;
    private double _nextSweep;
    private ScriptUserRelay? _mine;

    public int Sent { get; private set; }
    public int Folded { get; private set; }
    public int Dropped { get; private set; }

    internal ScriptUserAsks(World world)
    {
        _world = world;
    }

    internal void Register(ScriptUserRelay relay)
    {
        if (!_relays.Contains(relay))
            _relays.Add(relay);
    }

    internal void Unregister(ScriptUserRelay relay) => _relays.Remove(relay);

    internal static bool OnHost(ScriptContext ctx) => ctx.World.IsAuthority;

    // host only, for a visible remote user it can send the request to. a flow on any other machine can't reach them
    internal static bool Away(ScriptContext ctx, [NotNullWhen(true)] User? user)
        => OnHost(ctx) && ScriptReads.Visible(ctx, user) && !ReferenceEquals(user, ctx.World.LocalUser);

    // queued until the end of the script phase. false when it can't go, call already failed or warned
    internal static bool Send(ScriptContext ctx, User user, Request request) => ctx.World.Scripts.UserAsks.Queue(ctx, user, request);

    private bool Queue(ScriptContext ctx, User user, Request request)
    {
        if (ScriptReads.RootOf(user) == null)
        {
            ctx.Fail("the user has no body here");
            return false;
        }
        if (RelayOf(user) == null)
        {
            ctx.Fail($"{ScriptReads.Named(user)}'s machine has not taken on this world's scripts yet");
            return false;
        }
        if (!_people.TryGetValue(user, out var person))
        {
            person = new Person();
            _people[user] = person;
        }
        if (Group(request.Kind) == 0)
            request.Vector = ScriptUserActions.Bounded(request.Vector);
        if (Fold(person.Waiting, request))
        {
            Folded++;
            return true;
        }
        if (Group(request.Kind) < 0)
        {
            double now = _world.Time.TotalTime;
            if (now - person.WindowStart >= 1.0)
            {
                person.WindowStart = now;
                person.WindowCount = 0;
            }
            if (++person.WindowCount > MaxAsksPerSecond)
            {
                Dropped++;
                ctx.Fail($"too many asks of {ScriptReads.Named(user)} in a second");
                ctx.Warn(ScriptWarning.People, $"more than {MaxAsksPerSecond} asks of {ScriptReads.Named(user)} in a second; the rest were dropped");
                return false;
            }
        }
        person.Waiting.Add(request);
        _waiting = true;
        return true;
    }

    private static int Group(ScriptUserAskKind kind) => kind switch
    {
        ScriptUserAskKind.Push or ScriptUserAskKind.SetVelocity => 0,
        ScriptUserAskKind.Scale => 1,
        ScriptUserAskKind.PlaceHips or ScriptUserAskKind.PlaceFeet or ScriptUserAskKind.PlaceHead => 2,
        ScriptUserAskKind.TurnHips => 3,
        ScriptUserAskKind.SetGravity => 4,
        _ => -1,
    };

    // merges into the waiting request of its kind this frame, in its place. a push adds to that velocity whether set
    // or pushed, anything else replaces it
    private static bool Fold(List<Request> waiting, in Request request)
    {
        int group = Group(request.Kind);
        if (group < 0)
            return false;
        for (int i = 0; i < waiting.Count; i++)
        {
            var held = waiting[i];
            if (Group(held.Kind) != group)
                continue;
            if (request.Kind == ScriptUserAskKind.Push)
                held.Vector += request.Vector;
            else
                held = request;
            waiting[i] = held;
            return true;
        }
        return false;
    }

    internal void Flush()
    {
        if (!_waiting)
            return;
        _waiting = false;
        double now = _world.Time.TotalTime;
        foreach (var (user, person) in _people)
        {
            if (person.Waiting.Count == 0)
                continue;
            if (!user.IsDestroyed && RelayOf(user) is { } relay)
            {
                // host bookkeeping on the owner's component, needs the system scope
                using (_world.DataModelPermissions?.EnterSystemBypass())
                {
                    foreach (var request in person.Waiting)
                        Write(relay, request, now);
                }
            }
            person.Waiting.Clear();
        }
    }

    private void Write(ScriptUserRelay relay, in Request request, double now)
    {
        var ask = relay.Asks.Add();
        int id = ++_nextId;
        ask.Id.Value = id;
        ask.Kind.Value = request.Kind;
        ask.Vector.Value = request.Vector;
        ask.Rotation.Value = request.Rotation;
        ask.Amount.Value = request.Amount;
        ask.Seconds.Value = request.Seconds;
        ask.Text.Value = request.Text ?? string.Empty;
        ask.Target.Target = request.Target!;
        ask.Flag.Value = request.Flag;
        ask.Side.Value = request.Side;
        _sentAt[id] = now;
        Sent++;
    }

    internal void Update(double now)
    {
        if (!_world.IsAuthority)
        {
            // only created in a world with scripts, joining one without makes nothing
            if (_mine is not { IsDestroyed: false } && _world.ScriptsIfAny?.Groups.NodeCount > 0)
                _mine = ScriptUserRelay.For(_world);
            return;
        }
        Flush();
        if (_people.Count > 0)
        {
            _gone.Clear();
            foreach (var (user, person) in _people)
            {
                if (user.IsDestroyed || (person.Waiting.Count == 0 && now - person.WindowStart > 1.0))
                    _gone.Add(user);
            }
            foreach (var user in _gone)
                _people.Remove(user);
        }
        for (int i = _relays.Count - 1; i >= 0; i--)
        {
            var relay = _relays[i];
            if (relay.IsDestroyed)
                _relays.RemoveAt(i);
            else if (relay.Asks.Count > 0)
                Clear(relay, now);
        }
        // clears requests still out on a relay that left with its user
        if (_sentAt.Count > 0 && now >= _nextSweep)
        {
            _nextSweep = now + KeepSeconds;
            _stale.Clear();
            foreach (var (id, at) in _sentAt)
            {
                if (now - at > 2 * KeepSeconds)
                    _stale.Add(id);
            }
            foreach (int id in _stale)
                _sentAt.Remove(id);
        }
    }

    private void Clear(ScriptUserRelay relay, double now)
    {
        int taken = TakenBy(relay);
        var asks = relay.Asks;
        bool any = false;
        for (int i = 0; i < asks.Count && !any; i++)
        {
            int id = asks[i].Id.Value;
            any = id <= taken || !_sentAt.TryGetValue(id, out var at) || now - at > KeepSeconds;
        }
        if (!any)
            return;
        using (_world.DataModelPermissions?.EnterSystemBypass())
        {
            for (int i = asks.Count - 1; i >= 0; i--)
            {
                int id = asks[i].Id.Value;
                if (id > taken && _sentAt.TryGetValue(id, out var at) && now - at <= KeepSeconds)
                    continue;
                _sentAt.Remove(id);
                asks.RemoveAt(i);
            }
        }
    }

    private static int TakenBy(ScriptUserRelay relay)
        => relay.Taken.LastModifyingUser is { } writer && writer.AllocationID.Value == relay.ReferenceID.GetUserByte() ? relay.Taken.Value : 0;

    private ScriptUserRelay? RelayOf(User user)
    {
        byte owned = user.AllocationID.Value;
        var controller = _world.ReferenceController;
        for (int i = _relays.Count - 1; i >= 0; i--)
        {
            var relay = _relays[i];
            if (!relay.IsDestroyed && relay.ReferenceID.GetUserByte() == owned && controller?.BelowScriptFence(relay.ReferenceID) != false)
                return relay;
        }
        return null;
    }
}
