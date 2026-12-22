// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Lumora.Core;
using Lumora.Core.Networking.Session;
using Lumora.Core.Persistence;
using Lumora.Server.Config;
using Lumora.Server.Logging;
using Lumora.Server.Terminal;
using Lumora.Warden;

namespace Lumora.Server.Host;

// one world the game really opened. the session, its people and its saves, all reached on the main thread or from
// inside the world's own update - xlinka
public sealed class CoreWorldHandle : IWorldHandle
{
    public static readonly TimeSpan OpenLimit = TimeSpan.FromMinutes(5);
    private const double PeopleEvery = 0.5;
    private const double AwayEvery = 10;

    private readonly CoreWorldBackend _backend;
    private readonly double _openedAt;
    private volatile World? _world;
    private volatile string? _openProblem;
    private volatile bool _openDone;
    private bool _wasRunning;
    private bool _settled;
    private double _nextPeople;
    private double _nextAway;
    private readonly Dictionary<User, double> _awaySince = new();
    private readonly HashSet<User> _seen = new();
    private readonly Dictionary<User, string> _names = new();
    private readonly List<(SaveJob Job, string ItemId, bool Seen)> _syncing = new();

    public WorldEntry Entry { get; set; }
    public ServerConfig Config { get; set; }
    public World? World => _world;
    public bool ClosedByHost { get; private set; }
    public bool CantRetry { get; set; }
    public string? Problem { get; private set; }
    public string? OpenedFrom { get; private set; }
    public Dictionary<User, DateTime> Joined { get; } = new();
    // the group's short tag from the read before opening, empty when it said nothing - xlinka
    public string? GroupTag { get; set; }
    // the one group the key owner's right to host for was checked for, a reload can name another - xlinka
    public string? CheckedGroup { get; set; }
    // the folder an inventory world was found in, a share link leaves it out of the config - xlinka
    public string? ItemFolder { get; set; }

    public CoreWorldHandle(CoreWorldBackend backend, WorldEntry entry, ServerConfig config, double now)
    {
        _backend = backend;
        Entry = entry;
        Config = config;
        _openedAt = now;
    }

    public WorldPhase Phase
    {
        get
        {
            var world = _world;
            if (world == null)
            {
                if (!_openDone)
                    return WorldPhase.Opening;
                Problem ??= _openProblem ?? "it didn't open";
                return WorldPhase.Failed;
            }
            if (world.IsDestroyed || world.IsDisposed)
            {
                if (!_wasRunning)
                    Problem ??= "it closed while opening";
                return _wasRunning ? WorldPhase.Gone : WorldPhase.Failed;
            }
            if (world.State == World.WorldState.Failed)
            {
                Problem ??= world.InitializationFailureReason;
                return _wasRunning ? WorldPhase.Gone : WorldPhase.Failed;
            }
            if (world.State == World.WorldState.Running && !world.IsSessionStartPending)
                return WorldPhase.Running;
            return WorldPhase.Opening;
        }
    }

    public int People
    {
        get
        {
            var world = _world;
            return world == null || world.IsDestroyed ? 0 : System.Math.Max(0, world.UserCount - 1);
        }
    }

    // OPENING - xlinka

    internal void Begin(Func<WorldEntry, Task<(World? World, string? Problem)>> open, string from)
    {
        OpenedFrom = from;
        Task<(World? World, string? Problem)> task;
        try
        {
            task = open(Entry);
        }
        catch (Exception ex)
        {
            _openProblem = ex.Message;
            _openDone = true;
            return;
        }
        task.ContinueWith(t =>
        {
            if (t.IsFaulted)
                _openProblem = t.Exception?.GetBaseException().Message ?? "it threw while opening";
            else
            {
                _world = t.Result.World;
                _openProblem = t.Result.Problem;
                // closed while it was still on its way, it goes the moment it arrives - xlinka
                if (ClosedByHost && t.Result.World is { } late)
                    Engine.Current?.WorldManager?.DestroyWorld(late);
            }
            _openDone = true;
        }, TaskScheduler.Default);
    }

