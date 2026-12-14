// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Nexus.Cloud.Cdn;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core;

// shares waiting on this account's yes and who it blocked from sharing, asked every minute while signed in and
// straight away after anything changes them. both events come off a worker thread, hop to your own before touching
// a tree - xlinka
public static class ShareInbox
{
    private static readonly TimeSpan Every = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan Soon = TimeSpan.FromSeconds(1);
    private static readonly object Gate = new();
    private static readonly HashSet<string> Seen = new(StringComparer.Ordinal);
    private static IReadOnlyList<InventoryShareRequest> _requests = Array.Empty<InventoryShareRequest>();
    private static IReadOnlyList<InventoryShareBlock> _blocked = Array.Empty<InventoryShareBlock>();
    private static string? _account;
    private static long _generation;
    private static bool _read;
    private static CancellationTokenSource? _run;
    private static readonly SemaphoreSlim Poke = new(0, 1);

    // the lists changed, or the account did
    public static event Action? Changed;

    // requests seen for the first time. AtSignIn is the lot already waiting when the account signed in, so a notice
    // can sum those up instead of naming each
    public static event Action<Arrival>? Arrived;

    public sealed record Arrival(IReadOnlyList<InventoryShareRequest> Requests, bool AtSignIn);

    public static event Action? OpenRequested;

    public static void RequestOpen() => OpenRequested?.Invoke();

    public static IReadOnlyList<InventoryShareRequest> Requests
    {
        get
        {
            lock (Gate)
                return _requests;
        }
    }

    public static IReadOnlyList<InventoryShareBlock> Blocked
    {
        get
        {
            lock (Gate)
                return _blocked;
        }
    }

    public static int Count
    {
        get
        {
            lock (Gate)
                return _requests.Count;
        }
    }

    // false until the first answer for this account, so a screen can say it is still asking
    public static bool HasRead
    {
        get
        {
            lock (Gate)
                return _read;
        }
    }

    public static void Start()
    {
        CancellationTokenSource run;
        lock (Gate)
        {
            if (_run != null)
                return;
            _run = run = new CancellationTokenSource();
            InventorySync.Changed += OnSync;
        }
        OnSync();
        var token = run.Token;
        _ = Task.Run(async () =>
        {
            try { await RunAsync(token).ConfigureAwait(false); }
            finally { run.Dispose(); }
        });
    }

    private static void OnSync()
    {
        string? account = InventorySync.SignedIn ? InventorySync.Account : null;
        bool other;
        lock (Gate)
        {
            if (_run == null)
                return;
            other = account != _account;
            if (other)
            {
                _account = account;
                _generation++;
                _read = false;
                _requests = Array.Empty<InventoryShareRequest>();
                _blocked = Array.Empty<InventoryShareBlock>();
                Seen.Clear();
            }
        }
        if (other)
        {
            Changed?.Invoke();
            Refresh();
        }
    }

    public static void Stop()
    {
        CancellationTokenSource? run;
        bool had;
        lock (Gate)
        {
            run = _run;
            _run = null;
            had = ClearLocked();
            InventorySync.Changed -= OnSync;
        }
        if (run == null)
            return;
        run.Cancel();
        if (had)
            Changed?.Invoke();
    }

    public static void Refresh()
    {
        try
        {
            Poke.Release();
        }
        catch (SemaphoreFullException)
        {
        }
    }

    // the minute's look asks for requests only, the block list comes with a look something asked for
    private static async Task RunAsync(CancellationToken stop)
    {
        bool asked = true;
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await LookAsync(asked, stop).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                LumoraLogger.Warn($"ShareInbox: {ex.Message}");
            }
            try
            {
                asked = await Poke.WaitAsync(Every, stop).ConfigureAwait(false);
                // a burst of changes is asked about once
                await Task.Delay(Soon, stop).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private static async Task LookAsync(bool withBlocks, CancellationToken stop)
    {
        var client = Inventory.Client;
        string? account = InventorySync.SignedIn ? InventorySync.Account : null;
        if (client == null || !client.IsAuthenticated || string.IsNullOrEmpty(account))
        {
            Forget(stop);
            return;
        }
        long generation;
        lock (Gate)
            generation = _generation;
        var incoming = await client.GetIncomingShares().ConfigureAwait(false);
        bool firstLook;
        lock (Gate)
            firstLook = _account != account || !_read;
        var blocks = withBlocks || firstLook ? await client.GetShareBlocks().ConfigureAwait(false) : null;
        if (incoming.Failed || incoming.Data == null)
            return;
        if (stop.IsCancellationRequested || !ReferenceEquals(client, Inventory.Client)
            || !InventorySync.SignedIn || InventorySync.Account != account)
            return;

        List<InventoryShareRequest> fresh = new();
        bool atSignIn;
        bool changed;
        lock (Gate)
        {
            // an old account's reply can finish after sign-out or a new inbox run - xlinka
            if (_run == null || _run.Token != stop || stop.IsCancellationRequested || _generation != generation)
                return;
            if (_account != account)
            {
                _account = account;
                _read = false;
                _blocked = Array.Empty<InventoryShareBlock>();
                Seen.Clear();
            }
            atSignIn = !_read;
            bool blocksRead = blocks is { Success: true, Data: not null };
            changed = atSignIn || !Same(_requests, incoming.Data) || (blocksRead && !Same(_blocked, blocks!.Data!));
            _requests = incoming.Data;
            if (blocksRead)
                _blocked = blocks!.Data!;
            _read = true;
            foreach (var request in incoming.Data)
            {
                if (Seen.Add(request.Id))
                    fresh.Add(request);
            }
        }
        if (changed)
            Changed?.Invoke();
        if (fresh.Count > 0)
            Arrived?.Invoke(new Arrival(fresh, atSignIn));
    }

    private static void Forget(CancellationToken stop)
    {
        bool had;
        lock (Gate)
        {
            if (_run == null || _run.Token != stop || stop.IsCancellationRequested)
                return;
            had = ClearLocked();
        }
        if (had)
            Changed?.Invoke();
    }

    private static bool ClearLocked()
    {
        bool had = _account != null || _requests.Count > 0 || _blocked.Count > 0;
        _account = null;
        _generation++;
        _read = false;
        _requests = Array.Empty<InventoryShareRequest>();
        _blocked = Array.Empty<InventoryShareBlock>();
        Seen.Clear();
        return had;
    }

    private static bool Same(IReadOnlyList<InventoryShareRequest> a, IReadOnlyList<InventoryShareRequest> b)
    {
        if (a.Count != b.Count)
            return false;
        for (int i = 0; i < a.Count; i++)
        {
            if (a[i] != b[i])
                return false;
        }
        return true;
    }

    private static bool Same(IReadOnlyList<InventoryShareBlock> a, IReadOnlyList<InventoryShareBlock> b)
    {
        if (a.Count != b.Count)
            return false;
        for (int i = 0; i < a.Count; i++)
        {
            if (a[i] != b[i])
                return false;
        }
        return true;
    }
}
