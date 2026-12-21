// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading;
using Lumora.Core.Persistence;

namespace Lumora.Core;

// account keys fall back to machine values when unset and use machine storage while signed out - xlinka
public static class Settings
{
    // names no setting can have, builds reading only plain values skip these
    private const string ChangedNode = "@changed";
    private const string RemovedNode = "@removed";
    private const string AccountsNode = "@accounts";
    // inside the accounts node, account ids never start with @
    private const string ActiveNode = "@active";
    private const string SplitNode = "@split";
    private const int MaxAccountLength = 128;

    private sealed class Layer
    {
        public readonly Dictionary<string, string> Values = new(StringComparer.Ordinal);
        public readonly Dictionary<string, long> Changed = new(StringComparer.Ordinal);
        public readonly HashSet<string> Removed = new(StringComparer.Ordinal);
    }

    private static readonly object _lock = new();
    private static readonly object _fileLock = new();
    private static Layer? _machine;
    private static readonly Dictionary<string, Layer> _accounts = new(StringComparer.Ordinal);
    private static string? _active;
    // values from before the split went to the first account to sign in
    private static bool _split;

    // store changes, taken by a write, and on disk. version and taken under _lock, written under _fileLock
    private static long _version;
    private static long _taken;
    private static long _written;
    private static int _writerQueued;

    [ThreadStatic]
    private static IReadOnlyDictionary<string, string>? _defaults;

    // key changed, bool = came from the account or an account swap
    public static event Action<string, bool>? Changed;

    private static string StorePath => PathResolver.Resolve("config.dat");

    // Value null = removed, Changed in Unix ms
    public readonly record struct AccountEntry(string Key, string? Value, long Changed);

    // whose values the account keys read and write, null while signed out
    public static string? ActiveAccount
    {
        get
        {
            lock (_lock)
            {
                EnsureLoaded();
                return _active;
            }
        }
    }

    public static void WriteValue(string key, string value)
    {
        if (string.IsNullOrEmpty(key)) return;
        // a server never writes what follows a person, it would land on its owner's own client - xlinka
        if (Engine.IsDedicatedServer && AccountSettings.Follows(key))
        {
            Logging.Logger.LogOnce("server-account-key:" + key, $"Settings: a server doesn't write '{key}', it follows a person's account");
            return;
        }
        value ??= "";
        bool changed;
        lock (_lock)
        {
            EnsureLoaded();
            var layer = LayerFor(key);
            if (layer.Values.TryGetValue(key, out var old) && old == value)
                return;
            // the same text as an inherited signed out value still lands in the account as its own choice
            changed = !Find(key, out var shown) || shown != value;
            layer.Values[key] = value;
            if (AccountSettings.Follows(key))
            {
                layer.Changed[key] = Now();
                layer.Removed.Remove(key);
            }
            Save();
        }
        if (changed)
            Changed?.Invoke(key, false);
    }

    public static void WriteValue<T>(string key, T value)
        => WriteValue(key, Convert.ToString(value, CultureInfo.InvariantCulture) ?? "");

    public static T ReadValue<T>(string key, T fallback = default!)
    {
        string? raw;
        lock (_lock)
        {
            EnsureLoaded();
            Find(key, out raw);
        }
        if (raw == null && (_defaults == null || !_defaults.TryGetValue(key, out raw)))
            return fallback;
        try
        {
            if (typeof(T) == typeof(string))
                return (T)(object)raw;
            return (T)Convert.ChangeType(raw, typeof(T), CultureInfo.InvariantCulture);
        }
        catch
        {
            return fallback;
        }
    }

    // reads inside read take these for a key the store lacks, so an account swap reloads with defaults and not
    // with whatever the last account had live
    public static void ReadWithDefaults(IReadOnlyDictionary<string, string> defaults, Action read)
    {
        var outer = _defaults;
        _defaults = defaults;
        try
        {
            read();
        }
        finally
        {
            _defaults = outer;
        }
    }

    public static bool HasValue(string key)
    {
        lock (_lock)
        {
            EnsureLoaded();
            return Find(key, out _);
        }
    }

    public static void DeleteValue(string key)
    {
        if (Engine.IsDedicatedServer && AccountSettings.Follows(key))
            return;
        bool removed;
        lock (_lock)
        {
            EnsureLoaded();
            removed = RemoveLocked(key);
            if (removed)
                Save();
        }
        if (removed)
            Changed?.Invoke(key, false);
    }

