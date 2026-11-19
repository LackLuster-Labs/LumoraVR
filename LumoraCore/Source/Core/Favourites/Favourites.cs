// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core;

public static class Favourites
{
    public const string Prefix = "Favourites.";

    private static readonly object Gate = new();
    private static readonly Dictionary<FavouriteKind, FavouriteItem?> Cache = new();
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private static volatile string? _account;
    private static LumoraClient? _client;
    private static int _version;

    // set, cleared, synced from the account, or the account changed. any thread
    public static event Action<FavouriteKind>? Changed;

    // any thread. raised once the settings sync has run after a sign in
    public static event Action? Ready;

    // bumps whenever any favourite may read differently, for polling screens
    public static int Version => System.Threading.Volatile.Read(ref _version);

    public static string? Account => _account;
    public static bool SignedIn => _account != null && _client?.IsAuthenticated == true;

    public static void Attach(LumoraClient client)
    {
        if (_client != null)
            return;
        _client = client;
        Settings.Changed += OnSettingChanged;
        client.SignedOut += () => SetAccount(null);
        AccountSettings.Pulled += () => Ready?.Invoke();
    }

    internal static async Task KnowAccountAsync(LumoraClient client)
    {
        string? id = client.AccountUserId;
        if (string.IsNullOrEmpty(id))
        {
            var resolved = await client.ResolveAccountUserId().ConfigureAwait(false);
            id = resolved.Success ? resolved.Data : null;
        }
        if (!string.IsNullOrEmpty(id) && client.IsAuthenticated)
            SetAccount(id);
    }

    private static void SetAccount(string? account)
    {
        if (string.Equals(account, _account, StringComparison.Ordinal))
            return;
        lock (Gate)
        {
            _account = account;
            Cache.Clear();
        }
        System.Threading.Interlocked.Increment(ref _version);
        foreach (var kind in FavouriteKinds.All)
            Changed?.Invoke(kind);
    }

    // only the signed-in account's favourites sync, other accounts' stay local
    public static bool Follows(string key)
    {
        var account = _account;
        return account != null
            && key.Length > Prefix.Length + account.Length + 1
            && key.StartsWith(Prefix, StringComparison.Ordinal)
            && string.CompareOrdinal(key, Prefix.Length, account, 0, account.Length) == 0
            && key[Prefix.Length + account.Length] == '.';
    }

    private static string KeyOf(string account, FavouriteKind kind) => Prefix + account + "." + kind;

    public static FavouriteItem? Get(FavouriteKind kind)
    {
        var account = _account;
        if (account == null)
            return null;
        lock (Gate)
        {
            if (Cache.TryGetValue(kind, out var known))
                return known;
        }
        var item = Parse(Settings.ReadValue(KeyOf(account, kind), string.Empty));
        lock (Gate)
        {
            if (string.Equals(account, _account, StringComparison.Ordinal))
                Cache[kind] = item;
        }
        return item;
    }

    public static bool Has(FavouriteKind kind) => Get(kind) != null;

    // kinds this row's item is favourite for, usually none. a share or link counts as its target
    public static List<FavouriteKind> KindsOf(in InventoryEntry entry)
    {
        var kinds = new List<FavouriteKind>();
        if (entry.IsFolder || _account == null)
            return kinds;
        foreach (var kind in FavouriteKinds.All)
        {
            if (Get(kind) is { } item && item.Is(entry))
                kinds.Add(kind);
        }
        return kinds;
    }

    public static bool IsFavourite(FavouriteKind kind, in InventoryEntry entry) => Get(kind) is { } item && item.Is(entry);

    public static bool Set(FavouriteKind kind, in InventoryEntry entry)
    {
        var account = _account;
        if (account == null || !SignedIn || string.IsNullOrEmpty(entry.Id))
            return false;
        Settings.WriteValue(KeyOf(account, kind), Format(FavouriteItem.From(entry)));
        return true;
    }

    public static void Clear(FavouriteKind kind)
    {
        var account = _account;
        if (account != null)
            Settings.DeleteValue(KeyOf(account, kind));
    }

    // where the item was last found. written only when it moved so a spawn doesn't rewrite the setting every time
    internal static void Seen(FavouriteKind kind, in InventoryEntry entry)
    {
        var account = _account;
        if (account == null || Get(kind) is not { } stored || !stored.Is(entry))
            return;
        var now = FavouriteItem.From(entry);
        if (now == stored with { ItemKind = now.ItemKind })
            return;
        Settings.WriteValue(KeyOf(account, kind), Format(now with { ItemKind = string.IsNullOrEmpty(now.ItemKind) ? stored.ItemKind : now.ItemKind }));
    }

    private static void OnSettingChanged(string key, bool fromAccount)
    {
        if (!key.StartsWith(Prefix, StringComparison.Ordinal))
            return;
        int dot = key.LastIndexOf('.');
        if (dot < Prefix.Length || !Enum.TryParse(key.Substring(dot + 1), out FavouriteKind kind))
            return;
        lock (Gate)
            Cache.Remove(kind);
        System.Threading.Interlocked.Increment(ref _version);
        Changed?.Invoke(kind);
    }

    private sealed class Stored
    {
        public string? Id { get; set; }
        public string? Hash { get; set; }
        public string? Name { get; set; }
        public string? Folder { get; set; }
        public bool World { get; set; }
        public string? Kind { get; set; }
        public string? Owner { get; set; }
        public string? Via { get; set; }
        public string? ViaFolder { get; set; }
    }

    private static string Format(in FavouriteItem item)
        => JsonSerializer.Serialize(new Stored
        {
            Id = item.Id,
            Hash = item.Hash,
            Name = item.Name,
            Folder = item.Folder,
            World = item.IsWorld,
            Kind = item.ItemKind,
            Owner = item.Owner,
            Via = item.Via,
            ViaFolder = item.ViaFolder,
        }, Json);

    private static FavouriteItem? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        try
        {
            var stored = JsonSerializer.Deserialize<Stored>(text, Json);
            if (stored == null || string.IsNullOrEmpty(stored.Id))
                return null;
            static string? Text(string? value) => string.IsNullOrEmpty(value) ? null : value;
            string? via = Text(stored.Via);
            return new FavouriteItem(stored.Id, stored.Hash ?? string.Empty, stored.Name ?? string.Empty,
                Text(stored.Folder) ?? (via == null ? Inventory.Root : null), stored.World, stored.Kind ?? string.Empty,
                Text(stored.Owner), via, Text(stored.ViaFolder));
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