    public void Tick(double now)
    {
        var world = _world;
        if (world == null)
        {
            if (!_openDone && now - _openedAt > OpenLimit.TotalSeconds)
            {
                _openProblem = $"took longer than {OpenLimit.TotalMinutes:0} minutes to open";
                _openDone = true;
            }
            return;
        }
        if (Phase != WorldPhase.Running)
        {
            if (!_wasRunning && !_openDone && now - _openedAt > OpenLimit.TotalSeconds)
                Problem = $"took longer than {OpenLimit.TotalMinutes:0} minutes to open";
            return;
        }
        if (!_wasRunning)
        {
            _wasRunning = true;
            Settle(world);
        }
        WatchSyncs(now);
        if (now >= _nextPeople)
        {
            _nextPeople = now + PeopleEvery;
            NoticePeople(world);
        }
        if (Entry.AwayKickMinutes > 0 && now >= _nextAway)
        {
            _nextAway = now + AwayEvery;
            KickAway(world, now);
        }
    }

    // first frame it runs: the config's own touches, once - xlinka
    private void Settle(World world)
    {
        if (_settled)
            return;
        _settled = true;
        var entry = Entry;
        string? tag = GroupTag;
        world.RunSynchronously(() =>
        {
            ApplySettings(world, entry, Config);
            _backend.ApplyBans(world, Config);
            TakeAccess(world, entry, tag);
        });
        _backend.ListingPicture(this);
        if (entry.Invite.Count > 0)
            _backend.Invite(this, entry.Invite, null);
    }

    // the config is the owner's word, its access goes over whatever the save came with. world thread - xlinka
    private void TakeAccess(World world, WorldEntry entry, string? tag)
    {
        var settings = world.Configuration;
        if (settings == null || world.IsDestroyed)
            return;
        string title = Ansi.Strong(Ansi.OneLine(entry.DisplayName));
        string saved = settings.HostGroupId.Value ?? string.Empty;
        string group = WorldAccess.IsGroup(entry.Access) ? entry.Group ?? string.Empty : string.Empty;
        if (saved.Length > 0 && !string.Equals(saved, group, StringComparison.Ordinal))
            _backend.Log(ServerLogLevel.Info, LogCategories.World, group.Length > 0
                ? $"{title}: saved hosted for group {saved}, the config hosts it for {group}"
                : $"{title}: saved hosted for group {saved}, the config's access {entry.Access} takes it off the group");
        if (settings.Mature.Value && !entry.Mature)
            _backend.Log(ServerLogLevel.Info, LogCategories.World, $"{title}: saved 18+, it stays 18+ whatever the config says");
        WorldAccess.Take(world, entry.Access, entry.Group, tag);
    }

    // world thread - xlinka
    internal void ApplySettings(World world, WorldEntry entry, ServerConfig config)
    {
        var settings = world.Configuration;
        if (settings == null || world.IsDestroyed)
            return;
        using (world.EnterConfigEdit())
        {
            // none in the config keeps the world's own, a save back over the item or file would carry the blank
            if (entry.Description.Length > 0)
                settings.Description.Value = entry.Description;
            if (settings.HideFromSessionLists.Value != entry.Hidden)
                settings.HideFromSessionLists.Value = entry.Hidden;
            foreach (var tag in entry.Tags)
            {
                if (!settings.Tags.Contains(tag))
                    settings.Tags.Add(tag);
            }
        }
        var permissions = world.PermissionConfig;
        if (permissions != null && !permissions.IsDestroyed)
        {
            using (world.EnterConfigEdit())
                Overlay(world, permissions, entry, config);
        }
    }

