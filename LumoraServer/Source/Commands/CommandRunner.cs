// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using Lumora.Server.Config;
using Lumora.Server.Host;
using Lumora.Server.Identity;
using Lumora.Server.Stats;

namespace Lumora.Server.Commands;

// main thread. every command finds its world again by number here, so a restart between typing and running is fine -
// xlinka
public sealed class CommandRunner
{
    private readonly ServerHost _host;
    private readonly IWorldOps _ops;
    private readonly IHostKeySession _key;
    private readonly Func<double> _now;
    private readonly Func<ConfigLoad> _reload;
    private readonly Func<ServerStats> _stats;
    private readonly string _version;
    private readonly Action<string, bool> _reply;

    public CommandRunner(ServerHost host, IWorldOps ops, IHostKeySession key, Func<double> now, Func<ConfigLoad> reload, Func<ServerStats> stats,
        string version, Action<string, bool> reply)
    {
        _host = host;
        _ops = ops;
        _key = key;
        _now = now;
        _reload = reload;
        _stats = stats;
        _version = version;
        _reply = reply;
    }

    public void Run(ServerCommand command)
    {
        try
        {
            Dispatch(command);
        }
        catch (Exception ex)
        {
            _reply($"{command.Verb} failed: {ex.Message}", true);
        }
    }

    private void Dispatch(ServerCommand c)
    {
        double now = _now();
        switch (c.Verb)
        {
            case "status":
                _reply(StatsText.Status(_stats(), _key.Describe(now).Split('\n')[0], _host.Stopping), false);
                return;
            case "worlds":
                _reply(StatsText.Worlds(_stats()), false);
                return;
            case "version":
                _reply(_version, false);
                return;
            case "key":
                _reply(_key.Describe(now), false);
                return;
            case "stop":
                _host.RequestStop(save: !c.Has("--nosave"), ExitCodes.Clean, now);
                _reply(c.Has("--nosave") ? "stopping without saving" : "stopping, saving first where the config says so", false);
                return;
            case "reload":
                Reload(now);
                return;
            case "start":
                Start(c, now);
                return;
            case "close":
            case "restart":
            case "save":
                Lifecycle(c, now);
                return;
            case "users":
                if (c.Args.Count == 0)
                {
                    int up = 0;
                    foreach (var slot in _host.Worlds)
                    {
                        if (!slot.IsUp)
                            continue;
                        up++;
                        _ops.Users(slot, _reply);
                    }
                    if (up == 0)
                        _reply("no world is running", false);
                    return;
                }
                if (Running(c.Args[0]) is { } usersOf)
                    _ops.Users(usersOf, _reply);
                return;
        }

        var world = Running(c.World);
        if (world == null)
            return;
        switch (c.Verb)
        {
            case "kick":
            case "ban":
            case "tempban":
            case "silence":
            case "unsilence":
                if (c.Args.Count == 0)
                {
                    _reply($"{c.Verb} who? {CommandTable.Find(c.Verb)!.Usage}", true);
                    return;
                }
                _ops.Moderate(world, c.Verb, c.Args[0], null, _reply);
                return;
            case "role":
                if (c.Args.Count < 2)
                {
                    _reply(CommandTable.Find("role")!.Usage, true);
                    return;
                }
                var role = RoleNames.Normalize(c.Args[1], out var problem);
                if (role == null)
                {
                    _reply(problem!, true);
                    return;
                }
                _ops.Moderate(world, "role", c.Args[0], role, _reply);
                return;
            case "unban":
                if (c.Args.Count == 0)
                {
                    _reply(CommandTable.Find("unban")!.Usage, true);
                    return;
                }
                _ops.Unban(world, c.Args[0], _reply);
                return;
            case "bans":
                _ops.Bans(world, _reply);
                return;
            case "roles":
                _ops.Roles(world, _reply);
                return;
            case "access":
                if (c.Args.Count == 0 || !TryAccess(c.Args[0], out var access))
                {
                    _reply("access is one of Public, Registered, Friends, FriendsOfFriends, Group (members only), GroupOpen (the group's session open to anyone), Private, LAN", true);
                    return;
                }
                _ops.Access(world, access, _reply);
                return;
            case "maxusers":
                if (c.Args.Count == 0 || !CommandBus.TryNumber(c.Args[0], out int max) || max < 1 || max > ServerConfig.MaxUsersCap)
                {
                    _reply($"maxusers takes a number from 1 to {ServerConfig.MaxUsersCap}", true);
                    return;
                }
                _ops.MaxUsers(world, max, _reply);
                return;
            case "name":
                if (c.Args.Count == 0)
                {
                    _reply("name <text>", true);
                    return;
                }
                _ops.Name(world, c.Rest(0), _reply);
                return;
            case "description":
                _ops.Description(world, c.Rest(0), _reply);
                return;
            case "hide":
                _ops.Hidden(world, true, _reply);
                return;
            case "show":
                _ops.Hidden(world, false, _reply);
                return;
            case "invite":
                if (c.Args.Count == 0 || !RoleNames.IsAccountId(c.Args[0]))
                {
                    _reply("invite takes an account id, U-...", true);
                    return;
                }
                _ops.Invite(world, c.Args[0], _reply);
                return;
            case "say":
                if (c.Args.Count == 0)
                {
                    _reply("say <text>", true);
                    return;
                }
                _ops.Say(world, c.Rest(0), _reply);
                return;
            default:
                _reply($"{c.Verb} isn't something the main thread runs", true);
                return;
        }
    }

