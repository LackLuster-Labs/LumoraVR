// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace Lumora.Core.Security;

// callable from any thread; scope world bans by record identity, never display name - xlinka
public static class BanManager
{
    private const string GlobalBanRoot = "Security.Ban.Blacklist";
    private const string WorldBanRoot = "Security.Ban.Worlds";
    // lists from before bans went by record, keyed by world name. read once per record and copied over, never written
    private const string NamedBanRoot = "Security.Ban.WorldBlacklist";
    private const string MovedRoot = "Security.Ban.Moved";

    public readonly struct BanEntry
    {
        public readonly string UserId;
        public readonly string MachineId;
        public readonly string Username;
        // the account service's pseudonyms of the banned machine for this host, comma separated, empty for none
        public readonly string Devices;

        public BanEntry(string userId, string machineId, string username, string devices = "")
        {
            UserId = userId ?? "";
            MachineId = machineId ?? "";
            Username = username ?? "";
            Devices = devices ?? "";
        }
    }

    private static readonly object _lock = new();
    private static readonly HashSet<string> _tempUserIds = new(StringComparer.Ordinal);
    private static readonly HashSet<string> _tempMachineIds = new(StringComparer.Ordinal);
    private static readonly HashSet<string> _tempDevices = new(StringComparer.Ordinal);

    // the pseudonyms the service handed this host for each joiner's machine. host memory only, never synced, gone
    // with the user. a ban picks them up so a new account on the same machine stays out - xlinka
    private static readonly ConditionalWeakTable<User, string[]> _devicesOf = new();

    public static void RememberDevices(User? user, IReadOnlyCollection<string>? devices)
    {
        if (user == null)
            return;
        var copy = devices == null ? Array.Empty<string>() : new List<string>(devices).ToArray();
        _devicesOf.AddOrUpdate(user, copy);
    }

    public static IReadOnlyList<string> DevicesOf(User? user)
        => user != null && _devicesOf.TryGetValue(user, out var devices) ? devices : Array.Empty<string>();

    // TEMP BANS (this process only): until restart, not persisted

    public static void TempBan(string? userId, string? machineId, IReadOnlyCollection<string>? devices = null)
    {
        lock (_lock)
        {
            if (!string.IsNullOrEmpty(userId)) _tempUserIds.Add(userId);
            if (!string.IsNullOrEmpty(machineId)) _tempMachineIds.Add(machineId);
            if (devices != null)
            {
                foreach (var device in devices)
                    _tempDevices.Add(device);
            }
        }
    }

    public static bool IsTempBanned(string? userId, string? machineId, IReadOnlyCollection<string>? devices = null)
    {
        lock (_lock)
        {
            if ((!string.IsNullOrEmpty(userId) && _tempUserIds.Contains(userId))
                || (!string.IsNullOrEmpty(machineId) && _tempMachineIds.Contains(machineId)))
                return true;
            if (devices != null)
            {
                foreach (var device in devices)
                {
                    if (_tempDevices.Contains(device))
                        return true;
                }
            }
            return false;
        }
    }

    // HOLD OUT after a kick, this world only, this process only, gone when the time runs out
    // wall clock not world time, it has to keep counting while nobody is in -xlinka
    public static readonly TimeSpan KickHold = TimeSpan.FromMinutes(5);

    private static readonly Dictionary<string, DateTime> _holds = new(StringComparer.Ordinal);

    public static void HoldOut(World? world, string? userId, string? machineId, TimeSpan time)
    {
        string key = KeyOf(world);
        if (key.Length == 0 || time <= TimeSpan.Zero)
            return;
        var until = DateTime.UtcNow + time;
        lock (_lock)
        {
            if (!string.IsNullOrEmpty(userId)) _holds[key + "|u|" + userId] = until;
            if (!string.IsNullOrEmpty(machineId)) _holds[key + "|m|" + machineId] = until;
        }
    }

