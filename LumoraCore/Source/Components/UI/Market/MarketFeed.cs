// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Assets;
using Lumora.Core.Components.UI.Worlds;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

// what the market screen has read, keyed by what was asked. every answer lands on the world thread and bumps Version,
// the screen redraws when that moves. nothing is read until something shows it - xlinka
internal sealed class MarketFeed
{
    public enum State
    {
        Loading,
        Ready,
        Offline,
        SignedOut,
        Gone,
    }

    private static readonly TimeSpan Stale = TimeSpan.FromMinutes(3);

    public sealed class Listing
    {
        public readonly string Key;
        public readonly MarketSearch Ask;
        public readonly List<MarketCard> Cards = new();
        public State State = State.Loading;
        public long Total;
        public int Page;
        public DateTime ReadAt = DateTime.MinValue;
        public bool Reading;

        public Listing(string key, MarketSearch ask)
        {
            Key = key;
            Ask = ask;
        }

        public bool More => State == State.Ready && Cards.Count < Total;
    }

    public sealed class StoreList
    {
        public readonly string Key;
        public readonly MarketStoreSearch Ask;
        public readonly List<MarketStoreCard> Cards = new();
        public State State = State.Loading;
        public long Total;
        public int Page;
        public DateTime ReadAt = DateTime.MinValue;
        public bool Reading;

        public StoreList(string key, MarketStoreSearch ask)
        {
            Key = key;
            Ask = ask;
        }

        public bool More => State == State.Ready && Cards.Count < Total;
    }

    private readonly Worker _owner;
    private readonly Dictionary<string, Listing> _lists = new(StringComparer.Ordinal);
    private readonly Dictionary<string, StoreList> _storeLists = new(StringComparer.Ordinal);
    private readonly Dictionary<string, MarketDetail> _details = new(StringComparer.Ordinal);
    private readonly Dictionary<string, State> _detailState = new(StringComparer.Ordinal);
    private readonly Dictionary<string, MarketStore> _stores = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, State> _storeState = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _getting = new(StringComparer.Ordinal);

    public readonly ThumbnailCache Pictures;
    public int Version { get; private set; }

    public MarketFeed(Worker owner, Slot host)
    {
        _owner = owner;
        Pictures = new ThumbnailCache(owner, host.AddSlot("Market pictures"));
    }

    private static LumoraClient? Client => Engine.Current?.CDNClient is { IsAuthenticated: true } client ? client : null;

    public Listing Shelf(string kind, string sort, bool featured = false)
        => Want(new MarketSearch { Kind = kind, Sort = sort, Featured = featured ? true : null });

    public Listing Found(string kind, string text) => Want(new MarketSearch { Kind = kind, Text = text.Trim(), Sort = MarketSorts.Popular });

    public Listing OfStore(string storeId, string? kind, string? text = null)
        => Want(new MarketSearch { Store = storeId, Kind = kind, Sort = MarketSorts.New, Text = string.IsNullOrWhiteSpace(text) ? null : text.Trim() });

    public StoreList Stores(string? text, string sort)
    {
        var ask = new MarketStoreSearch { Text = string.IsNullOrWhiteSpace(text) ? null : text.Trim(), Sort = sort };
        string key = $"{ask.Sort}|{ask.Text}";
        if (!_storeLists.TryGetValue(key, out var list))
            _storeLists[key] = list = new StoreList(key, ask);
        if (!list.Reading && (list.State != State.Ready || DateTime.UtcNow - list.ReadAt > Stale))
            ReadStores(list, 1);
        return list;
    }

    public void Further(StoreList list)
    {
        if (list.More && !list.Reading)
            ReadStores(list, list.Page + 1);
    }

    public void Again(StoreList list)
    {
        if (!list.Reading)
            ReadStores(list, 1);
    }

    private void ReadStores(StoreList list, int page)
    {
        var client = Client;
        if (client == null)
        {
            list.State = State.SignedOut;
            Version++;
            return;
        }
        list.Reading = true;
        if (page == 1 && list.State != State.Ready)
            list.State = State.Loading;
        var ask = list.Ask with { Page = page };
        _owner.StartTask(async () =>
        {
            await WorldContext.ToBackground();
            var answer = await client.SearchMarketStores(ask).ConfigureAwait(false);
            await WorldContext.ToWorld();
            LandStores(list, page, answer);
        });
    }

    private void LandStores(StoreList list, int page, ApiResponse<MarketStorePage> answer)
    {
        list.Reading = false;
        if (!answer.Success || answer.Data == null)
        {
            if (page == 1)
                list.State = State.Offline;
            Version++;
            return;
        }
        if (page == 1)
            list.Cards.Clear();
        foreach (var card in answer.Data.Rows)
        {
            if (!list.Cards.Exists(c => c.Id == card.Id))
                list.Cards.Add(card);
            Pictures.OfferHash(StoreKey(card.Id), card.PictureHash);
        }
        list.Total = answer.Data.Total;
        list.Page = page;
        list.State = State.Ready;
        list.ReadAt = DateTime.UtcNow;
        Version++;
    }

