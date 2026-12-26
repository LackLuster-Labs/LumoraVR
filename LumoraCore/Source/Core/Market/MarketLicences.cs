// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using Lumora.Nexus.Cloud.Cdn;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core;

// who holds which market listing. this account's own list from licences/mine, anyone else through checks batched
// per listing. both kept 2 minutes so a refund, takedown or trial end reaches every session about that soon
// nothing blocks, a question with no answer yet reads Unknown and goes out -xlinka
public static class MarketLicences
{
    public static readonly TimeSpan Fresh = TimeSpan.FromMinutes(2);
    // after a failed ask. the seal pass asks twice a second and a dead service would get hammered
    private static readonly TimeSpan AskGap = TimeSpan.FromSeconds(30);
    // checks asked within this go out as one call per listing
    private static readonly TimeSpan Gather = TimeSpan.FromMilliseconds(150);

    private readonly record struct Held(MarketHold Hold, DateTime? EndsAt, DateTime At);

    private static readonly object Gate = new();
    private static LumoraClient? _client;
    private static string? _account;
    private static int _generation;

    private static Dictionary<string, MarketLicenceInfo>? _mine;
    private static DateTime _mineAt = DateTime.MinValue;
    private static DateTime _mineAskedAt = DateTime.MinValue;
    private static bool _mineAsking;

    private static readonly Dictionary<(string Listing, string Account), Held> Checked = new();
    private static readonly Dictionary<(string Listing, string Account), DateTime> AskedAt = new();
    private static readonly Dictionary<string, HashSet<string>> Waiting = new(StringComparer.Ordinal);
    private static bool _flushing;

    // this account's own list changed or went, raised off the main thread
    public static event Action? Changed;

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

    private static LumoraClient? Client => _client ?? Engine.Current?.CDNClient;

    private static void OnAuthenticated(Session session)
    {
        lock (Gate)
            Forget(_client?.AccountUserId);
        Raise();
        _ = RefreshMineAsync(force: true);
    }

    private static void OnSignedOut()
    {
        lock (Gate)
            Forget(null);
        Raise();
    }

    // under Gate
    private static void Forget(string? account)
    {
        _account = account;
        _generation++;
        _mine = null;
        _mineAt = DateTime.MinValue;
        _mineAskedAt = DateTime.MinValue;
        _mineAsking = false;
        Checked.Clear();
        AskedAt.Clear();
        Waiting.Clear();
    }

    // under Gate. the account id fills in after Authenticated on some sign ins
    private static bool Follow(LumoraClient? client)
    {
        var account = client?.AccountUserId;
        if (string.Equals(account, _account, StringComparison.Ordinal))
            return false;
        Forget(account);
        return true;
    }

    // the listing a market seal names. null when the item id isn't one a listing could have
    public static string? ListingOf(string? itemId) => SealSignature.IsItemId(itemId) ? MarketLimits.ListingPrefix + itemId : null;

    public static bool MineKnown
    {
        get { lock (Gate) return _mine != null; }
    }

    // live ones only, trials run out included until the next read
    public static List<MarketLicenceInfo> Mine()
    {
        lock (Gate)
            return _mine == null ? new List<MarketLicenceInfo>() : _mine.Values.ToList();
    }

    public static MarketHold HoldOf(string? listing, string? account)
    {
        if (string.IsNullOrEmpty(listing) || string.IsNullOrEmpty(account))
            return MarketHold.None;
        var client = Client;
        if (client == null || !client.IsAuthenticated)
            return MarketHold.Unknown;
        var now = DateTime.UtcNow;
        bool changed;
        MarketHold hold;
        lock (Gate)
        {
            changed = Follow(client);
            if (string.Equals(account, client.AccountUserId, StringComparison.Ordinal))
                hold = MineHold(client, listing!, now);
            else
            {
                var key = (listing!, account!);
                if (Checked.TryGetValue(key, out var held))
                {
                    if (now - held.At >= Fresh)
                        Queue(client, key, now);
                    hold = Live(held.Hold, held.EndsAt, now);
                }
                else
                {
                    Queue(client, key, now);
                    hold = MarketHold.Unknown;
                }
            }
        }
        if (changed)
            Raise();
        return hold;
    }

