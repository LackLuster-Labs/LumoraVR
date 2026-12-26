// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Threading.Tasks;
using Lumora.Nexus.Cloud.Cdn;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core;

// the signed in account's coins. the service keeps the ledger, this only holds the balance the coin chips show
public static class Wallet
{
    // a coin surface opening again this soon asks nothing
    private static readonly TimeSpan ReadGap = TimeSpan.FromSeconds(10);
    // with the service down every surface open would ask again
    private static readonly TimeSpan AskGap = TimeSpan.FromSeconds(3);

    private static readonly object Gate = new();
    private static LumoraClient? _client;
    private static int _generation;
    private static bool _known;
    private static long _balance;
    private static DateTime _readAt = DateTime.MinValue;
    private static DateTime _askedAt = DateTime.MinValue;
    private static Task? _reading;

    // raised off the main thread, on sign out too when the balance goes unknown
    public static event Action? BalanceChanged;

    public static bool Known { get { lock (Gate) return _known; } }

    // 0 while unknown
    public static long Balance { get { lock (Gate) return _balance; } }

    public static void Attach(LumoraClient client)
    {
        if (_client != null)
        {
            _client.Authenticated -= OnAuthenticated;
            _client.SignedOut -= OnSignedOut;
        }
        _client = client;
        client.Authenticated += OnAuthenticated;
        client.SignedOut += OnSignedOut;
        if (client.IsAuthenticated)
            OnAuthenticated(null!);
    }

    private static void OnAuthenticated(Session session)
    {
        Forget();
        _ = RefreshAsync(force: true);
    }

    private static void OnSignedOut() => Forget();

    private static void Forget()
    {
        bool was;
        lock (Gate)
        {
            _generation++;
            was = _known;
            _known = false;
            _balance = 0;
            _readAt = DateTime.MinValue;
            _askedAt = DateTime.MinValue;
            _reading = null;
        }
        if (was)
            Raise();
    }

    // coin surfaces call this as they open
    public static Task RefreshAsync(bool force = false)
    {
        var client = _client ?? Engine.Current?.CDNClient;
        if (client == null || !client.IsAuthenticated)
            return Task.CompletedTask;
        int generation;
        lock (Gate)
        {
            if (_reading is { IsCompleted: false } running)
                return running;
            var now = DateTime.UtcNow;
            if (now - _askedAt < AskGap || (!force && _known && now - _readAt < ReadGap))
                return Task.CompletedTask;
            _askedAt = now;
            generation = _generation;
        }
        var reading = ReadAsync(client, generation);
        lock (Gate)
        {
            if (generation == _generation)
                _reading = reading;
        }
        return reading;
    }

    private static async Task ReadAsync(LumoraClient client, int generation)
    {
        bool changed = false;
        try
        {
            var answer = await client.GetWallet().ConfigureAwait(false);
            lock (Gate)
            {
                if (generation != _generation)
                    return;
                if (answer is { Success: true, Data: { } wallet })
                {
                    long balance = System.Math.Max(0, wallet.Balance);
                    changed = !_known || _balance != balance;
                    _known = true;
                    _balance = balance;
                    _readAt = DateTime.UtcNow;
                }
                else
                    LumoraLogger.Log($"Wallet: balance not read ({(int)answer.Status}): {answer.Message}");
            }
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"Wallet: balance read failed: {ex.Message}");
        }
        if (changed)
            Raise();
    }

    public static Task<ApiResponse<WalletHistory>> HistoryAsync(int page = 1)
    {
        var client = _client ?? Engine.Current?.CDNClient;
        return client == null
            ? Task.FromResult(ApiResponse<WalletHistory>.Fail(System.Net.HttpStatusCode.ServiceUnavailable, "Offline"))
            : client.GetWalletHistory(page);
    }

    private static void Raise()
    {
        try
        {
            BalanceChanged?.Invoke();
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"Wallet: a balance listener failed: {ex.Message}");
        }
    }
}
