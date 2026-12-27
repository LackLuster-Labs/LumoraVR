// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Lumora.Nexus.Cloud.Cdn;

// the market on the content service. refusals carry one of MarketErrors in Error, 410 for a listing that is gone
public sealed partial class LumoraClient
{
    private static string MarketRoot => $"{ServiceConfig.Current.ContentBase}/api/market";

    private static string ListingRoute(string listingId) => $"{MarketRoot}/listings/{Uri.EscapeDataString(listingId)}";

    private Task<ApiResponse<T>> MarketCall<T>(HttpMethod method, string url, object? payload = null, CancellationToken ct = default)
        => SendAsync<T>(_api, method, url, payload == null ? null : CreateJsonContent(payload), auth: true, ct);

    public Task<ApiResponse<MarketPage>> SearchMarket(MarketSearch search)
    {
        var query = new List<string> { $"sort={Uri.EscapeDataString(search.Sort)}", $"page={System.Math.Max(1, search.Page)}" };
        void Add(string key, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value))
                query.Add($"{key}={Uri.EscapeDataString(value)}");
        }
        Add("text", search.Text);
        Add("kind", search.Kind);
        if (search.Tags is { Count: > 0 } tags)
            Add("tags", string.Join(',', tags.Where(tag => !string.IsNullOrWhiteSpace(tag))));
        Add("store", search.Store);
        Add("mature", search.Mature);
        if (search.Featured != null)
            query.Add($"featured={(search.Featured.Value ? "true" : "false")}");
        return MarketCall<MarketPage>(HttpMethod.Get, $"{MarketRoot}/search?{string.Join('&', query)}");
    }

    public Task<ApiResponse<MarketDetail>> GetMarketListing(string listingId)
        => MarketCall<MarketDetail>(HttpMethod.Get, ListingRoute(listingId));

    // PUBLISHING, the store owner's

    // every listing of this account's store whatever its visibility, hidden ones too, removed ones left out
    public Task<ApiResponse<List<MarketDetail>>> GetMyMarketListings()
        => MarketCall<List<MarketDetail>>(HttpMethod.Get, $"{MarketRoot}/listings/mine");

    public Task<ApiResponse<MarketReservation>> ReserveMarketListing()
        => MarketCall<MarketReservation>(HttpMethod.Post, $"{MarketRoot}/listings/reserve");

    public Task<ApiResponse<MarketDetail>> CreateMarketListing(MarketListingDraft draft)
        => MarketCall<MarketDetail>(HttpMethod.Post, $"{MarketRoot}/listings", draft);

    public Task<ApiResponse<MarketDetail>> UpdateMarketListing(string listingId, MarketVersionDraft draft)
    {
        var body = new Dictionary<string, object?> { ["itemId"] = draft.ItemId };
        if (draft.Lock != null)
            body["lock"] = draft.Lock;
        if (draft.PartsAllowed != null)
            body["partsAllowed"] = draft.PartsAllowed;
        if (draft.PictureHash != null)
            body["pictureHash"] = draft.PictureHash;
        if (draft.SpinHash != null)
            body["spinHash"] = draft.SpinHash;
        if (draft.SpinFrames != null)
            body["spinFrames"] = draft.SpinFrames;
        return MarketCall<MarketDetail>(HttpMethod.Post, $"{ListingRoute(listingId)}/update", body);
    }

    public Task<ApiResponse<MarketDetail>> EditMarketListing(string listingId, MarketListingEdit edit)
    {
        var body = new Dictionary<string, object?>();
        void Set(string key, object? value)
        {
            if (value != null)
                body[key] = value;
        }
        Set("name", edit.Name);
        Set("visibility", edit.Visibility);
        Set("description", edit.Description);
        Set("tags", edit.Tags?.ToList());
        Set("mature", edit.Mature);
        Set("price", edit.Price);
        Set("trialDays", edit.TrialDays);
        return MarketCall<MarketDetail>(HttpMethod.Patch, ListingRoute(listingId), body);
    }

    public Task<ApiResponse<MarketDetail>> SetMarketListingVisibility(string listingId, string visibility)
        => MarketCall<MarketDetail>(HttpMethod.Post, $"{ListingRoute(listingId)}/visibility", new { visibility });

    public Task<ApiResponse<JsonElement>> DeleteMarketListing(string listingId)
        => MarketCall<JsonElement>(HttpMethod.Delete, ListingRoute(listingId));

    // takes back the pending submission, what was live stays live. 409 not_pending when nothing waits
    public Task<ApiResponse<MarketDetail>> WithdrawMarketListing(string listingId)
        => MarketCall<MarketDetail>(HttpMethod.Post, $"{ListingRoute(listingId)}/withdraw");

    // GETTING

    // free only, a repeat gives the same licence and a fresh copy of the current version
    public Task<ApiResponse<MarketGot>> GetMarketItem(string listingId)
        => MarketCall<MarketGot>(HttpMethod.Post, $"{ListingRoute(listingId)}/get");

    // once per account per listing, ever. 409 trial_used after that
    public Task<ApiResponse<MarketTrialGrant>> StartMarketTrial(string listingId)
        => MarketCall<MarketTrialGrant>(HttpMethod.Post, $"{ListingRoute(listingId)}/trial");

    public Task<ApiResponse<MarketGot>> BuyMarketItem(string listingId, string? code = null)
        => MarketCall<MarketGot>(HttpMethod.Post, $"{ListingRoute(listingId)}/buy", new { code = string.IsNullOrWhiteSpace(code) ? null : code.Trim() });

    // the current version's item record, for a licence holder or the creator. 403 for anyone else
    public Task<ApiResponse<MarketItemRecord>> GetMarketItemRecord(string listingId, CancellationToken ct = default)
        => MarketCall<MarketItemRecord>(HttpMethod.Get, $"{ListingRoute(listingId)}/item", ct: ct);

    public Task<ApiResponse<List<MarketLicenceInfo>>> GetMyMarketLicences(CancellationToken ct = default)
        => MarketCall<List<MarketLicenceInfo>>(HttpMethod.Get, $"{MarketRoot}/licences/mine", ct: ct);

    // at most MarketLimits.CheckUsers accounts a call
    public Task<ApiResponse<MarketLicenceCheck>> CheckMarketLicences(string listingId, IReadOnlyCollection<string> accounts, CancellationToken ct = default)
    {
        var users = string.Join(',', accounts.Where(IsPlainId).Take(MarketLimits.CheckUsers));
        return MarketCall<MarketLicenceCheck>(HttpMethod.Get,
            $"{MarketRoot}/licences/check?listing={Uri.EscapeDataString(listingId)}&users={Uri.EscapeDataString(users)}", ct: ct);
    }

    // STORES

    public Task<ApiResponse<MarketStore>> GetMarketStore(string idOrHandle)
        => MarketCall<MarketStore>(HttpMethod.Get, $"{MarketRoot}/stores/{Uri.EscapeDataString(idOrHandle)}");

    // text searches inside that one store, the same matching as the market search
    public Task<ApiResponse<MarketPage>> GetMarketStoreListings(string storeId, string? kind = null, string sort = MarketSorts.New, int page = 1, string? text = null)
    {
        var query = $"sort={Uri.EscapeDataString(sort)}&page={System.Math.Max(1, page)}";
        if (!string.IsNullOrWhiteSpace(kind))
            query += $"&kind={Uri.EscapeDataString(kind)}";
        if (!string.IsNullOrWhiteSpace(text))
            query += $"&text={Uri.EscapeDataString(text.Trim())}";
        return MarketCall<MarketPage>(HttpMethod.Get, $"{MarketRoot}/stores/{Uri.EscapeDataString(storeId)}/listings?{query}");
    }

    // active stores with at least one live listed listing
    public Task<ApiResponse<MarketStorePage>> SearchMarketStores(MarketStoreSearch search)
    {
        var query = $"sort={Uri.EscapeDataString(search.Sort)}&page={System.Math.Max(1, search.Page)}";
        if (!string.IsNullOrWhiteSpace(search.Text))
            query += $"&text={Uri.EscapeDataString(search.Text.Trim())}";
        return MarketCall<MarketStorePage>(HttpMethod.Get, $"{MarketRoot}/stores?{query}");
    }

    // 404 no_store when the account has none, or its store is suspended
    public Task<ApiResponse<MarketStore>> GetMarketStoreOf(string accountId)
        => MarketCall<MarketStore>(HttpMethod.Get, $"{MarketRoot}/stores/of/{Uri.EscapeDataString(accountId)}");

    // 404 no_store when this account has none yet
    public Task<ApiResponse<MarketStore>> GetMyMarketStore()
        => MarketCall<MarketStore>(HttpMethod.Get, $"{MarketRoot}/stores/mine");

    // makes the store the first time
    public Task<ApiResponse<MarketStore>> SaveMyMarketStore(MarketStoreDraft draft)
        => MarketCall<MarketStore>(HttpMethod.Put, $"{MarketRoot}/stores/mine", draft);

    // CODES, they only count at a buy so nothing uses them while paid items are off

    private static string CodesRoot => $"{MarketRoot}/stores/mine/codes";

    public Task<ApiResponse<List<MarketCode>>> GetMyMarketCodes()
        => MarketCall<List<MarketCode>>(HttpMethod.Get, CodesRoot);

    public Task<ApiResponse<MarketCode>> CreateMarketCode(MarketCodeDraft draft)
        => MarketCall<MarketCode>(HttpMethod.Post, CodesRoot, draft);

    // only set fields are sent
    public Task<ApiResponse<MarketCode>> EditMarketCode(string codeId, MarketCodeDraft draft)
    {
        var body = new Dictionary<string, object?>();
        void Set(string key, object? value)
        {
            if (value != null)
                body[key] = value;
        }
        Set("code", draft.Code);
        Set("percentOff", draft.PercentOff);
        Set("listings", draft.Listings);
        Set("maxUses", draft.MaxUses);
        Set("startsAt", draft.StartsAt);
        Set("endsAt", draft.EndsAt);
        Set("active", draft.Active);
        return MarketCall<MarketCode>(HttpMethod.Patch, $"{CodesRoot}/{Uri.EscapeDataString(codeId)}", body);
    }

    public Task<ApiResponse<JsonElement>> DeleteMarketCode(string codeId)
        => MarketCall<JsonElement>(HttpMethod.Delete, $"{CodesRoot}/{Uri.EscapeDataString(codeId)}");

    public Task<ApiResponse<MarketCodeQuote>> CheckMarketCode(string code, string listingId)
        => MarketCall<MarketCodeQuote>(HttpMethod.Post, $"{MarketRoot}/codes/check", new { code = code.Trim(), listing = listingId });

    // REPORTS

    public Task<ApiResponse<JsonElement>> ReportMarketListing(string listingId, string reason, string text)
        => MarketCall<JsonElement>(HttpMethod.Post, $"{ListingRoute(listingId)}/report", new { reason, text });

    public Task<ApiResponse<JsonElement>> ReportMarketStore(string storeId, string reason, string text)
        => MarketCall<JsonElement>(HttpMethod.Post, $"{MarketRoot}/stores/{Uri.EscapeDataString(storeId)}/report", new { reason, text });
}