    // ROLES AND SWITCHES FROM THE CONFIG
    // laid over the world in its server rows: everyone sees them, the gate applies them, a save never carries them.
    // only roles this world's mode offers, never Host, and off only ever writes a Deny - xlinka
    private void Overlay(World world, WorldPermissionConfig permissions, WorldEntry entry, ServerConfig config)
    {
        var gate = world.DataModelPermissions;
        if (gate == null)
            return;
        var offered = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var role in gate.AssignableRolesFor(world.Mode))
            offered.Add(role.Name);
        string title = Ansi.Strong(Ansi.OneLine(entry.DisplayName));

        permissions.ServerAssignments.Clear();
        permissions.ServerCaps.Clear();
        string arrival = string.Empty;
        if (entry.DefaultRole != null)
        {
            if (offered.Contains(entry.DefaultRole))
                arrival = entry.DefaultRole;
            else
                _backend.Log(ServerLogLevel.Warn, LogCategories.World, $"{title}: a {world.Mode} world doesn't offer {entry.DefaultRole}, its own arrival role stands");
        }
        permissions.ServerArrivalRole.Value = arrival;

        var people = new Dictionary<string, string>(config.Roles, StringComparer.Ordinal);
        foreach (var (account, role) in entry.Roles)
            people[account] = role;
        foreach (var (account, role) in people)
        {
            if (!offered.Contains(role))
            {
                _backend.Log(ServerLogLevel.Warn, LogCategories.World, $"{title}: {account} should be {role} from the config, a {world.Mode} world doesn't offer it");
                continue;
            }
            var row = permissions.ServerAssignments.Add();
            row.AccountId.Value = account;
            row.MachineId.Value = string.Empty;
            row.Role.Value = role;
        }