    private Listing Want(MarketSearch ask)
    {
        string key = $"{ask.Kind}|{ask.Sort}|{ask.Featured}|{ask.Store}|{ask.Text}";
        if (!_lists.TryGetValue(key, out var list))
            _lists[key] = list = new Listing(key, ask);
        if (!list.Reading && (list.State != State.Ready || DateTime.UtcNow - list.ReadAt > Stale))
            Read(list, 1);
        return list;
    }

    public void Further(Listing list)
    {
        if (list.More && !list.Reading)
            Read(list, list.Page + 1);
    }

    public void Again(Listing list)
    {
        if (!list.Reading)
            Read(list, 1);
    }

    private void Read(Listing list, int page)
    {
        var client = Client;
        if (client == null)
        {
            list.State = State.SignedOut;
            Version++;
            return;
        }
        list.Reading = true;
        if (page == 1 && list.State != State.Ready)
            list.State = State.Loading;
        var ask = list.Ask with { Page = page };
        _owner.StartTask(async () =>
        {
            await WorldContext.ToBackground();
            var answer = ask.Store != null
                ? await client.GetMarketStoreListings(ask.Store, ask.Kind, ask.Sort, page, ask.Text).ConfigureAwait(false)
                : await client.SearchMarket(ask).ConfigureAwait(false);
            await WorldContext.ToWorld();
            Land(list, page, answer);
        });
    }

    private void Land(Listing list, int page, ApiResponse<MarketPage> answer)
    {
        list.Reading = false;
        if (!answer.Success || answer.Data == null)
        {
            // a later page failing keeps what was there
            if (page == 1)
                list.State = State.Offline;
            Version++;
            return;
        }
        if (page == 1)
            list.Cards.Clear();
        foreach (var card in answer.Data.Rows)
        {
            if (!list.Cards.Exists(c => c.Id == card.Id))
                list.Cards.Add(card);
            Pictures.OfferHash(card.Id, card.PictureHash);
        }
        list.Total = answer.Data.Total;
        list.Page = page;
        list.State = State.Ready;
        list.ReadAt = DateTime.UtcNow;
        Version++;
    }

    // null until read, a card from a list stands in on the page meanwhile
    public MarketDetail? Detail(string id, out State state)
    {
        if (_details.TryGetValue(id, out var detail))
        {
            state = State.Ready;
            return detail;
        }
        if (!_detailState.ContainsKey(id))
            ReadDetail(id);
        state = _detailState.GetValueOrDefault(id, State.Loading);
        return null;
    }

    private void ReadDetail(string id)
    {
        var client = Client;
        if (client == null)
        {
            _detailState[id] = State.SignedOut;
            Version++;
            return;
        }
        _detailState[id] = State.Loading;
        _owner.StartTask(async () =>
        {
            await WorldContext.ToBackground();
            var answer = await client.GetMarketListing(id).ConfigureAwait(false);
            await WorldContext.ToWorld();
            LandDetail(id, answer);
        });
    }

    private void LandDetail(string id, ApiResponse<MarketDetail> answer)
    {
        if (answer.Success && answer.Data != null)
        {
            _details[id] = answer.Data;
            _detailState[id] = State.Ready;
            Pictures.OfferHash(id, answer.Data.PictureHash);
            Pictures.OfferHash(SpinKey(id), answer.Data.SpinHash);
            Pictures.OfferHash(StoreKey(answer.Data.Store.Id), answer.Data.Store.PictureHash);
        }
        else
        {
            // a listing staff never let through answers 404 to everyone but its owner
            _detailState[id] = answer.Status is System.Net.HttpStatusCode.Gone or System.Net.HttpStatusCode.NotFound ? State.Gone : State.Offline;
        }
        Version++;
    }

    // what My store already read about one of your own, so its page opens with it at once
    public void Know(MarketDetail detail)
    {
        _details[detail.Id] = detail;
        _detailState[detail.Id] = State.Ready;
        Pictures.OfferHash(detail.Id, detail.PictureHash);
        Pictures.OfferHash(SpinKey(detail.Id), detail.SpinHash);
        Pictures.OfferHash(StoreKey(detail.Store.Id), detail.Store.PictureHash);
        Version++;
    }

    public MarketStore? Store(string idOrHandle, out State state)
    {
        if (_stores.TryGetValue(idOrHandle, out var store))
        {
            state = State.Ready;
            return store;
        }
        if (!_storeState.ContainsKey(idOrHandle))
            ReadStore(idOrHandle);
        state = _storeState.GetValueOrDefault(idOrHandle, State.Loading);
        return null;
    }

