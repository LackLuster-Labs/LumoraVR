// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Nexus.Cloud.Cdn;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core;

public static class AccountSettings
{
    public const string WebAccessSites = "WebAccess.Sites.";
    // localhost ports and LAN addresses are per machine, on another one they hit nothing or someone else's lights
    public const string WebAccessThisMachine = "WebAccess.ThisMachine.";
    // the remembered sign in, machine keys
    public const string SignInUserKey = "Account.UserId";
    public const string SignInTokenKey = "Account.Token";

    private static readonly TimeSpan PushDelay = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan SwapWait = TimeSpan.FromSeconds(10);

    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static readonly Dictionary<string, long> ServerChanged = new(StringComparer.Ordinal);
    private static LumoraClient? _client;
    private static Timer? _pushTimer;
    private static bool _quietFailure;
    // account ServerChanged describes, null until a sync knows who signed in
    private static volatile string? _account;

    // post sign-in sync finished, reached the account or not. raised off the main thread
    public static event Action? Pulled;

    // account reached since this sign in, its values are in EngineSettings
    public static bool Answered { get; private set; }

    // kept per account on this machine and synced with it. everything else stays with the machine
    public static bool PerAccount(string key)
        => key.StartsWith(WebAccessSites, StringComparison.Ordinal) || EngineSettings.FollowsAccount(key)
           || Components.Import.ModelImportPreferences.Follows(key) || Components.Scripting.ScriptCardOverview.Follows(key)
           || key == Components.Scripting.ScriptFlowFlash.Key
           || Components.Scripting.ScriptTextPanelPrefs.Follows(key) || Components.UI.InventoryPrefs.Follows(key)
           || Components.ColorSwatchStore.Follows(key) || Components.UI.PeopleOpenOn.Follows(key) || IsModuleKey(key)
           || Components.Avatar.PoseMemory.Follows(key) || Components.UI.QuickLayout.Follows(key);

    private static readonly object ModuleGate = new();
    private static volatile string[] _moduleKeys = Array.Empty<string>();

    // register before the store is first read or the key misses the first account sync.
    // stampKey transfers the old change timestamp into the store, then gets removed - xlinka
    public static void FollowModuleKey(string key, string? stampKey = null)
    {
        if (string.IsNullOrEmpty(key))
            return;
        lock (ModuleGate)
        {
            if (Array.IndexOf(_moduleKeys, key) < 0)
            {
                var grown = new string[_moduleKeys.Length + 1];
                _moduleKeys.CopyTo(grown, 0);
                grown[^1] = key;
                _moduleKeys = grown;
            }
        }
        if (!string.IsNullOrEmpty(stampKey))
            Settings.TakeStamp(key, stampKey);
    }

