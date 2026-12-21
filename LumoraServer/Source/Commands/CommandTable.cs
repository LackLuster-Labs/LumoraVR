// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Text;

namespace Lumora.Server.Commands;

// every command, its words and what it does. world commands act on the focused world unless -w names one - xlinka
public static class CommandTable
{
    public static readonly IReadOnlyList<CommandSpec> All = new[]
    {
        new CommandSpec("help", "help [command]", "what the commands are, or one in detail", false),
        new CommandSpec("status", "status", "uptime, worlds, people, the key and the frame", true),
        new CommandSpec("worlds", "worlds", "every world, its number, state, access and session", true),
        new CommandSpec("world", "world <number|name>", "focus a world, world commands act on it from then on", false, CommandArg.World),
        new CommandSpec("start", "start <entry|preset:Grid|published:<id>|item:<owner>/<folder>/<item>|file:<path>> [--access LAN|Private|...] [--name \"...\"] [--max n]",
            "start a config entry that is closed, or a new world just for this run", true, CommandArg.Start),
        new CommandSpec("close", "close <world> [--nosave]", "close a world, saving it first when its config saves", true, CommandArg.World),
        new CommandSpec("restart", "restart <world|all>", "save if it saves, close and open again", true, CommandArg.World),
        new CommandSpec("save", "save <world|all>", "save now, says saved and then synced once it's uploaded", true, CommandArg.World),
        new CommandSpec("users", "users [world]", "who is in a world, or in every world", true, CommandArg.World),
        new CommandSpec("kick", "kick <user> [-w world]", "kick someone, they can come back after a few minutes", true, CommandArg.User, TakesWorld: true),
        new CommandSpec("ban", "ban <user|U-id> [-w world]", "ban someone from this world for good", true, CommandArg.User, TakesWorld: true),
        new CommandSpec("tempban", "tempban <user> [-w world]", "ban someone until the server stops", true, CommandArg.User, TakesWorld: true),
        new CommandSpec("unban", "unban <U-id|name> [-w world]", "lift a ban on this world", true, TakesWorld: true),
        new CommandSpec("bans", "bans [-w world]", "this world's bans", true, TakesWorld: true),
        new CommandSpec("silence", "silence <user> [-w world]", "nobody hears them", true, CommandArg.User, TakesWorld: true),
        new CommandSpec("unsilence", "unsilence <user> [-w world]", "let them talk again", true, CommandArg.User, TakesWorld: true),
        new CommandSpec("role", "role <user> <role> [-w world]", "give someone a role, the world's mode decides which roles there are", true, CommandArg.User,
            CommandArg.Role, TakesWorld: true),
        new CommandSpec("roles", "roles [-w world]", "the roles this world offers and who has one", true, TakesWorld: true),
        new CommandSpec("access", "access <level> [-w world]", "Public, Registered, Friends, FriendsOfFriends, Group (members only), GroupOpen (open to anyone), Private or LAN", true, CommandArg.Access,
            TakesWorld: true),
        new CommandSpec("maxusers", "maxusers <n> [-w world]", "how many people fit, the server never counts", true, TakesWorld: true),
        new CommandSpec("name", "name <text> [-w world]", "the session's name in the list", true, TakesWorld: true),
        new CommandSpec("description", "description <text> [-w world]", "the session's description", true, TakesWorld: true),
        new CommandSpec("hide", "hide [-w world]", "out of the session list, invites and links still work", true, TakesWorld: true),
        new CommandSpec("show", "show [-w world]", "back in the session list", true, TakesWorld: true),
        new CommandSpec("invite", "invite <U-id> [-w world]", "invite someone to the world", true, TakesWorld: true),
        new CommandSpec("say", "say <text> [-w world]", "a chat line in the world from the server", true, TakesWorld: true),
        new CommandSpec("top", "top", "the live view, q to come back", false),
        new CommandSpec("log", "log level <category> <debug|info|warn|error|reset> | log filter [text]",
            "what reaches the console. engine lines show from warn up until their category or all is set, the log file always gets everything", false, CommandArg.Log),
        new CommandSpec("reload", "reload", "read config.json again, live settings take at once", true),
        new CommandSpec("key", "key", "the host key and token, never the key itself", true),
        new CommandSpec("version", "version", "the build this server runs, players need the same one", true),
        new CommandSpec("stop", "stop [--nosave]", "save what saves, leave the list, close and exit", true),
    };

    public static CommandSpec? Find(string? verb)
    {
        if (string.IsNullOrEmpty(verb))
            return null;
        foreach (var spec in All)
        {
            if (string.Equals(spec.Verb, verb, StringComparison.OrdinalIgnoreCase))
                return spec;
        }
        return null;
    }

    public static string Help(string? verb)
    {
        var text = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(verb))
        {
            var spec = Find(verb);
            if (spec == null)
                return $"no command '{verb}', type help for the list";
            text.Append(spec.Usage).Append('\n').Append("  ").Append(spec.Help);
            if (spec.TakesWorld)
                text.Append("\n  acts on the focused world, -w <number|name> picks another");
            return text.ToString();
        }
        int width = 0;
        foreach (var spec in All)
            width = System.Math.Max(width, spec.Verb.Length);
        text.Append("commands (help <command> for more):");
        foreach (var spec in All)
            text.Append("\n  ").Append(spec.Verb.PadRight(width + 2)).Append(spec.Help);
        return text.ToString();
    }
}
