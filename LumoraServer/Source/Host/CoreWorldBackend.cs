// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Lumora.Core;
using Lumora.Core.Security;
using Lumora.Server.Config;
using Lumora.Server.Logging;
using Lumora.Server.Terminal;
using Lumora.Warden;

namespace Lumora.Server.Host;

// opens config worlds through the same doors the game's own host screens use, never focused, each on its own port
// when the config gives one - xlinka
public sealed class CoreWorldBackend : IWorldBackend
{
    private const int MaxPictureBytes = 64 * 1024;

    private readonly Engine _engine;
    private readonly Func<double> _clock;
    private readonly Action<ServerLogLevel, string, string> _log;
    private readonly string _dataFolder;
    private readonly List<CoreWorldHandle> _handles = new();
    private bool _inviteWarned;

    public CoreWorldBackend(Engine engine, Func<double> clock, Action<ServerLogLevel, string, string> log, string dataFolder)
    {
        _engine = engine;
        _clock = clock;
        _log = log;
        _dataFolder = dataFolder;
    }

    public IReadOnlyList<CoreWorldHandle> Handles => _handles;

    internal double Now() => _clock();

    internal void Log(ServerLogLevel level, string category, string text) => _log(level, category, text);

    public string LocalSavePath(WorldEntry entry)
        => Path.Combine(_dataFolder, "worlds", $"world-{entry.Number}.lworld");

    public IWorldHandle Open(WorldEntry entry, ServerConfig config, double now)
    {
        _handles.RemoveAll(h => h.Phase is WorldPhase.Gone or WorldPhase.Failed && h.ClosedByHost);
        var handle = new CoreWorldHandle(this, entry, config, now);
        _handles.Add(handle);

        var manager = _engine.WorldManager;
        // a group world opens closed and moves onto its group once it runs, the door never sees the level without
        // the id - xlinka
        var access = WorldAccess.IsGroup(entry.Access) ? World.WorldAccessLevel.Private : WorldAccess.Level(entry.Access);
        var choices = new WorldHostChoices(entry.Name, access, entry.MaxUsers, entry.Mode, entry.Mature) { Port = entry.Port };
        string name = entry.DisplayName;

        Func<WorldEntry, Task<(World?, string?)>> open;
        string from = entry.Source.ToString();
        // a world that saves locally picks up where its last save left it - xlinka
        string local = LocalSavePath(entry);
        if (entry.SaveTo == SaveTarget.Local && File.Exists(local))
        {
            open = _ => OnMain(() => OpenFile(manager, local, name, choices));
            from = "its last local save";
        }
        else
        {
            switch (entry.Source.Kind)
            {
                case WorldSourceKind.Preset:
                    open = _ => OnMain(() =>
                    {
                        var world = manager.HostNewWorld(entry.Source.Value, name, access, entry.MaxUsers, entry.Mode ?? WorldMode.Builder, null,
                            focus: false, mature: entry.Mature, port: entry.Port);
                        return world == null ? (null, "the game refused to host it, see the lines above") : (world, null);
                    });
                    break;
                case WorldSourceKind.File:
                    open = _ => OnMain(() => File.Exists(entry.Source.Value)
                        ? OpenFile(manager, entry.Source.Value, name, choices)
                        : (null, $"no saved world at {entry.Source.Value}"));
                    break;
                case WorldSourceKind.Published:
                    open = async _ =>
                    {
                        var opened = await PublishedWorlds.OpenAsync(entry.Source.Value, access, choices, focus: false).ConfigureAwait(false);
                        return (opened.World, opened.World == null ? PublishedWorldWords.Problem(opened.Code, opened.Message) : null);
                    };
                    break;
                default:
                    open = async _ =>
                    {
                        // a share link names no folder and a group's world answers to the group's rules, both read the
                        // item first - xlinka
                        string folder = entry.Source.ItemFolder;
                        if (folder.Length == 0 || entry.Source.IsGroupItem)
                        {
                            var client = _engine.CDNClient;
                            if (client == null)
                                return (null, "no account client to read the inventory with");
                            var found = await ItemLookup.FindAsync(client, entry.Source).ConfigureAwait(false);
                            if (found.Refusal != null)
                            {
                                handle.CantRetry = found.Final;
                                return (null, found.Refusal);
                            }
                            if (folder.Length == 0)
                                folder = found.Folder!;
                        }
                        handle.ItemFolder = folder;
                        var opened = await SavedWorldLink.OpenWorldAsync(entry.Source.Value, entry.Source.ItemOwner, folder, name, choices,
                            focus: false).ConfigureAwait(false);
                        return (opened.World, opened.Refusal);
                    };
                    break;
            }
        }

        if (WorldAccess.IsGroup(entry.Access) && entry.Group is { } groupId)
        {
            var inner = open;
            open = async e =>
            {
                var (refusal, final, tag) = await MayHostFor(groupId).ConfigureAwait(false);
                if (refusal != null)
                {
                    handle.CantRetry = final;
                    return (null, refusal);
                }
                handle.GroupTag = tag;
                handle.CheckedGroup = groupId;
                return await inner(e).ConfigureAwait(false);
            };
        }
        handle.Begin(open, from);
        return handle;
    }