    private static bool IsModuleKey(string key)
    {
        var keys = _moduleKeys;
        for (int i = 0; i < keys.Length; i++)
        {
            if (string.Equals(keys[i], key, StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    // favourite keys carry the account id themselves so they sync from the machine set
    public static bool Follows(string key) => PerAccount(key) || Favourites.Follows(key);

    public static void Attach(LumoraClient client)
    {
        if (_client != null)
            return;
        _client = client;
        client.Authenticated += _ =>
        {
            Answered = false;
            Start(SyncAsync);
        };
        client.SignedOut += () =>
        {
            Answered = false;
            KnowServer(null);
            Start(SignedOutAsync);
        };
        Settings.Changed += OnSettingChanged;
        if (client.IsAuthenticated)
            Start(SyncAsync);
    }

    // last thing before exit, what the push takes from the account goes to disk with the rest
    public static void Flush(TimeSpan timeout)
    {
        try
        {
            if (_client?.IsAuthenticated == true)
            {
                _pushTimer?.Change(Timeout.Infinite, Timeout.Infinite);
                Task.Run(PushAsync).Wait(timeout);
            }
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"AccountSettings: last push failed: {ex.Message}");
        }
        finally
        {
            Settings.Flush();
        }
    }

    private static void OnSettingChanged(string key, bool fromAccount)
    {
        // a remembered sign in that came back expired got dropped, the values it opened go back to the signed out ones
        if (key == SignInTokenKey && _client is { IsAuthenticated: false } && !Settings.HasValue(key))
        {
            Start(SignedOutAsync);
            return;
        }
        if (fromAccount || !Follows(key) || _client?.IsAuthenticated != true || _account == null)
            return;
        (_pushTimer ??= new Timer(_ => Start(PushAsync))).Change(PushDelay, Timeout.InfiniteTimeSpan);
    }

    // off the game's synchronisation context, so nothing here waits on the main thread
    private static void Start(Func<Task> work) => Task.Run(work);

    private static void KnowServer(string? account)
    {
        lock (ServerChanged)
        {
            ServerChanged.Clear();
            _account = account;
        }
    }

    private static async Task SignedOutAsync()
    {
        await Gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_client?.IsAuthenticated != true)
                await UseAccountAsync(null).ConfigureAwait(false);
        }
        finally
        {
            Gate.Release();
        }
    }

    // on the main thread, engine edits not saved yet land in the account they were made under before the swap
    // a stuck main thread only delays the swap, the sync writes into the right account either way
    private static Task UseAccountAsync(string? account)
    {
        if (string.Equals(Settings.ActiveAccount, account, StringComparison.Ordinal))
            return Task.CompletedTask;
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Swap()
        {
            try
            {
                EngineSettings.Commit();
                Settings.UseAccount(account);
                EngineSettings.ReloadForAccount();
            }
            catch (Exception ex)
            {
                LumoraLogger.Warn($"AccountSettings: could not swap to the signed in account's settings: {ex.Message}");
            }
            finally
            {
                done.TrySetResult();
            }
        }
        var world = Engine.Current?.WorldManager?.UserspaceWorld;
        if (world != null)
            world.RunSynchronously(Swap);
        else
            Swap();
        return Task.WhenAny(done.Task, Task.Delay(SwapWait));
    }

    // pull all, take newer remote, push newer local
    private static async Task SyncAsync()
    {
        var client = _client;
        if (client?.IsAuthenticated != true)
            return;
        await Gate.WaitAsync().ConfigureAwait(false);
        try
        {
            // favourite keys carry the account id, Favourites needs the account first or they get refused
            await Favourites.KnowAccountAsync(client).ConfigureAwait(false);
            // values are kept per account id, without one a pull would land in the signed out set
            var account = Favourites.Account;
            if (account == null || !client.IsAuthenticated)
            {
                Failed("the signed in account's id is unknown");
                return;
            }
            if (!string.Equals(account, _account, StringComparison.Ordinal))
                KnowServer(account);
            await UseAccountAsync(account).ConfigureAwait(false);
            var pulled = await client.GetAccountSettings().ConfigureAwait(false);
            if (!pulled.Success || pulled.Data == null)
            {
                Failed(pulled.Message);
                return;
            }
            bool engine = Take(account, pulled.Data.Entries);
            engine |= await PushNewerAsync(client, account).ConfigureAwait(false);
            _quietFailure = false;
            if (engine)
                ReloadEngineSettings();
            MarkAnswered();
        }
        finally
        {
            Gate.Release();
            Pulled?.Invoke();
        }
    }

    private static async Task PushAsync()
    {
        var client = _client;
        if (client?.IsAuthenticated != true)
            return;
        await Gate.WaitAsync().ConfigureAwait(false);
        try
        {
            // only the account the store has open, mid swap there is nothing of ours to send
            var account = _account;
            if (account == null || !string.Equals(account, Settings.ActiveAccount, StringComparison.Ordinal))
                return;
            if (await PushNewerAsync(client, account).ConfigureAwait(false))
                ReloadEngineSettings();
        }
        finally
        {
            Gate.Release();
        }
    }

    // the response is the account's whole merged copy, newer keys from other computers are taken
    // true when that touched an engine setting
    private static async Task<bool> PushNewerAsync(LumoraClient client, string account)
    {
        var outgoing = new List<AccountSettingEntry>();
        lock (ServerChanged)
        {
            foreach (var entry in Settings.AccountEntries(account))
            {
                if (ServerChanged.TryGetValue(entry.Key, out long known) && known >= entry.Changed)
                    continue;
                outgoing.Add(new AccountSettingEntry
                {
                    Key = entry.Key,
                    Value = entry.Value,
                    Changed = entry.Changed,
                    Removed = entry.Value == null,
                });
            }
        }
        if (outgoing.Count == 0)
            return false;
        var merged = await client.MergeAccountSettings(outgoing).ConfigureAwait(false);
        if (!merged.Success || merged.Data == null)
        {
            Failed(merged.Message);
            return false;
        }
        _quietFailure = false;
        return Take(account, merged.Data.Entries);
    }

    // into that account's own set even if a sign out swapped the store meanwhile
    private static bool Take(string account, List<AccountSettingEntry> entries)
    {
        bool engine = false;
        foreach (var entry in entries)
        {
            if (string.IsNullOrEmpty(entry.Key))
                continue;
            lock (ServerChanged)
            {
                if (string.Equals(_account, account, StringComparison.Ordinal))
                    ServerChanged[entry.Key] = entry.Changed;
            }
            if (Settings.ApplyAccountEntry(account, new Settings.AccountEntry(entry.Key, entry.Removed ? null : entry.Value ?? "", entry.Changed))
                && EngineSettings.FollowsAccount(entry.Key))
                engine = true;
        }
        return engine;
    }

    // main thread only, EngineSettings listeners touch the windowing and the renderer
    private static void ReloadEngineSettings()
    {
        var world = Engine.Current?.WorldManager?.UserspaceWorld;
        if (world != null)
            world.RunSynchronously(EngineSettings.Reload);
        else
            EngineSettings.Reload();
    }

    // queued behind the reload, so anyone reading Answered also sees the account's settings
    private static void MarkAnswered()
    {
        var world = Engine.Current?.WorldManager?.UserspaceWorld;
        if (world != null)
            world.RunSynchronously(() => Answered = _client?.IsAuthenticated == true);
        else
            Answered = true;
    }

    // report once until it works again, a down server is down for every push
    private static void Failed(string? reason)
    {
        if (_quietFailure)
            return;
        _quietFailure = true;
        LumoraLogger.Warn($"AccountSettings: could not reach the account's settings: {reason ?? "no reason given"}");
    }
}