    private static MarketHold Live(MarketHold hold, DateTime? endsAt, DateTime now)
        => hold == MarketHold.Trial && endsAt is { } ends && ends <= now ? MarketHold.None : hold;

    // under Gate
    private static MarketHold MineHold(LumoraClient client, string listing, DateTime now)
    {
        AskMine(client, now, force: false);
        if (_mine == null)
            return MarketHold.Unknown;
        if (!_mine.TryGetValue(listing, out var licence))
            return MarketHold.None;
        return string.Equals(licence.Kind, MarketLicenceKinds.Own, StringComparison.Ordinal) ? MarketHold.Own
            : Live(MarketHold.Trial, licence.EndsAt, now);
    }

    // OWN LIST

    public static Task RefreshMineAsync(bool force = false)
    {
        var client = Client;
        if (client == null || !client.IsAuthenticated)
            return Task.CompletedTask;
        bool changed;
        Task? reading;
        lock (Gate)
        {
            changed = Follow(client);
            reading = AskMine(client, DateTime.UtcNow, force);
        }
        if (changed)
            Raise();
        return reading ?? Task.CompletedTask;
    }

    // under Gate
    private static Task? AskMine(LumoraClient client, DateTime now, bool force)
    {
        if (_mineAsking)
            return null;
        var due = _mine == null ? _mineAskedAt + AskGap : Later(_mineAt + Fresh, _mineAskedAt + AskGap);
        if (!force && now < due)
            return null;
        _mineAsking = true;
        _mineAskedAt = now;
        int generation = _generation;
        return Task.Run(() => ReadMineAsync(client, generation));
    }

    private static DateTime Later(DateTime a, DateTime b) => a > b ? a : b;

    private static async Task ReadMineAsync(LumoraClient client, int generation)
    {
        ApiResponse<List<MarketLicenceInfo>> answer;
        try
        {
            answer = await client.GetMyMarketLicences().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            answer = ApiResponse<List<MarketLicenceInfo>>.FromException(ex);
        }
        bool changed = false;
        lock (Gate)
        {
            if (generation != _generation)
                return;
            _mineAsking = false;
            if (answer is { Success: true, Data: { } rows })
            {
                var mine = new Dictionary<string, MarketLicenceInfo>(StringComparer.Ordinal);
                foreach (var row in rows)
                {
                    if (string.IsNullOrEmpty(row?.Listing))
                        continue;
                    // an own licence beats a trial of the same listing
                    if (!mine.TryGetValue(row.Listing, out var had) || had.Kind != MarketLicenceKinds.Own)
                        mine[row.Listing] = row;
                }
                changed = _mine == null || !Same(_mine, mine);
                _mine = mine;
                _mineAt = DateTime.UtcNow;
            }
            else
                LumoraLogger.Log($"Market: own licences not read ({(int)answer.Status}): {answer.Message}");
        }
        if (changed)
            Raise();
    }

    private static bool Same(Dictionary<string, MarketLicenceInfo> a, Dictionary<string, MarketLicenceInfo> b)
    {
        if (a.Count != b.Count)
            return false;
        foreach (var (listing, licence) in a)
        {
            if (!b.TryGetValue(listing, out var other) || other != licence)
                return false;
        }
        return true;
    }

    // a get or trial the service just granted counts here at once instead of at the next read
    public static void Noted(MarketLicenceInfo licence)
    {
        if (string.IsNullOrEmpty(licence?.Listing))
            return;
        var client = Client;
        bool known;
        lock (Gate)
        {
            Follow(client);
            known = _mine != null;
            if (known && (!_mine!.TryGetValue(licence.Listing, out var had) || had.Kind != MarketLicenceKinds.Own
                || licence.Kind == MarketLicenceKinds.Own))
                _mine[licence.Listing] = licence;
        }
        if (known)
            Raise();
        else
            _ = RefreshMineAsync(force: true);
    }

