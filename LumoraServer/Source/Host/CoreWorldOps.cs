// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Lumora.Core;
using Lumora.Core.Components.Chat;
using Lumora.Core.Networking.Session;
using Lumora.Core.Security;
using Lumora.Server.Commands;
using Lumora.Server.Config;
using Lumora.Server.Terminal;

namespace Lumora.Server.Host;

// the world side of commands. every change goes into the world's own update and through the same rules as the same
// change made in the game: moderation asks, never a write past the person boundary - xlinka
public sealed class CoreWorldOps : IWorldOps
{
    private readonly CoreWorldBackend _backend;

    public CoreWorldOps(CoreWorldBackend backend)
    {
        _backend = backend;
    }

    private static bool Live(HostedWorld slot, Action<string, bool> reply, out CoreWorldHandle handle, out World world)
    {
        handle = (slot.Handle as CoreWorldHandle)!;
        world = handle?.World!;
        if (handle == null || world == null || world.IsDestroyed)
        {
            reply($"{slot.Number} {slot.Name} isn't running", true);
            return false;
        }
        return true;
    }

    private static string Title(HostedWorld slot) => Ansi.Strong(Ansi.OneLine(slot.Name));

    public void Users(HostedWorld slot, Action<string, bool> reply)
    {
        if (!Live(slot, reply, out var handle, out var world))
            return;
        var text = new StringBuilder();
        var people = new List<User>();
        foreach (var user in world.GetAllUsers())
        {
            if (user != null && !user.IsDestroyed && !user.IsHost)
                people.Add(user);
        }
        text.Append(Title(slot)).Append(": ").Append(people.Count).Append(people.Count == 1 ? " person" : " people");
        var gate = world.DataModelPermissions;
        foreach (var user in people)
        {
            string role = gate?.GetRole(user)?.Name ?? "?";
            string joined = handle.Joined.TryGetValue(user, out var at) ? TopRenderer.Since(at, DateTime.UtcNow) : "-";
            text.Append("\n  ").Append(Ansi.OneLine(user.UserName.Value).PadRight(20)).Append(' ').Append(role.PadRight(10))
                .Append(" ping ").Append(user.Ping.Value).Append(" ms  joined ").Append(joined);
            if (!string.IsNullOrEmpty(user.AccountId.Value))
                text.Append("  ").Append(user.AccountId.Value);
            if (!user.IsPresent.Value)
                text.Append("  away");
            if (user.IsSilenced.Value)
                text.Append("  silenced");
        }
        reply(text.ToString(), false);
    }

    // by account id, then exact name, then a name nobody else starts with - xlinka
    private static User? Who(World world, string query, out string? problem)
    {
        problem = null;
        var people = new List<User>();
        foreach (var user in world.GetAllUsers())
        {
            if (user != null && !user.IsDestroyed && !user.IsHost)
                people.Add(user);
        }
        foreach (var user in people)
        {
            if (string.Equals(user.AccountId.Value, query, StringComparison.Ordinal))
                return user;
        }
        var exact = people.FindAll(u => string.Equals(u.UserName.Value, query, StringComparison.OrdinalIgnoreCase));
        if (exact.Count == 1)
            return exact[0];
        if (exact.Count > 1)
        {
            problem = $"{exact.Count} people are called {query}, use the account id";
            return null;
        }
        var start = people.FindAll(u => (u.UserName.Value ?? string.Empty).StartsWith(query, StringComparison.OrdinalIgnoreCase));
        if (start.Count == 1)
            return start[0];
        problem = start.Count > 1 ? $"{start.Count} people start with {query}, say more" : $"nobody called {query} here";
        return null;
    }