    // a server only hosts for a group its owner may host for, Builder and up like in the game. the account service
    // says so by letting it read the members. Final when asking again can't change the answer - xlinka
    internal async Task<(string? Refusal, bool Final, string Tag)> MayHostFor(string groupId)
    {
        var client = _engine.CDNClient;
        if (client == null)
            return ("no account client to read the group with", false, string.Empty);
        var members = await client.GetGroupMembers(groupId).ConfigureAwait(false);
        if (members.Failed)
        {
            return members.Status == System.Net.HttpStatusCode.Forbidden
                ? ($"the key's owner has to be Builder or above in group {groupId} for a server to host for it", true, string.Empty)
                : ($"couldn't read group {groupId} ({(int)members.Status})", false, string.Empty);
        }
        return (null, false, await GroupTagOf(client, groupId).ConfigureAwait(false));
    }

    // the group's short tag for the session lists. who may join comes from the config's access, never the group's own
    // default - xlinka
    private static async Task<string> GroupTagOf(Lumora.Nexus.Cloud.Cdn.LumoraClient client, string groupId)
    {
        try
        {
            var info = await client.GetGroup(groupId).ConfigureAwait(false);
            if (info.Success && info.Data is { } group)
                return group.Tag ?? string.Empty;
        }
        catch (Exception)
        {
        }
        return string.Empty;
    }

    // opening runs through the empty userspace's own update, on the main thread, whatever thread asked - xlinka
    private Task<(World?, string?)> OnMain(Func<(World?, string?)> open)
    {
        var userspace = _engine.WorldManager?.UserspaceWorld;
        if (userspace == null)
            return Task.FromResult<(World?, string?)>((null, "no userspace to open worlds through"));
        var done = new TaskCompletionSource<(World?, string?)>(TaskCreationOptions.RunContinuationsAsynchronously);
        userspace.RunSynchronously(() =>
        {
            try
            {
                done.TrySetResult(open());
            }
            catch (Exception ex)
            {
                done.TrySetResult((null, ex.Message));
            }
        });
        return done.Task;
    }

    private static (World?, string?) OpenFile(Lumora.Core.Management.WorldManager manager, string path, string name, WorldHostChoices choices)
    {
        var world = manager.OpenSavedWorld(path, name, access: choices.Access, loaded: w => choices.Apply(w, name), focus: false, fixedPort: choices.Port,
            mature: choices.Mature);
        return world == null ? (null, $"couldn't open {path}") : (world, null);
    }

    public void Reconfigure(IWorldHandle handle, WorldEntry entry, ServerConfig config)
    {
        if (handle is not CoreWorldHandle core || core.World is not { } world)
            return;
        core.Entry = entry;
        core.Config = config;
        world.RunSynchronously(() =>
        {
            core.ApplySettings(world, entry, config);
            ApplyBans(world, config);
        });
    }