    private void ReadStore(string idOrHandle)
    {
        var client = Client;
        if (client == null)
        {
            _storeState[idOrHandle] = State.SignedOut;
            Version++;
            return;
        }
        _storeState[idOrHandle] = State.Loading;
        _owner.StartTask(async () =>
        {
            await WorldContext.ToBackground();
            var answer = await client.GetMarketStore(idOrHandle).ConfigureAwait(false);
            await WorldContext.ToWorld();
            LandStore(idOrHandle, answer);
        });
    }

    private void LandStore(string idOrHandle, ApiResponse<MarketStore> answer)
    {
        if (answer.Success && answer.Data is { } store)
        {
            _stores[idOrHandle] = store;
            _stores[store.Id] = store;
            _stores[store.Handle] = store;
            _storeState[idOrHandle] = State.Ready;
            Pictures.OfferHash(StoreKey(store.Id), store.PictureHash);
            Pictures.OfferHash(BannerKey(store.Id), store.BannerHash);
        }
        else
        {
            _storeState[idOrHandle] = State.Offline;
        }
        Version++;
    }

    private WalletHistory? _history;
    private State _historyState = State.Loading;
    private DateTime _historyAt = DateTime.MinValue;
    private bool _historyReading;

    public WalletHistory? History(out State state)
    {
        if (!_historyReading && DateTime.UtcNow - _historyAt > Stale)
            ReadHistory();
        state = _historyState;
        return _history;
    }

    private void ReadHistory()
    {
        var client = Client;
        if (client == null)
        {
            _history = null;
            _historyState = State.SignedOut;
            return;
        }
        _historyReading = true;
        _owner.StartTask(async () =>
        {
            await WorldContext.ToBackground();
            var answer = await Wallet.HistoryAsync().ConfigureAwait(false);
            await WorldContext.ToWorld();
            LandHistory(answer);
        });
    }

    private void LandHistory(ApiResponse<WalletHistory> answer)
    {
        _historyReading = false;
        _historyAt = DateTime.UtcNow;
        if (answer.Success && answer.Data != null)
        {
            _history = answer.Data;
            _historyState = State.Ready;
        }
        else if (_history == null)
        {
            _historyState = State.Offline;
        }
        Version++;
    }

    public bool Getting(string id) => _getting.Contains(id);

    // free only, the service says paid_off for anything with a price until paid items open
    // done gets the refusal word or null, and the copy in the inventory
    public void Get(string id, Action<string?, string?> done)
    {
        if (Client == null || !_getting.Add(id))
        {
            if (Client == null)
                done("signed_out", null);
            return;
        }
        Version++;
        _owner.StartTask(async () =>
        {
            await WorldContext.ToBackground();
            var answer = await MarketLicences.GetAsync(id).ConfigureAwait(false);
            await WorldContext.ToWorld();
            _getting.Remove(id);
            if (answer.Success && answer.Data != null && _details.TryGetValue(id, out var detail))
                _details[id] = detail with { Owned = true, HaveVersion = answer.Data.Version };
            Version++;
            done(answer.Success ? null : answer.Error ?? answer.Message, answer.Data?.ItemId);
        });
    }

    // the owner takes back what waits for staff. done gets the refusal word or null
    public void Withdraw(string id, Action<string?> done)
    {
        var client = Client;
        if (client == null || !_getting.Add(id))
        {
            if (client == null)
                done("signed_out");
            return;
        }
        Version++;
        _owner.StartTask(async () =>
        {
            await WorldContext.ToBackground();
            var answer = await client.WithdrawMarketListing(id).ConfigureAwait(false);
            await WorldContext.ToWorld();
            _getting.Remove(id);
            if (answer.Success && answer.Data != null)
                _details[id] = answer.Data;
            Version++;
            done(answer.Success ? null : answer.Error ?? answer.Message);
        });
    }

    public IAssetProvider<TextureAsset>? Picture(string key) => Pictures.Get(key);

    public static string SpinKey(string id) => "spin:" + id;
    public static string StoreKey(string storeId) => "store:" + storeId;
    public static string BannerKey(string storeId) => "banner:" + storeId;

    public void OfferStorePicture(MarketStoreRef store) => Pictures.OfferHash(StoreKey(store.Id), store.PictureHash);

    public void Clear()
    {
        _lists.Clear();
        _storeLists.Clear();
        _details.Clear();
        _detailState.Clear();
        _stores.Clear();
        _storeState.Clear();
        _history = null;
        _historyAt = DateTime.MinValue;
        Pictures.Clear();
        Version++;
    }
}