    // SECRETS
    // sealed with this machine's vault key, the store only ever sees the blob's base64. a plain value an older
    // build wrote gets sealed the first time it's read

    public static string ReadSecret(string key)
    {
        var stored = ReadValue(key, string.Empty) ?? string.Empty;
        if (stored.Length == 0)
            return string.Empty;
        if (TryOpenSecret(stored, out var plain, out bool looksSealed))
            return plain;
        // sealed on another machine or tampered with, nothing usable in it
        if (looksSealed)
            return string.Empty;
        WriteSecret(key, stored);
        // twice, the first write leaves the plain copy in the .bak and the second pushes it out
        Flush();
        lock (_lock)
            _version++;
        Flush();
        return stored;
    }

    public static void WriteSecret(string key, string? value)
    {
        value ??= string.Empty;
        var stored = ReadValue(key, string.Empty) ?? string.Empty;
        if (TryOpenSecret(stored, out var current, out _) && current == value)
            return;
        if (value.Length == 0)
        {
            WriteValue(key, string.Empty);
            return;
        }
        string sealedText;
        try
        {
            sealedText = Convert.ToBase64String(LocalEncryption.Encrypt(Encoding.UTF8.GetBytes(value)));
        }
        catch (Exception ex)
        {
            // never falls back to writing it plain
            Logging.Logger.Warn($"Settings: could not seal {key}, not stored ({ex.Message})");
            return;
        }
        WriteValue(key, sealedText);
    }

    private static bool TryOpenSecret(string stored, out string plain, out bool looksSealed)
    {
        plain = string.Empty;
        looksSealed = false;
        if (stored.Length == 0)
            return true;
        byte[] blob;
        try
        {
            blob = Convert.FromBase64String(stored);
        }
        catch (FormatException)
        {
            return false;
        }
        if (!LocalEncryption.IsEncrypted(blob))
            return false;
        looksSealed = true;
        try
        {
            plain = Encoding.UTF8.GetString(LocalEncryption.Decrypt(blob));
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    // distinct child segment names directly under root
    public static IEnumerable<string> ListSettings(string root)
    {
        lock (_lock)
        {
            EnsureLoaded();
            var prefix = root.EndsWith('.') ? root : root + ".";
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var key in VisibleKeys())
            {
                if (!key.StartsWith(prefix, StringComparison.Ordinal))
                    continue;
                int dot = key.IndexOf('.', prefix.Length);
                var segment = dot < 0 ? key.Substring(prefix.Length) : key.Substring(prefix.Length, dot - prefix.Length);
                if (segment.Length > 0)
                    seen.Add(segment);
            }
            return seen;
        }
    }

    // whole keys starting with prefix, for keys whose last part has its own dots like a host name
    public static List<string> KeysUnder(string prefix)
    {
        lock (_lock)
        {
            EnsureLoaded();
            var keys = new List<string>();
            foreach (var key in VisibleKeys())
            {
                if (key.StartsWith(prefix, StringComparison.Ordinal))
                    keys.Add(key);
            }
            return keys;
        }
    }

    // removes every key at or under root
    public static void ClearSettings(string root)
    {
        var removed = new List<string>();
        lock (_lock)
        {
            EnsureLoaded();
            var prefix = root + ".";
            foreach (var key in new List<string>(VisibleKeys()))
            {
                if ((key == root || key.StartsWith(prefix, StringComparison.Ordinal)) && RemoveLocked(key))
                    removed.Add(key);
            }
            if (removed.Count == 0)
                return;
            Save();
        }
        foreach (var key in removed)
            Changed?.Invoke(key, false);
    }

    // a key only showing through from the signed out set still gets a removal in the account, or a reset there
    // would change nothing
    private static bool RemoveLocked(string key)
    {
        if (!Find(key, out _))
            return false;
        var layer = LayerFor(key);
        layer.Values.Remove(key);
        if (AccountSettings.Follows(key))
        {
            layer.Changed[key] = Now();
            layer.Removed.Add(key);
        }
        return true;
    }

    // a key whose change time a module kept under a stamp key of its own. the time moves into the store and the stamp
    // key goes, so it never syncs as a setting. before the first load it waits, the data folder may not be pinned yet
    private static readonly List<(string Key, string Stamp)> _pendingStamps = new();

    public static void TakeStamp(string key, string stampKey)
    {
        if (string.IsNullOrEmpty(key) || string.IsNullOrEmpty(stampKey))
            return;
        lock (_lock)
        {
            if (_machine == null)
            {
                _pendingStamps.Add((key, stampKey));
                return;
            }
            if (TakeStampLocked(key, stampKey))
                Save();
        }
    }

    private static bool TakeStampLocked(string key, string stampKey)
    {
        bool changed = false;
        foreach (var layer in AllLayers())
        {
            if (!layer.Values.Remove(stampKey, out var raw))
                continue;
            layer.Changed.Remove(stampKey);
            layer.Removed.Remove(stampKey);
            changed = true;
            if (long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out long at) && at > 0
                && (!layer.Changed.TryGetValue(key, out long have) || have < at))
                layer.Changed[key] = at;
        }
        return changed;
    }