    public void Moderate(HostedWorld slot, string verb, string who, string? role, Action<string, bool> reply)
    {
        if (!Live(slot, reply, out _, out var world))
            return;
        var act = verb switch
        {
            "kick" => ModerationAct.Kick,
            "ban" => ModerationAct.Ban,
            "tempban" => ModerationAct.TempBan,
            "silence" => ModerationAct.Silence,
            "unsilence" => ModerationAct.Unsilence,
            _ => ModerationAct.Role,
        };
        world.RunSynchronously(() =>
        {
            var user = Who(world, who, out var problem);
            if (user == null)
            {
                // someone not here can still be banned by account id, the door refuses them from then on - xlinka
                if (act == ModerationAct.Ban && RoleNames.IsAccountId(who))
                {
                    BanManager.AddBan(null, who, null, world);
                    reply($"{Ansi.Render(Title(slot), false)}: {who} banned", false);
                    return;
                }
                reply(problem ?? $"nobody called {who} here", true);
                return;
            }
            string name = Ansi.OneLine(user.UserName.Value);
            bool done = SessionModeration.Ask(world, user, act, role);
            string what = act == ModerationAct.Role ? $"{name} is now {role}" : $"{verb} {name}";
            reply(done ? $"{Ansi.Render(Title(slot), false)}: {what}"
                : $"{Ansi.Render(Title(slot), false)}: refused, this world's rules don't allow {(act == ModerationAct.Role ? $"{role} for {name}" : $"{verb} on {name}")}",
                !done);
        });
    }

    public void Unban(HostedWorld slot, string who, Action<string, bool> reply)
    {
        if (!Live(slot, reply, out _, out var world))
            return;
        world.RunSynchronously(() =>
        {
            string? account = RoleNames.IsAccountId(who) ? who : null;
            if (account == null)
            {
                foreach (var ban in BanManager.ListBans(world))
                {
                    if (string.Equals(ban.Username, who, StringComparison.OrdinalIgnoreCase))
                        account = ban.UserId;
                }
            }
            if (account == null || !BanManager.RemoveBanByUserId(account, world))
            {
                reply($"no ban for {who} on {Ansi.Render(Title(slot), false)}", true);
                return;
            }
            reply($"{Ansi.Render(Title(slot), false)}: {who} unbanned{(slot.Entry != null && Config(slot).Bans.Contains(account) ? ", but the config bans them again on the next start" : string.Empty)}", false);
        });
    }

    private static ServerConfig Config(HostedWorld slot) => (slot.Handle as CoreWorldHandle)?.Config ?? new ServerConfig();

    public void Bans(HostedWorld slot, Action<string, bool> reply)
    {
        if (!Live(slot, reply, out _, out var world))
            return;
        world.RunSynchronously(() =>
        {
            var bans = BanManager.ListBans(world);
            var text = new StringBuilder();
            text.Append(Title(slot)).Append(": ").Append(bans.Count).Append(bans.Count == 1 ? " ban" : " bans");
            foreach (var ban in bans)
            {
                text.Append("\n  ").Append(ban.UserId.Length > 0 ? ban.UserId : "(machine only)");
                if (ban.Username.Length > 0)
                    text.Append("  ").Append(Ansi.OneLine(ban.Username));
                if (Config(slot).Bans.Contains(ban.UserId))
                    text.Append("  (config)");
            }
            reply(text.ToString(), false);
        });
    }

    public void Roles(HostedWorld slot, Action<string, bool> reply)
    {
        if (!Live(slot, reply, out _, out var world))
            return;
        world.RunSynchronously(() =>
        {
            var gate = world.DataModelPermissions;
            var text = new StringBuilder();
            text.Append(Title(slot)).Append(" (").Append(world.Mode).Append("): ");
            if (gate != null)
            {
                var names = new List<string>();
                foreach (var role in gate.AssignableRolesFor(world.Mode))
                    names.Add(role.Name);
                text.Append(string.Join(", ", names));
            }
            var config = world.PermissionConfig;
            if (config != null)
            {
                foreach (var assignment in config.Assignments)
                {
                    if (assignment == null)
                        continue;
                    string id = assignment.AccountId.Value.Length > 0 ? assignment.AccountId.Value : "machine " + assignment.MachineId.Value;
                    text.Append("\n  ").Append(id).Append("  ").Append(assignment.Role.Value);
                }
            }
            reply(text.ToString(), false);
        });
    }