    // the config's bans join this world's own list, so the door refuses them before they're even in - xlinka
    internal void ApplyBans(World world, ServerConfig config)
    {
        if (config.Bans.Count == 0)
            return;
        var known = new HashSet<string>(StringComparer.Ordinal);
        foreach (var ban in BanManager.ListBans(world))
            known.Add(ban.UserId);
        foreach (var account in config.Bans)
        {
            if (!known.Contains(account))
                BanManager.AddBan(null, account, null, world);
        }
    }

    // a server can't picture its own view, the listing shows the world record's picture or nothing - xlinka
    internal void ListingPicture(CoreWorldHandle handle)
    {
        var client = _engine.CDNClient;
        var world = handle.World;
        var source = handle.Entry.Source;
        if (client == null || world == null || !client.IsAuthenticated || source.Kind is WorldSourceKind.Preset or WorldSourceKind.File)
            return;
        _ = Task.Run(async () =>
        {
            try
            {
                string? hash = null;
                if (source.Kind == WorldSourceKind.Published)
                {
                    var info = await client.GetPublishedWorld(source.Value).ConfigureAwait(false);
                    hash = info.Success ? info.Data?.ThumbnailHash : null;
                }
                else
                {
                    string folder = handle.ItemFolder ?? source.ItemFolder;
                    if (folder.Length == 0)
                        return;
                    var own = string.Equals(source.ItemOwner, InventorySync.Account, StringComparison.Ordinal);
                    var listing = own ? await Inventory.ListAsync(folder).ConfigureAwait(false)
                        : await Inventory.ListAsync(folder, source.ItemOwner).ConfigureAwait(false);
                    foreach (var entry in listing.Entries)
                    {
                        if (entry.Id == source.Value)
                            hash = entry.ThumbnailHash;
                    }
                }
                if (string.IsNullOrEmpty(hash))
                    return;
                var bytes = await client.FetchContent(hash).ConfigureAwait(false);
                if (!bytes.Success || bytes.Data == null || bytes.Data.Length == 0 || bytes.Data.Length > MaxPictureBytes)
                    return;
                string picture = Convert.ToBase64String(bytes.Data);
                world.RunSynchronously(() => world.Session?.UpdateMetadata(m => m.ThumbnailBase64 = picture));
            }
            catch (Exception ex)
            {
                _log(ServerLogLevel.Debug, LogCategories.World, $"listing picture for {Ansi.OneLine(handle.Entry.DisplayName)} not set: {ex.Message}");
            }
        });
    }

    // invites go out as friend messages through the social service, which a server doesn't run - xlinka
    internal void Invite(CoreWorldHandle handle, IReadOnlyList<string> accounts, Action<string, bool>? reply)
    {
        var world = handle.World;
        if (world == null)
            return;
        if (_engine.Social == null)
        {
            const string why = "invites go out as friend messages, and a server's host token can't send messages";
            if (reply != null)
                reply(why, true);
            else if (!_inviteWarned)
            {
                _inviteWarned = true;
                _log(ServerLogLevel.Warn, LogCategories.World, $"{Ansi.Strong(Ansi.OneLine(handle.Entry.DisplayName))}: config invites not sent, {why}");
            }
            return;
        }
        _ = Task.Run(async () =>
        {
            var outcomes = await Lumora.Core.Social.InviteSender.SendAsync(world, accounts).ConfigureAwait(false);
            foreach (var outcome in outcomes)
            {
                string line = outcome.Sent ? $"invited {outcome.UserId}" : $"invite to {outcome.UserId} not sent ({outcome.Problem})";
                if (reply != null)
                    reply(line, !outcome.Sent);
                else
                    _log(outcome.Sent ? ServerLogLevel.Info : ServerLogLevel.Warn, LogCategories.World, line);
            }
        });
    }
}