    // the free get: an own licence and the current version copied into the inventory folder Market. a repeat fetches
    // the newer version
    public static async Task<ApiResponse<MarketGot>> GetAsync(string listingId)
    {
        var client = Client;
        if (client == null || !client.IsAuthenticated)
            return ApiResponse<MarketGot>.Fail(HttpStatusCode.Unauthorized, "Not signed in");
        var answer = await client.GetMarketItem(listingId).ConfigureAwait(false);
        if (answer is { Success: true, Data: { } got })
        {
            Noted(new MarketLicenceInfo { Listing = listingId, Kind = MarketLicenceKinds.Own, Version = got.Version, GotAt = DateTime.UtcNow });
            InventorySync.Touch();
        }
        return answer;
    }

    // OTHER ACCOUNTS

    // under Gate
    private static void Queue(LumoraClient client, (string Listing, string Account) key, DateTime now)
    {
        if (AskedAt.TryGetValue(key, out var asked) && now - asked < AskGap)
            return;
        AskedAt[key] = now;
        if (!Waiting.TryGetValue(key.Listing, out var accounts))
            Waiting[key.Listing] = accounts = new HashSet<string>(StringComparer.Ordinal);
        accounts.Add(key.Account);
        if (_flushing)
            return;
        _flushing = true;
        _ = Task.Run(() => FlushAsync(client));
    }

    private static async Task FlushAsync(LumoraClient client)
    {
        await Task.Delay(Gather).ConfigureAwait(false);
        List<(string Listing, List<string> Accounts)> asking;
        int generation;
        lock (Gate)
        {
            _flushing = false;
            generation = _generation;
            asking = Waiting.Select(pair => (pair.Key, pair.Value.ToList())).ToList();
            Waiting.Clear();
        }
        foreach (var (listing, accounts) in asking)
        {
            for (int start = 0; start < accounts.Count; start += MarketLimits.CheckUsers)
            {
                var chunk = accounts.GetRange(start, System.Math.Min(MarketLimits.CheckUsers, accounts.Count - start));
                ApiResponse<MarketLicenceCheck> answer;
                try
                {
                    answer = await client.CheckMarketLicences(listing, chunk).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    answer = ApiResponse<MarketLicenceCheck>.FromException(ex);
                }
                Settle(listing, chunk, answer, generation);
            }
        }
    }

    // a listing the service doesn't know or took away holds nothing for anyone. anything else unanswered stays
    // Unknown till the gap passes
    private static void Settle(string listing, List<string> accounts, ApiResponse<MarketLicenceCheck> answer, int generation)
    {
        var now = DateTime.UtcNow;
        lock (Gate)
        {
            if (generation != _generation)
                return;
            if (answer is { Success: true, Data: { } check })
            {
                foreach (var account in accounts)
                {
                    var hold = !check.Holders.TryGetValue(account, out var kind) ? MarketHold.None
                        : kind == MarketLicenceKinds.Own ? MarketHold.Own
                        : kind == MarketLicenceKinds.Trial ? MarketHold.Trial
                        : MarketHold.None;
                    DateTime? endsAt = check.EndsAt.TryGetValue(account, out var ends) ? ends : null;
                    Checked[(listing, account)] = new Held(hold, endsAt, now);
                }
            }
            else if (answer.Status is HttpStatusCode.NotFound or HttpStatusCode.Gone)
            {
                foreach (var account in accounts)
                    Checked[(listing, account)] = new Held(MarketHold.None, null, now);
            }
            else
                LumoraLogger.Log($"Market: licence check for {listing} not answered ({(int)answer.Status}): {answer.Message}");
        }
    }

    private static void Raise()
    {
        try
        {
            Changed?.Invoke();
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"Market: a licence listener failed: {ex.Message}");
        }
    }
}