    private static IEnumerable<Layer> AllLayers()
    {
        yield return _machine!;
        foreach (var layer in _accounts.Values)
            yield return layer;
    }

    // LAYERS

    private static bool ValidAccount(string? account)
        => !string.IsNullOrEmpty(account) && account[0] != '@' && account.Length <= MaxAccountLength;

    // a site allow is a trust call one person made, never handed to the next account that signs in here
    private static bool Inherits(string key) => !key.StartsWith(AccountSettings.WebAccessSites, StringComparison.Ordinal);

    private static Layer LayerFor(string key)
        => _active != null && AccountSettings.PerAccount(key) ? Open(_active) : _machine!;

    private static bool Find(string key, out string? raw)
    {
        if (_active != null && AccountSettings.PerAccount(key))
        {
            var account = Open(_active);
            if (account.Values.TryGetValue(key, out raw))
                return true;
            if (account.Removed.Contains(key) || !Inherits(key))
            {
                raw = null;
                return false;
            }
        }
        return _machine!.Values.TryGetValue(key, out raw);
    }

    private static IEnumerable<string> VisibleKeys()
    {
        var account = _active != null ? Open(_active) : null;
        foreach (var key in _machine!.Values.Keys)
        {
            if (account == null || !AccountSettings.PerAccount(key)
                || (!account.Values.ContainsKey(key) && !account.Removed.Contains(key) && Inherits(key)))
                yield return key;
        }
        if (account == null)
            yield break;
        foreach (var key in account.Values.Keys)
            yield return key;
    }

    // the first account inherits old machine-held account values. Later accounts must not inherit them.
    // unstamped values use the oldest timestamp so existing account values win - xlinka
    private const long OldestChange = 1;

    private static Layer Open(string account)
    {
        if (_accounts.TryGetValue(account, out var layer))
            return layer;
        layer = new Layer();
        _accounts[account] = layer;
        if (_split)
            return layer;
        _split = true;
        var machine = _machine!;
        foreach (var key in new List<string>(machine.Values.Keys))
        {
            if (!AccountSettings.PerAccount(key))
                continue;
            layer.Values[key] = machine.Values[key];
            layer.Changed[key] = machine.Changed.GetValueOrDefault(key, OldestChange);
            machine.Values.Remove(key);
        }
        foreach (var (key, at) in new List<KeyValuePair<string, long>>(machine.Changed))
        {
            if (!AccountSettings.PerAccount(key))
                continue;
            layer.Changed[key] = at;
            machine.Changed.Remove(key);
        }
        foreach (var key in new List<string>(machine.Removed))
        {
            if (!AccountSettings.PerAccount(key))
                continue;
            layer.Removed.Add(key);
            machine.Removed.Remove(key);
        }
        Save();
        return layer;
    }

    // swaps whose values the account keys use. main thread, listeners hear every key that now reads differently
    public static void UseAccount(string? account)
    {
        if (account != null && !ValidAccount(account))
            return;
        List<string> differ;
        lock (_lock)
        {
            EnsureLoaded();
            if (string.Equals(account, _active, StringComparison.Ordinal))
                return;
            var before = AccountView();
            if (account != null)
                Open(account);
            _active = account;
            var after = AccountView();
            differ = new List<string>();
            foreach (var (key, value) in before)
            {
                if (!after.TryGetValue(key, out var now) || now != value)
                    differ.Add(key);
            }
            foreach (var key in after.Keys)
            {
                if (!before.ContainsKey(key))
                    differ.Add(key);
            }
            Save();
        }
        foreach (var key in differ)
            Changed?.Invoke(key, true);
    }