    public static bool IsHeldOut(World? world, string? userId, string? machineId)
    {
        string key = KeyOf(world);
        if (key.Length == 0)
            return false;
        var now = DateTime.UtcNow;
        lock (_lock)
        {
            return Held(key + "|u|", userId, now) || Held(key + "|m|", machineId, now);
        }
    }

    private static bool Held(string prefix, string? id, DateTime now)
    {
        if (string.IsNullOrEmpty(id) || !_holds.TryGetValue(prefix + id, out var until))
            return false;
        if (until > now)
            return true;
        _holds.Remove(prefix + id);
        return false;
    }

    // key priority: saved item, published world, session fallback; saving under a new key transfers bans
    // network threads also read these fields; the table is locked - xlinka
    private sealed class KeyState
    {
        public readonly string Fallback = "S-" + Guid.NewGuid().ToString("N");
        public string? Last;
    }

    private static readonly ConditionalWeakTable<World, KeyState> _keys = new();

    public static string KeyOf(World? world)
    {
        if (world == null)
            return string.Empty;
        var state = _keys.GetValue(world, _ => new KeyState());
        string key = RecordKey(world) ?? state.Fallback;
        string? from;
        bool changed;
        lock (_lock)
        {
            from = state.Last;
            changed = !string.Equals(from, key, StringComparison.Ordinal);
            if (changed)
                state.Last = key;
        }
        if (changed)
            Carry(world, from, key);
        return key;
    }

    private static string? RecordKey(World world)
    {
        string? item = world.SavedItemId;
        if (!string.IsNullOrEmpty(item))
            return "I-" + item;
        string? published = world.PublishedWorldId;
        return string.IsNullOrEmpty(published) ? null : "P-" + published;
    }

    // a record seen the first time also takes the name keyed list it went by, once, so an unban after that sticks
    // the name list stays put, it cant tell which of two same named worlds a ban was for -xlinka
    private static void Carry(World world, string? from, string to)
    {
        if (!string.IsNullOrEmpty(from))
            CopyBans(WorldRoot(from), to);
        if (to.StartsWith("S-", StringComparison.Ordinal))
            return;
        string marker = MovedRoot + "." + Sanitize(to);
        if (Settings.ReadValue<string?>(marker, null) != null)
            return;
        string name = world.WorldName?.Value ?? string.Empty;
        if (name.Length > 0)
            CopyBans(NamedBanRoot + "." + Sanitize(name), to);
        Settings.WriteValue(marker, name.Length > 0 ? name : "-");
    }

    private static void CopyBans(string fromRoot, string to)
    {
        foreach (var ban in ListAt(fromRoot))
        {
            string? userId = ban.UserId.Length > 0 ? ban.UserId : null;
            string? machineId = ban.MachineId.Length > 0 ? ban.MachineId : null;
            var devices = Split(ban.Devices);
            if ((userId == null && machineId == null && devices.Length == 0) || IsBannedAt(userId, machineId, devices, WorldRoot(to)))
                continue;
            AddBanAt(ban.Username, userId, machineId, devices, WorldRoot(to));
        }
    }

    // PERSISTENT BANS via the Settings store

    private static string WorldRoot(string worldKey) => WorldBanRoot + "." + Sanitize(worldKey);

    public static void AddBan(string? username, string? userId, string? machineId, World? world, IReadOnlyCollection<string>? devices = null)
    {
        string key = KeyOf(world);
        if (key.Length > 0)
            AddBanAt(username, userId, machineId, devices, WorldRoot(key));
    }

    public static void AddGlobalBan(string? username, string? userId, string? machineId, IReadOnlyCollection<string>? devices = null)
        => AddBanAt(username, userId, machineId, devices, GlobalBanRoot);