        var features = config.Features;
        if (!(features.Voice && features.Scripts && features.SpawnItems && features.AvatarChange))
        {
            foreach (var name in offered)
            {
                var cap = permissions.ServerCaps.Add();
                cap.Role.Value = name;
                if (!features.Scripts)
                    cap.Script.Value = PermissionToggle.Deny;
                if (!features.SpawnItems)
                    cap.Spawn.Value = PermissionToggle.Deny;
                if (!features.AvatarChange)
                    cap.SetFeature(PermissionFeature.SwapAvatar, PermissionToggle.Deny);
                if (!features.Voice)
                    cap.VoiceCeiling.Value = (int)Lumora.Core.Audio.VoiceMode.Mute + 1;
            }
        }
        permissions.Republish();
    }

    // roles and bans from the config land on people as they arrive, through the same checks as anyone's - xlinka
    private void NoticePeople(World world)
    {
        NoticeLeaving();
        List<User>? arrived = null;
        foreach (var user in world.GetAllUsers())
        {
            if (user == null || user.IsDestroyed || user.IsHost || _seen.Contains(user))
                continue;
            if (!Joined.ContainsKey(user))
                Joined[user] = DateTime.UtcNow;
            // an account is proven a moment after the user exists, wait for it. a LAN guest never gets one - xlinka
            if (string.IsNullOrEmpty(user.AccountId.Value) && (DateTime.UtcNow - Joined[user]).TotalSeconds < 10)
                continue;
            _seen.Add(user);
            (arrived ??= new()).Add(user);
        }
        if (Joined.Count > _seen.Count + 64)
            Prune(world);
        if (arrived == null)
            return;
        var entry = Entry;
        var config = Config;
        world.RunSynchronously(() =>
        {
            foreach (var user in arrived)
            {
                if (user.IsDestroyed)
                    continue;
                string account = user.AccountId.Value ?? string.Empty;
                string name = Ansi.OneLine(user.UserName.Value);
                string role = world.DataModelPermissions?.GetRole(user)?.Name ?? "?";
                _names[user] = name;
                _backend.Log(ServerLogLevel.Info, LogCategories.World,
                    $"{Ansi.Strong(Ansi.OneLine(entry.DisplayName))}: {name} joined as {role}{(account.Length > 0 ? string.Empty : " (no account, local network)")}");
                if (account.Length > 0 && config.Bans.Contains(account))
                {
                    bool banned = SessionModeration.Ask(world, user, ModerationAct.Ban);
                    _backend.Log(banned ? ServerLogLevel.Info : ServerLogLevel.Warn, LogCategories.World,
                        $"{name} is banned in the config{(banned ? ", removed" : ", but the ban was refused")}");
                }
            }
        });
    }

    // a person who was announced is announced going too - xlinka
    private void NoticeLeaving()
    {
        List<User>? gone = null;
        foreach (var user in _seen)
        {
            if (user.IsDestroyed)
                (gone ??= new()).Add(user);
        }
        if (gone == null)
            return;
        foreach (var user in gone)
        {
            _seen.Remove(user);
            _awaySince.Remove(user);
            Joined.Remove(user, out var since);
            if (_names.Remove(user, out var name))
                _backend.Log(ServerLogLevel.Info, LogCategories.World,
                    $"{Ansi.Strong(Ansi.OneLine(Entry.DisplayName))}: {name} left after {Logging.LogGate.Span(DateTime.UtcNow - since)}");
        }
    }

    private void Prune(World world)
    {
        var gone = new List<User>();
        foreach (var user in Joined.Keys)
        {
            if (user.IsDestroyed)
                gone.Add(user);
        }
        foreach (var user in gone)
        {
            Joined.Remove(user);
            _seen.Remove(user);
            _awaySince.Remove(user);
            _names.Remove(user);
        }
    }

    // away = a person whose world isn't the one in front of them - xlinka
    private void KickAway(World world, double now)
    {
        var entry = Entry;
        double limit = entry.AwayKickMinutes * 60;
        var gate = world.DataModelPermissions;
        List<User>? kick = null;
        foreach (var user in world.GetAllUsers())
        {
            if (user == null || user.IsDestroyed || user.IsHost)
                continue;
            if (user.IsPresent.Value)
            {
                _awaySince.Remove(user);
                continue;
            }
            if (!_awaySince.TryGetValue(user, out double since))
            {
                _awaySince[user] = now;
                continue;
            }
            if (now - since < limit)
                continue;
            string role = gate?.GetRole(user)?.Name ?? string.Empty;
            if (entry.AwayKickExempt.Contains(role))
                continue;
            (kick ??= new()).Add(user);
        }
        if (kick == null)
            return;
        foreach (var user in kick)
            _awaySince.Remove(user);
        world.RunSynchronously(() =>
        {
            foreach (var user in kick)
            {
                if (user.IsDestroyed)
                    continue;
                bool done = SessionModeration.Ask(world, user, ModerationAct.Kick);
                _backend.Log(ServerLogLevel.Info, LogCategories.World,
                    $"{Ansi.Strong(Ansi.OneLine(entry.DisplayName))}: {Ansi.OneLine(user.UserName.Value)} away for {Logging.LogGate.Span(TimeSpan.FromSeconds(limit))}{(done ? ", kicked" : ", the kick was refused")}");
            }
        });
    }

    // SAVING - xlinka

    public SaveJob Save(double now, bool onlyIfChanged)
    {
        var world = _world;
        if (world == null || world.IsDestroyed || Phase != WorldPhase.Running)
            return SaveJob.Refused(now, "it isn't running");
        var target = Entry.SaveTo;
        var job = new SaveJob { StartedAt = now };
        if (target == SaveTarget.None)
        {
            job.Fail("saveTo is none");
            return job;
        }
        if (target == SaveTarget.Local || (target == SaveTarget.Source && Entry.Source.Kind == WorldSourceKind.File))
        {
            string path = target == SaveTarget.Local ? _backend.LocalSavePath(Entry) : Entry.Source.Value;
            world.RunSynchronously(() =>
            {
                try
                {
                    if (onlyIfChanged && !world.HasUnsavedChanges())
                    {
                        job.MarkSaved(_backend.Now(), "unchanged");
                        job.MarkSynced(_backend.Now());
                        return;
                    }
                    if (WorldStorage.SaveToFile(world, path))
                    {
                        world.MarkContentSaved();
                        job.MarkSaved(_backend.Now(), path);
                        job.MarkSynced(_backend.Now());
                    }
                    else
                    {
                        job.Fail($"couldn't write {path}");
                    }
                }
                catch (Exception ex)
                {
                    job.Fail(ex.Message);
                }
            });
            return job;
        }
        if (target == SaveTarget.Source && Entry.Source.Kind == WorldSourceKind.Item)
        {
            string? itemId = world.SavedItemId;
            if (string.IsNullOrEmpty(itemId))
            {
                job.Fail(Entry.Source.IsGroupItem ? ItemWords.Save(Entry.Source.ItemOwner) + ". saveTo local keeps it here instead"
                    : "this account can't change that inventory item, so nothing to save over. use saveTo local");
                return job;
            }
            world.RunSynchronously(() =>
            {
                if (onlyIfChanged && !world.HasUnsavedChanges())
                {
                    job.MarkSaved(_backend.Now(), "unchanged");
                    job.MarkSynced(_backend.Now());
                    return;
                }
                var place = new InventoryPlace(world.SavedItemOwner, string.IsNullOrEmpty(world.SavedItemFolder) ? Inventory.Root : world.SavedItemFolder!,
                    string.Empty);
                Inventory.SaveWorldAsync(world, world.SavedItemName, place, itemId).ContinueWith(t =>
                {
                    if (t.IsFaulted || !t.Result.Ok)
                    {
                        job.Fail(t.IsFaulted ? t.Exception?.GetBaseException().Message ?? "it threw" : t.Result.Message);
                        return;
                    }
                    var saved = t.Result.ItemId ?? itemId;
                    job.MarkSaved(_backend.Now(), $"inventory item {saved}");
                    world.RunSynchronously(world.MarkContentSaved);
                    lock (_syncing)
                        _syncing.Add((job, saved, false));
                }, TaskScheduler.Default);
            });
            return job;
        }
        job.Fail($"a {Entry.Source.Kind.ToString().ToLowerInvariant()} world has no source to save back to, use saveTo local");
        return job;
    }

    private double _nextSyncLook;

    // the upload runs in the inventory's own queue, this only watches its row - xlinka
    private void WatchSyncs(double now)
    {
        if (now < _nextSyncLook)
            return;
        _nextSyncLook = now + 1;
        lock (_syncing)
        {
            if (_syncing.Count == 0)
                return;
        }
        var rows = InventorySync.Snapshot();
        lock (_syncing)
        {
            for (int i = _syncing.Count - 1; i >= 0; i--)
            {
                var (job, itemId, seen) = _syncing[i];
                var row = rows.Find(r => r.Id == itemId);
                if (row == null)
                {
                    // gone from the queue, uploaded or put in beside a newer save as a copy - xlinka
                    if (seen || now - job.SavedAt > 5)
                    {
                        job.MarkSynced(now);
                        _syncing.RemoveAt(i);
                    }
                    continue;
                }
                _syncing[i] = (job, itemId, true);
                if (row.State == InventoryRowState.Synced)
                {
                    job.MarkSynced(now);
                    _syncing.RemoveAt(i);
                }
                else if (row.State == InventoryRowState.Failed)
                {
                    job.Fail(Entry.Source.IsGroupItem && row.LastError?.Contains(ItemWords.NoSaveRight, StringComparison.Ordinal) == true
                        ? ItemWords.Save(Entry.Source.ItemOwner)
                        : $"saved here but the upload failed: {row.LastError ?? "no reason given"}");
                    _syncing.RemoveAt(i);
                }
            }
        }
    }

    public void Close()
    {
        ClosedByHost = true;
        var world = _world;
        if (world == null || world.IsDestroyed)
            return;
        Engine.Current?.WorldManager?.DestroyWorld(world);
    }
}