    private static Dictionary<string, string> AccountView()
    {
        var view = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var key in VisibleKeys())
        {
            if (AccountSettings.PerAccount(key) && Find(key, out var raw))
                view[key] = raw!;
        }
        return view;
    }

    // ACCOUNT

    // every key that account syncs with a timestamp here, removals included. its own set plus the favourites, whose
    // keys carry the account id and live in the machine set
    public static List<AccountEntry> AccountEntries(string account)
    {
        lock (_lock)
        {
            EnsureLoaded();
            var entries = new List<AccountEntry>();
            if (!ValidAccount(account))
                return entries;
            var layer = Open(account);
            foreach (var (key, changed) in layer.Changed)
            {
                if (AccountSettings.PerAccount(key))
                    entries.Add(new AccountEntry(key, layer.Removed.Contains(key) ? null : layer.Values.GetValueOrDefault(key), changed));
            }
            var machine = _machine!;
            foreach (var (key, changed) in machine.Changed)
            {
                if (!AccountSettings.PerAccount(key) && AccountSettings.Follows(key))
                    entries.Add(new AccountEntry(key, machine.Removed.Contains(key) ? null : machine.Values.GetValueOrDefault(key), changed));
            }
            return entries;
        }
    }

    // takes the entry into that account's set if newer, true when the value people see changed
    public static bool ApplyAccountEntry(string account, AccountEntry entry)
    {
        if (string.IsNullOrEmpty(entry.Key) || !ValidAccount(account) || !AccountSettings.Follows(entry.Key))
            return false;
        bool changed;
        lock (_lock)
        {
            EnsureLoaded();
            var layer = AccountSettings.PerAccount(entry.Key) ? Open(account) : _machine!;
            if (layer.Changed.TryGetValue(entry.Key, out long mine) && mine >= entry.Changed)
                return false;
            bool shown = ReferenceEquals(layer, _machine) || string.Equals(account, _active, StringComparison.Ordinal);
            bool had = Find(entry.Key, out var before);
            layer.Changed[entry.Key] = entry.Changed;
            if (entry.Value == null)
            {
                layer.Values.Remove(entry.Key);
                layer.Removed.Add(entry.Key);
            }
            else
            {
                layer.Values[entry.Key] = entry.Value;
                layer.Removed.Remove(entry.Key);
            }
            bool has = Find(entry.Key, out var after);
            changed = shown && (had != has || before != after);
            Save();
        }
        if (changed)
            Changed?.Invoke(entry.Key, true);
        return changed;
    }

    private static long Now() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    // FILE
    // binary data tree, written off-thread; Flush waits. Machine values and @changed/@removed stay at
    // the top. @accounts contains @active, @split and each account's tree. Older builds skip it - xlinka

    private static void EnsureLoaded()
    {
        if (_machine != null) return;
        _machine = new Layer();
        try
        {
            var path = StorePath;
            DataTreeDictionary? tree = null;
            DurableFile.Read(path, bytes => (tree = DataTreeConverter.LoadFromBytes(bytes) as DataTreeDictionary) != null, out var from);
            if (tree != null)
            {
                if (!string.Equals(from, path, StringComparison.Ordinal))
                    Logging.Logger.Warn($"Settings: {System.IO.Path.GetFileName(path)} was unreadable, using its last good copy");
                LoadTree(tree);
            }
            else if (DurableFile.Exists(path))
            {
                Logging.Logger.Warn("Settings: no readable copy of the settings store, starting from defaults");
            }
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"Settings: failed to load: {ex.Message}");
        }
        bool stamped = false;
        foreach (var (key, stamp) in _pendingStamps)
            stamped |= TakeStampLocked(key, stamp);
        _pendingStamps.Clear();
        if (stamped)
            Save();
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Flush();
    }

    private static void LoadTree(DataTreeDictionary root)
    {
        LoadLayer(root, _machine!);
        if (!root.Children.TryGetValue(AccountsNode, out var node) || node is not DataTreeDictionary accounts)
            return;
        string? active = null;
        foreach (var (id, child) in accounts.Children)
        {
            if (id == ActiveNode)
            {
                active = (child as DataTreeValue)?.Extract<string>();
                continue;
            }
            if (id == SplitNode)
            {
                _split = true;
                continue;
            }
            if (child is DataTreeDictionary layerNode && ValidAccount(id))
            {
                var layer = new Layer();
                LoadLayer(layerNode, layer);
                _accounts[id] = layer;
            }
        }
        // restore the remembered accounts cached values while its remote state is still loading - xlinka
        var machine = _machine!;
        if (ValidAccount(active) && _accounts.ContainsKey(active!)
            && machine.Values.TryGetValue(AccountSettings.SignInUserKey, out var user) && user == active
            && machine.Values.TryGetValue(AccountSettings.SignInTokenKey, out var token) && token.Length > 0)
            _active = active;
    }

    private static void LoadLayer(DataTreeDictionary node, Layer layer)
    {
        foreach (var pair in node.Children)
        {
            if (pair.Value is DataTreeValue value)
                layer.Values[pair.Key] = value.Extract<string>() ?? "";
        }
        if (node.Children.TryGetValue(ChangedNode, out var changed) && changed is DataTreeDictionary times)
        {
            foreach (var pair in times.Children)
            {
                if (pair.Value is DataTreeValue time && long.TryParse(time.Extract<string>(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long at))
                    layer.Changed[pair.Key] = at;
            }
        }
        if (node.Children.TryGetValue(RemovedNode, out var removed) && removed is DataTreeDictionary gone)
        {
            foreach (var key in gone.Children.Keys)
                layer.Removed.Add(key);
        }
    }

    private static DataTreeDictionary BuildTree()
    {
        var root = new DataTreeDictionary();
        AddLayer(root, _machine!);
        if (_accounts.Count == 0 && !_split)
            return root;
        var accounts = new DataTreeDictionary();
        if (_active != null)
            accounts.Add(ActiveNode, _active);
        if (_split)
            accounts.Add(SplitNode, "1");
        foreach (var (id, layer) in _accounts)
        {
            var node = new DataTreeDictionary();
            AddLayer(node, layer);
            accounts.Add(id, node);
        }
        root.Add(AccountsNode, accounts);
        return root;
    }

    private static void AddLayer(DataTreeDictionary node, Layer layer)
    {
        foreach (var pair in layer.Values)
            node.Add(pair.Key, pair.Value);
        if (layer.Changed.Count > 0)
        {
            var times = new DataTreeDictionary();
            foreach (var pair in layer.Changed)
                times.Add(pair.Key, pair.Value.ToString(CultureInfo.InvariantCulture));
            node.Add(ChangedNode, times);
        }
        if (layer.Removed.Count > 0)
        {
            var gone = new DataTreeDictionary();
            foreach (var key in layer.Removed)
                gone.Add(key, "1");
            node.Add(RemovedNode, gone);
        }
    }

    // under _lock. one writer at a time, changes landing while it writes go out on its next turn
    private static void Save()
    {
        _version++;
        if (Interlocked.Exchange(ref _writerQueued, 1) == 0)
            ThreadPool.UnsafeQueueUserWorkItem(static _ => WriteLoop(), null);
    }

    private static void WriteLoop()
    {
        while (true)
        {
            DataTreeDictionary tree;
            long version;
            lock (_lock)
            {
                if (_version <= _taken)
                {
                    Volatile.Write(ref _writerQueued, 0);
                    return;
                }
                version = _taken = _version;
                tree = BuildTree();
            }
            WriteTree(tree, version);
        }
    }

    // writes anything not on disk yet and waits for a write in flight, exit paths call this
    public static void Flush()
    {
        DataTreeDictionary? tree = null;
        long version;
        lock (_lock)
        {
            if (_machine == null)
                return;
            if (_version > _taken)
            {
                _taken = _version;
                tree = BuildTree();
            }
            version = _taken;
        }
        if (tree != null)
            WriteTree(tree, version);
        lock (_fileLock)
        {
            var deadline = Environment.TickCount64 + 5000;
            while (_written < version && Environment.TickCount64 < deadline)
                Monitor.Wait(_fileLock, 100);
        }
    }

    private static void WriteTree(DataTreeDictionary tree, long version)
    {
        lock (_fileLock)
        {
            try
            {
                // an older snapshot finishing late never lands over a newer one
                if (version > _written)
                    DurableFile.Write(StorePath, DataTreeConverter.SaveToBytes(tree));
            }
            catch (Exception ex)
            {
                Logging.Logger.Warn($"Settings: failed to save: {ex.Message}");
            }
            finally
            {
                if (version > _written)
                    _written = version;
                Monitor.PulseAll(_fileLock);
            }
        }
    }
}