    private static void AddBanAt(string? username, string? userId, string? machineId, IReadOnlyCollection<string>? devices, string root)
    {
        if (!string.IsNullOrEmpty(userId))
            RemoveAt("UserId", userId!, root);

        var entry = root + "." + Guid.NewGuid().ToString("N") + ".";
        Settings.WriteValue(entry + "Username", username ?? "");
        if (!string.IsNullOrWhiteSpace(userId)) Settings.WriteValue(entry + "UserId", userId!);
        if (!string.IsNullOrWhiteSpace(machineId)) Settings.WriteValue(entry + "MachineId", machineId!);
        if (devices != null && devices.Count > 0) Settings.WriteValue(entry + "Devices", string.Join(",", devices));
    }

    public static bool RemoveBanByUserId(string userId, World? world)
    {
        string key = KeyOf(world);
        return key.Length > 0 && RemoveAt("UserId", userId, WorldRoot(key));
    }

    private static bool RemoveAt(string property, string value, string root)
    {
        var banId = FindBanByProperty(property, value, root);
        if (banId == null) return false;
        Settings.ClearSettings(root + "." + banId);
        return true;
    }

    // world null checks the global list and the session wide temp bans only
    public static bool IsBanned(string? userId, string? machineId, World? world, IReadOnlyCollection<string>? devices = null)
    {
        if (IsTempBanned(userId, machineId, devices)) return true;
        if (IsBannedAt(userId, machineId, devices, GlobalBanRoot)) return true;
        if (world == null) return false;
        if (IsHeldOut(world, userId, machineId)) return true;
        string key = KeyOf(world);
        return key.Length > 0 && IsBannedAt(userId, machineId, devices, WorldRoot(key));
    }

    private static bool IsBannedAt(string? userId, string? machineId, IReadOnlyCollection<string>? devices, string root)
    {
        foreach (var banId in Settings.ListSettings(root))
        {
            var entry = root + "." + banId + ".";
            if (!string.IsNullOrEmpty(userId) && Settings.ReadValue<string?>(entry + "UserId", null) == userId)
                return true;
            if (!string.IsNullOrEmpty(machineId) && Settings.ReadValue<string?>(entry + "MachineId", null) == machineId)
                return true;
            if (devices != null && devices.Count > 0 && Settings.ReadValue<string?>(entry + "Devices", null) is { Length: > 0 } stored)
            {
                foreach (var device in Split(stored))
                {
                    foreach (var seen in devices)
                    {
                        if (string.Equals(device, seen, StringComparison.Ordinal))
                            return true;
                    }
                }
            }
        }
        return false;
    }

    private static string[] Split(string? devices)
        => string.IsNullOrEmpty(devices) ? Array.Empty<string>() : devices.Split(',', StringSplitOptions.RemoveEmptyEntries);

    private static string? FindBanByProperty(string property, string matchValue, string root)
    {
        foreach (var banId in Settings.ListSettings(root))
        {
            if (Settings.ReadValue<string?>(root + "." + banId + "." + property, null) == matchValue)
                return banId;
        }
        return null;
    }

    public static List<BanEntry> ListBans(World? world)
    {
        string key = KeyOf(world);
        return key.Length == 0 ? new List<BanEntry>() : ListAt(WorldRoot(key));
    }

    public static List<BanEntry> ListGlobalBans() => ListAt(GlobalBanRoot);

    private static List<BanEntry> ListAt(string root)
    {
        var result = new List<BanEntry>();
        foreach (var banId in Settings.ListSettings(root))
        {
            var entry = root + "." + banId + ".";
            result.Add(new BanEntry(
                Settings.ReadValue<string?>(entry + "UserId", null) ?? "",
                Settings.ReadValue<string?>(entry + "MachineId", null) ?? "",
                Settings.ReadValue<string?>(entry + "Username", null) ?? "",
                Settings.ReadValue<string?>(entry + "Devices", null) ?? ""));
        }
        return result;
    }

    // world keys go into a dotted settings path, so no dots
    private static string Sanitize(string value) => value.Replace('.', '_');
}