    private HostedWorld? Running(string? query)
    {
        var slot = _host.Find(query);
        if (slot == null)
        {
            _reply(string.IsNullOrWhiteSpace(query) ? "which world?" : $"no world '{query}', worlds lists them", true);
            return null;
        }
        if (!slot.IsUp)
        {
            _reply($"{slot.Number} {slot.Name} is {ServerHost.Word(slot.State)}", true);
            return null;
        }
        return slot;
    }

    private void Lifecycle(ServerCommand c, double now)
    {
        string? target = c.Args.Count > 0 ? c.Args[0] : null;
        if (target == null)
        {
            _reply($"{c.Verb} which world? {CommandTable.Find(c.Verb)!.Usage}", true);
            return;
        }
        var slots = new List<HostedWorld>();
        if (string.Equals(target, "all", StringComparison.OrdinalIgnoreCase) && c.Verb != "close")
        {
            foreach (var slot in _host.Worlds)
            {
                if (c.Verb == "save" ? slot.State == SlotState.Running : slot.IsAlive)
                    slots.Add(slot);
            }
            if (slots.Count == 0)
            {
                _reply("nothing to " + c.Verb, true);
                return;
            }
        }
        else
        {
            var slot = _host.Find(target);
            if (slot == null)
            {
                _reply($"no world '{target}', worlds lists them", true);
                return;
            }
            slots.Add(slot);
        }
        foreach (var slot in slots)
        {
            switch (c.Verb)
            {
                case "close":
                    _host.CloseWorld(slot, now, save: !c.Has("--nosave"), _reply);
                    break;
                case "restart":
                    _host.BeginRestart(slot, now, "asked from the console", reply: _reply);
                    break;
                default:
                    if (_host.SaveWorld(slot, now, _reply) != null)
                        _reply($"{slot.Number} {slot.Name}: saving", false);
                    break;
            }
        }
    }

    private void Start(ServerCommand c, double now)
    {
        if (c.Args.Count == 0)
        {
            _reply(CommandTable.Find("start")!.Usage, true);
            return;
        }
        string what = c.Args[0];
        var config = _host.Config;
        WorldEntry? configured = null;
        if (CommandBus.TryNumber(what, out int number))
        {
            foreach (var entry in config.Worlds)
            {
                if (entry.Number == number)
                    configured = entry;
            }
        }
        else if (!what.Contains(':'))
        {
            foreach (var entry in config.Worlds)
            {
                if (string.Equals(entry.DisplayName, what, StringComparison.OrdinalIgnoreCase))
                    configured = entry;
            }
        }
        if (configured != null)
        {
            var started = _host.StartEntry(configured with { Enabled = true }, now);
            _reply(started == null ? $"{configured.Number} {configured.DisplayName} is already up" : $"{started.Number} {started.Name}: starting", started == null);
            return;
        }

        var source = WorldSource.Parse(what.Contains(':') ? what : "preset:" + what, config.BaseFolder, out var problem);
        if (source == null)
        {
            _reply(problem!, true);
            return;
        }
        var access = AccessChoice.Private;
        if (c.Option("--access") is { } accessText && (!TryAccess(accessText, out access) || Host.WorldAccess.IsGroup(access)))
        {
            _reply("--access is one of Public, Registered, Friends, FriendsOfFriends, Private, LAN. a group world comes from the config", true);
            return;
        }
        if (_key.State != KeyState.Ready)
        {
            _reply("no host token right now, nothing new can start", true);
            return;
        }
        int max = 16;
        if (c.Option("--max") is { } maxText && (!CommandBus.TryNumber(maxText, out max) || max < 1 || max > ServerConfig.MaxUsersCap))
        {
            _reply($"--max takes a number from 1 to {ServerConfig.MaxUsersCap}", true);
            return;
        }
        var adHoc = new WorldEntry
        {
            Source = source,
            Name = c.Option("--name"),
            Access = access,
            MaxUsers = max,
            SaveTo = SaveTarget.None,
            SaveOnStop = false,
            Restart = new RestartPolicy(0, 0, CrashPolicy.KeepClosed),
        };
        var slot = _host.AddAdHoc(adHoc, now);
        _reply($"{slot.Number} {slot.Name}: starting ({access}, not in the config, nothing saves)", false);
    }

    private void Reload(double now)
    {
        var load = _reload();
        foreach (var problem in load.Problems)
            _reply(problem.ToString(), true);
        if (load.Config == null)
        {
            _reply("config not reloaded, the running one stays", true);
            return;
        }
        var notes = _host.Reload(load.Config, now);
        foreach (var note in notes)
            _reply(note, false);
        _reply("config reloaded", false);
    }

    public static bool TryAccess(string? text, out AccessChoice access)
    {
        foreach (var value in Enum.GetValues<AccessChoice>())
        {
            if (string.Equals(value.ToString(), text?.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                access = value;
                return true;
            }
        }
        access = AccessChoice.Private;
        return false;
    }
}
