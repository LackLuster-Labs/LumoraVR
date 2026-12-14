// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Scripting;

namespace Lumora.Core.Components.Scripting;

// event keys include sender and sequence so concurrent senders cannot overwrite each other
// preserve per-sender order and never replay pre-join events - xlinka
[ComponentCategory("Hidden")]
public sealed class ScriptObjectSync : Component
{
    // everyone but the sender, otherwise the user whose id the event carries - xlinka
    public const string Everyone = "*";
    public const string NamedEventFunction = "NamedEvent";

    // a sender's own entries go once every machine has long had them
    public const double KeepSeconds = 10;

    [NonPersistent]
    public readonly SyncRef<User> Owner = new();

    [NonPersistent]
    public readonly SyncValueDictionary<string, string> Events = new();

    private readonly object _lock = new();
    private readonly List<(string Key, string Value)> _arrived = new();
    private readonly Dictionary<string, long> _taken = new(StringComparer.Ordinal);
    private readonly Queue<(string Key, double At)> _mine = new();
    private long _sent;
    private Grabbable? _grab;

    public int Ran { get; private set; }

    public override void OnAwake()
    {
        base.OnAwake();
        Events.OnKeyChanged += Heard;
    }

    public override void OnStart()
    {
        base.OnStart();
        // whatever came with the object is old news here
        foreach (var key in Events.Keys)
        {
            if (Split(key, out var sender, out long number) && number > _taken.GetValueOrDefault(sender, -1))
                _taken[sender] = number;
        }
        Follow(Slot?.GetComponent<Grabbable>());
    }

    public override void OnDestroy()
    {
        Follow(null);
        Events.OnKeyChanged -= Heard;
        base.OnDestroy();
    }

    private void Follow(Grabbable? grab)
    {
        if (ReferenceEquals(grab, _grab))
            return;
        if (_grab != null)
            _grab.OnLocalGrabbed -= Grabbed;
        _grab = grab;
        if (_grab != null)
            _grab.OnLocalGrabbed += Grabbed;
    }

    // the grabbing machine writes it, the way the scripts on it would ask for it
    private void Grabbed(IGrabbable grabbed)
    {
        if (World is not { LocalUser: { IsDestroyed: false } local } || IsDestroyed)
            return;
        if (_grab?.Grabber?.OwningUser is { } holder && !ReferenceEquals(holder, local))
            return;
        if (!ReferenceEquals(Owner.Target, local))
            Owner.Target = local;
    }

    // the set owner while theyre here, else the host, same answer on every machine - xlinka
    public User? CurrentOwner
    {
        get
        {
            if (Owner.Target is { IsDestroyed: false } set)
                return set;
            if (World is not { } world)
                return null;
            var users = new List<User>();
            world.GetAllUsers(users);
            foreach (var user in users)
            {
                if (!user.IsDestroyed && user.IsHost)
                    return user;
            }
            return null;
        }
    }

    public static string IdOf(User user) => user.ReferenceID.ToHexString();

    // who 0 = every other machine, 1 = the owner, 2 = every other but this one, which is just 0 here since the sender
    // runs its own copy. false when nobody was there to send it to - xlinka
    [SyncMethod]
    public bool Send(Slot? receiver, string? named, int who)
    {
        if (World is not { LocalUser: { IsDestroyed: false } local } || IsDestroyed || receiver == null || receiver.IsDestroyed || string.IsNullOrEmpty(named))
            return false;
        string to = Everyone;
        if (who == 1)
        {
            if (CurrentOwner is not { } owner || ReferenceEquals(owner, local))
                return false;
            to = IdOf(owner);
        }
        var key = IdOf(local) + ":" + (++_sent).ToString(CultureInfo.InvariantCulture);
        Events[key] = to + "\t" + receiver.ReferenceID.ToHexString() + "\t" + named;
        _mine.Enqueue((key, World.Time.TotalTime));
        return true;
    }

    // a key set here, or one that came in from another machine, decoded in order
    private void Heard(string key, string value)
    {
        lock (_lock)
            _arrived.Add((key, value));
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        if (World is not { } world)
            return;
        if (_grab == null || _grab.IsDestroyed)
            Follow(Slot?.GetComponent<Grabbable>());
        Forget(world);
        List<(string Key, string Value)>? arrived = null;
        lock (_lock)
        {
            if (_arrived.Count > 0)
            {
                arrived = new List<(string, string)>(_arrived);
                _arrived.Clear();
            }
        }
        if (arrived == null || world.LocalUser is not { IsDestroyed: false } local)
            return;
        var me = IdOf(local);
        foreach (var (key, value) in arrived)
        {
            if (!Split(key, out var sender, out long number) || sender == me)
                continue;
            if (number <= _taken.GetValueOrDefault(sender, -1))
                continue;
            _taken[sender] = number;
            Run(world, me, value);
        }
    }

    private static bool Split(string key, out string sender, out long number)
    {
        number = 0;
        int colon = key.LastIndexOf(':');
        sender = colon > 0 ? key[..colon] : string.Empty;
        return colon > 0 && long.TryParse(key.AsSpan(colon + 1), NumberStyles.None, CultureInfo.InvariantCulture, out number);
    }

    // a name starting with an underscore is the graph's own and never runs for another machine
    private void Run(World world, string me, string value)
    {
        var parts = value.Split('\t', 3);
        if (parts.Length != 3 || (parts[0] != Everyone && parts[0] != me) || parts[2].Length == 0 || parts[2][0] == '_')
            return;
        if (!RefID.TryParse(parts[1], out var id) || world.ReferenceController.GetObjectOrNull(id) is not Slot { IsDestroyed: false } receiver)
            return;
        var named = parts[2];
        foreach (var group in world.Scripts.Groups.On(receiver))
        {
            if (group.Runtime is not { CanRun: true } runtime || !Answers(runtime))
                continue;
            Ran++;
            runtime.Enqueue(runner => runner.CallFunction(NamedEventFunction, new object?[] { named }, out _));
        }
    }

    private static bool Answers(ScriptGroupRuntime runtime)
    {
        var functions = runtime.Runner.Compiled.Functions;
        for (int i = 0; i < functions.Count; i++)
        {
            var entry = functions[i];
            if (entry.Name == NamedEventFunction && entry.Signature.Inputs.Count == 1 && entry.Signature.Outputs.Count == 0)
                return true;
        }
        return false;
    }

    // the sender's own entries after every machine has long had them, removals the others ignore
    private void Forget(World world)
    {
        double now = world.Time.TotalTime;
        while (_mine.Count > 0 && now - _mine.Peek().At > KeepSeconds)
        {
            var (key, _) = _mine.Dequeue();
            if (Events.ContainsKey(key))
                Events.Remove(key);
        }
    }
}