    // a group access keeps the group the world is on, else the config's - xlinka
    public void Access(HostedWorld slot, AccessChoice access, Action<string, bool> reply)
    {
        if (!Live(slot, reply, out var handle, out var world))
            return;
        world.RunSynchronously(() =>
        {
            var settings = world.Configuration;
            if (settings == null || world.IsDestroyed)
            {
                reply($"{slot.Number} {slot.Name} has no settings to change", true);
                return;
            }
            if (WorldAccess.IsGroup(access))
            {
                string current = settings.HostGroupId.Value ?? string.Empty;
                string group = current.Length > 0 ? current : slot.Entry.Group ?? string.Empty;
                if (group.Length == 0)
                {
                    reply($"{Ansi.Render(Title(slot), false)} isn't hosted for a group, give it group in the config first", true);
                    return;
                }
                if (string.Equals(group, handle.CheckedGroup, StringComparison.Ordinal))
                {
                    WorldAccess.Take(world, access, group, handle.GroupTag);
                    reply($"{Ansi.Render(Title(slot), false)}: access {access} for group {group}", false);
                    return;
                }
                // a group the open never checked, one a reload named, gets the open's check before anything moves
                _ = Task.Run(async () =>
                {
                    var (refusal, _, tag) = await _backend.MayHostFor(group).ConfigureAwait(false);
                    if (refusal != null)
                    {
                        reply($"{Ansi.Render(Title(slot), false)}: not moved onto group {group}, {refusal}", true);
                        return;
                    }
                    world.RunSynchronously(() =>
                    {
                        if (world.IsDestroyed)
                            return;
                        handle.CheckedGroup = group;
                        handle.GroupTag = tag;
                        WorldAccess.Take(world, access, group, tag);
                        reply($"{Ansi.Render(Title(slot), false)}: access {access} for group {group}", false);
                    });
                });
                return;
            }
            WorldAccess.Take(world, access, null, null);
            reply($"{Ansi.Render(Title(slot), false)}: access {access}", false);
        });
    }

    public void MaxUsers(HostedWorld slot, int max, Action<string, bool> reply)
        => Configure(slot, reply, settings => settings.MaxUsers.Value = max, $"up to {max} people");

    public void Name(HostedWorld slot, string name, Action<string, bool> reply)
    {
        string clean = name.Trim();
        if (clean.Length == 0 || clean.Length > 64)
        {
            reply("a name is 1 to 64 characters", true);
            return;
        }
        Configure(slot, reply, settings => settings.SessionName.Value = clean, $"named {Ansi.OneLine(clean)}");
    }

    public void Description(HostedWorld slot, string text, Action<string, bool> reply)
    {
        if (text.Length > 512)
        {
            reply("a description is at most 512 characters", true);
            return;
        }
        Configure(slot, reply, settings => settings.Description.Value = text, "description set");
    }

    public void Hidden(HostedWorld slot, bool hidden, Action<string, bool> reply)
        => Configure(slot, reply, settings => settings.HideFromSessionLists.Value = hidden, hidden ? "hidden from the list" : "back in the list");

    private static void Configure(HostedWorld slot, Action<string, bool> reply, Action<WorldSettings> change, string said)
    {
        if (!Live(slot, reply, out _, out var world))
            return;
        world.RunSynchronously(() =>
        {
            var settings = world.Configuration;
            if (settings == null || world.IsDestroyed)
            {
                reply($"{slot.Number} {slot.Name} has no settings to change", true);
                return;
            }
            using (world.EnterConfigEdit())
                change(settings);
            reply($"{Ansi.Render(Title(slot), false)}: {said}", false);
        });
    }

    public void Invite(HostedWorld slot, string accountId, Action<string, bool> reply)
    {
        if (!Live(slot, reply, out var handle, out _))
            return;
        _backend.Invite(handle, new[] { accountId }, reply);
    }

    public void Say(HostedWorld slot, string text, Action<string, bool> reply)
    {
        if (!Live(slot, reply, out _, out var world))
            return;
        world.RunSynchronously(() =>
        {
            var chat = WorldChat.For(world);
            bool sent = chat != null && chat.TrySend(text);
            reply(sent ? $"{Ansi.Render(Title(slot), false)}: said" : "the chat didn't take it, too long or too soon after the last line", !sent);
        });
    }
}
