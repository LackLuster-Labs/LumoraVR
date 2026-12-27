// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Lumora.Nexus.Cloud.Cdn;

public static class MarketKinds
{
    public const string Avatar = "avatar";
    public const string Accessory = "accessory";
    public const string Object = "object";
    public const string Shader = "shader";
    public const string Material = "material";
    public const string Tool = "tool";
    public const string Script = "script";
    public const string Audio = "audio";

    public static readonly IReadOnlyList<string> All = new[] { Avatar, Accessory, Object, Shader, Material, Tool, Script, Audio };

    public static bool IsKind(string? kind) => kind is Avatar or Accessory or Object or Shader or Material or Tool or Script or Audio;
}

public static class MarketSorts
{
    public const string New = "new";
    public const string Popular = "popular";
    public const string Updated = "updated";
    public const string Name = "name";
}

// stores go by new, popular (every get of every listing) or name
public static class MarketStoreSorts
{
    public const string New = "new";
    public const string Popular = "popular";
    public const string Name = "name";
}

// a submission to staff. shoppers only ever see what was last approved
public static class MarketReviewStates
{
    public const string Pending = "pending";
    public const string Approved = "approved";
    public const string Rejected = "rejected";
    public const string Withdrawn = "withdrawn";
}

public static class MarketReviewReasons
{
    public const string Rules = "rules";
    public const string Stolen = "stolen";
    public const string MatureUnmarked = "mature_unmarked";
    public const string Broken = "broken";
    public const string Misleading = "misleading";
    public const string Other = "other";
}

public static class MarketVisibility
{
    public const string Listed = "listed";
    public const string Unlisted = "unlisted";
    public const string Private = "private";
}

// locked = sealed to the creator with the listing id, open = no seal at all
public static class MarketLock
{
    public const string Locked = "locked";
    public const string Open = "open";
}

public static class MarketLicenceKinds
{
    public const string Own = "own";
    public const string Trial = "trial";
}

// refusal words in ApiResponse.Error
public static class MarketErrors
{
    public const string PaidOff = "paid_off";
    public const string NoStore = "no_store";
    public const string NotYours = "not_yours";
    public const string NotVerified = "not_verified";
    public const string TrialUsed = "trial_used";
    public const string Removed = "removed";
    public const string HandleTaken = "handle_taken";
    public const string HandleBad = "handle_bad";
    public const string RightsNeeded = "rights_needed";
    public const string BadItem = "bad_item";
    public const string MatureLocked = "mature_locked";
    public const string NotFound = "not_found";
    // that reserved id is a listing already
    public const string Published = "published";
    public const string Owned = "owned";
    public const string TakenDown = "taken_down";
    public const string StoreSuspended = "store_suspended";
    public const string TooMany = "too_many";
    public const string Quota = "quota";
    public const string NotUploaded = "not_uploaded";
    // a withdraw when nothing waits for staff any more
    public const string NotPending = "not_pending";
    // an inventory save over a Market-folder copy, the copy stays as it came
    public const string MarketCopy = "market-copy";
}

public static class MarketLimits
{
    public const int PageSize = 24;
    public const int CheckUsers = 50;
    public const int HandleMin = 3;
    public const int HandleMax = 24;
    public const int AboutMax = 1000;
    public const int TrialDaysMin = 1;
    public const int TrialDaysMax = 14;
    public const int TrialDaysDefault = 7;
    // listing ids are "M-" and 32 lowercase hex, the seal carries the hex alone
    public const string ListingPrefix = "M-";
}

public record MarketStoreRef
{
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("handle")] public string Handle { get; init; } = "";
    [JsonPropertyName("name")] public string Name { get; init; } = "";
    [JsonPropertyName("pictureHash")] public string? PictureHash { get; init; }
}

// a listing as search and store pages show it. Owned and TrialEndsAt are the asking account's
public record MarketCard
{
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("kind")] public string Kind { get; init; } = MarketKinds.Avatar;
    [JsonPropertyName("name")] public string Name { get; init; } = "";
    [JsonPropertyName("store")] public MarketStoreRef Store { get; init; } = new();
    [JsonPropertyName("pictureHash")] public string? PictureHash { get; init; }
    // 6x6 sheet of turntable frames, left to right then down
    [JsonPropertyName("spinHash")] public string? SpinHash { get; init; }
    [JsonPropertyName("spinFrames")] public int SpinFrames { get; init; }
    [JsonPropertyName("price")] public int Price { get; init; }
    [JsonPropertyName("gets")] public long Gets { get; init; }
    [JsonPropertyName("updated")] public DateTime Updated { get; init; }
    [JsonPropertyName("tags")] public List<string> Tags { get; init; } = new();
    [JsonPropertyName("mature")] public bool Mature { get; init; }
    [JsonPropertyName("locked")] public bool Locked { get; init; }
    [JsonPropertyName("partsAllowed")] public bool PartsAllowed { get; init; }
    [JsonPropertyName("owned")] public bool Owned { get; init; }
    [JsonPropertyName("trialEndsAt")] public DateTime? TrialEndsAt { get; init; }
}

public record MarketDetail : MarketCard
{
    [JsonPropertyName("description")] public string Description { get; init; } = "";
    [JsonPropertyName("version")] public int Version { get; init; }
    [JsonPropertyName("versionAt")] public DateTime? VersionAt { get; init; }
    [JsonPropertyName("size")] public long Size { get; init; }
    [JsonPropertyName("trialDays")] public int? TrialDays { get; init; }
    [JsonPropertyName("visibility")] public string Visibility { get; init; } = MarketVisibility.Listed;
    [JsonPropertyName("state")] public string State { get; init; } = "active";
    [JsonPropertyName("canEdit")] public bool CanEdit { get; init; }
    // staff hid it or a takedown holds it. only its owner and staff ever get a hidden one
    [JsonPropertyName("hidden")] public bool Hidden { get; init; }
    // "takedown" for a takedown
    [JsonPropertyName("hiddenReason")] public string? HiddenReason { get; init; }
    // version of the asking account's copy, null when it has none
    [JsonPropertyName("haveVersion")] public int? HaveVersion { get; init; }
    // the newest submission, only ever sent to the listing's owner. the owner is shown what they sent while it waits
    [JsonPropertyName("review")] public MarketReview? Review { get; init; }

    public bool NewerThanMine => HaveVersion is { } have && have < Version;
}

public record MarketReview
{
    [JsonPropertyName("state")] public string State { get; init; } = MarketReviewStates.Pending;
    // reason and note only come with a refusal
    [JsonPropertyName("note")] public string? Note { get; init; }
    [JsonPropertyName("reason")] public string? Reason { get; init; }
    [JsonPropertyName("submittedAt")] public DateTime SubmittedAt { get; init; }
    // staff let a version through before, so shoppers see that one meanwhile
    [JsonPropertyName("live")] public bool Live { get; init; }
}

public record MarketPage
{
    [JsonPropertyName("rows")] public List<MarketCard> Rows { get; init; } = new();
    [JsonPropertyName("total")] public long Total { get; init; }
    [JsonPropertyName("page")] public int Page { get; init; } = 1;
    [JsonPropertyName("pageSize")] public int PageSize { get; init; } = MarketLimits.PageSize;
}

// mature is exclude, include or only, the same words the worlds search takes
public record MarketSearch
{
    public string? Text { get; init; }
    public string? Kind { get; init; }
    public IReadOnlyList<string>? Tags { get; init; }
    // store id or handle
    public string? Store { get; init; }
    public string Sort { get; init; } = MarketSorts.New;
    public int Page { get; init; } = 1;
    public string? Mature { get; init; }
    // the Featured shelf
    public bool? Featured { get; init; }
}

public record MarketStore
{
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("handle")] public string Handle { get; init; } = "";
    [JsonPropertyName("name")] public string Name { get; init; } = "";
    [JsonPropertyName("about")] public string About { get; init; } = "";
    [JsonPropertyName("pictureHash")] public string? PictureHash { get; init; }
    [JsonPropertyName("bannerHash")] public string? BannerHash { get; init; }
    [JsonPropertyName("ownerId")] public string OwnerId { get; init; } = "";
    [JsonPropertyName("created")] public DateTime Created { get; init; }
    // how many listings it shows
    [JsonPropertyName("listed")] public int Listed { get; init; }
    [JsonPropertyName("canEdit")] public bool CanEdit { get; init; }
    // only ever true to its owner and staff, anyone else gets no store
    [JsonPropertyName("suspended")] public bool Suspended { get; init; }
}

// a store as the stores list shows it. only active stores with something live and listed come back
public record MarketStoreCard
{
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("handle")] public string Handle { get; init; } = "";
    [JsonPropertyName("name")] public string Name { get; init; } = "";
    [JsonPropertyName("pictureHash")] public string? PictureHash { get; init; }
    [JsonPropertyName("listed")] public int Listed { get; init; }
    [JsonPropertyName("gets")] public long Gets { get; init; }
    [JsonPropertyName("created")] public DateTime Created { get; init; }
}

public record MarketStorePage
{
    [JsonPropertyName("rows")] public List<MarketStoreCard> Rows { get; init; } = new();
    [JsonPropertyName("total")] public long Total { get; init; }
    [JsonPropertyName("page")] public int Page { get; init; } = 1;
    [JsonPropertyName("pageSize")] public int PageSize { get; init; } = MarketLimits.PageSize;
}

// text matches handles and names
public record MarketStoreSearch
{
    public string? Text { get; init; }
    public string Sort { get; init; } = MarketStoreSorts.Popular;
    public int Page { get; init; } = 1;
}

public record MarketStoreDraft
{
    [JsonPropertyName("handle")] public string Handle { get; init; } = "";
    [JsonPropertyName("name")] public string Name { get; init; } = "";
    [JsonPropertyName("about")] public string About { get; init; } = "";
    [JsonPropertyName("pictureHash")] public string? PictureHash { get; init; }
    [JsonPropertyName("bannerHash")] public string? BannerHash { get; init; }
}

// a draft id the item gets sealed with before the listing exists, held for an hour
public record MarketReservation
{
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("until")] public DateTime Until { get; init; }
}

public record MarketListingDraft
{
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("itemId")] public string ItemId { get; init; } = "";
    [JsonPropertyName("kind")] public string Kind { get; init; } = MarketKinds.Avatar;
    [JsonPropertyName("name")] public string Name { get; init; } = "";
    [JsonPropertyName("description")] public string Description { get; init; } = "";
    [JsonPropertyName("tags")] public List<string> Tags { get; init; } = new();
    [JsonPropertyName("mature")] public bool Mature { get; init; }
    [JsonPropertyName("lock")] public string Lock { get; init; } = MarketLock.Locked;
    [JsonPropertyName("partsAllowed")] public bool PartsAllowed { get; init; }
    [JsonPropertyName("price")] public int Price { get; init; }
    [JsonPropertyName("trialDays")] public int? TrialDays { get; init; }
    [JsonPropertyName("visibility")] public string Visibility { get; init; } = MarketVisibility.Listed;
    [JsonPropertyName("pictureHash")] public string? PictureHash { get; init; }
    [JsonPropertyName("spinHash")] public string? SpinHash { get; init; }
    [JsonPropertyName("spinFrames")] public int SpinFrames { get; init; }
    [JsonPropertyName("rights")] public bool Rights { get; init; }
}

// a new version. lock and partsAllowed come along because the new copy's seal is what holds them
public record MarketVersionDraft
{
    public string ItemId { get; init; } = "";
    public string? Lock { get; init; }
    public bool? PartsAllowed { get; init; }
    public string? PictureHash { get; init; }
    public string? SpinHash { get; init; }
    public int? SpinFrames { get; init; }
}

// only set fields are sent. protection, picture and spin go through a new version, never here
public record MarketListingEdit
{
    public string? Name { get; init; }
    public string? Visibility { get; init; }
    public string? Description { get; init; }
    public IReadOnlyList<string>? Tags { get; init; }
    public bool? Mature { get; init; }
    public int? Price { get; init; }
    // 0 clears the trial
    public int? TrialDays { get; init; }
}

// get and buy both answer with the copy put in the inventory folder Market
public record MarketGot
{
    [JsonPropertyName("kind")] public string Kind { get; init; } = MarketLicenceKinds.Own;
    [JsonPropertyName("itemId")] public string ItemId { get; init; } = "";
    [JsonPropertyName("version")] public int Version { get; init; }
}

public record MarketTrialGrant
{
    [JsonPropertyName("kind")] public string Kind { get; init; } = MarketLicenceKinds.Trial;
    [JsonPropertyName("endsAt")] public DateTime EndsAt { get; init; }
    [JsonPropertyName("itemHash")] public string ItemHash { get; init; } = "";
    [JsonPropertyName("version")] public int Version { get; init; }
}

public record MarketItemRecord
{
    [JsonPropertyName("itemHash")] public string ItemHash { get; init; } = "";
    [JsonPropertyName("version")] public int Version { get; init; }
}

public record MarketLicenceInfo
{
    [JsonPropertyName("listing")] public string Listing { get; init; } = "";
    [JsonPropertyName("kind")] public string Kind { get; init; } = MarketLicenceKinds.Own;
    [JsonPropertyName("version")] public int Version { get; init; }
    [JsonPropertyName("gotAt")] public DateTime GotAt { get; init; }
    [JsonPropertyName("endsAt")] public DateTime? EndsAt { get; init; }
}

// accounts not named in Holders hold nothing
public record MarketLicenceCheck
{
    [JsonPropertyName("listing")] public string Listing { get; init; } = "";
    [JsonPropertyName("holders")] public Dictionary<string, string> Holders { get; init; } = new();
    [JsonPropertyName("endsAt")] public Dictionary<string, DateTime> EndsAt { get; init; } = new();
}

public record MarketCode
{
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("code")] public string Code { get; init; } = "";
    [JsonPropertyName("percentOff")] public int PercentOff { get; init; }
    // null = every listing of the store
    [JsonPropertyName("listings")] public List<string>? Listings { get; init; }
    [JsonPropertyName("maxUses")] public int? MaxUses { get; init; }
    [JsonPropertyName("uses")] public int Uses { get; init; }
    [JsonPropertyName("startsAt")] public DateTime? StartsAt { get; init; }
    [JsonPropertyName("endsAt")] public DateTime? EndsAt { get; init; }
    [JsonPropertyName("active")] public bool Active { get; init; } = true;
}

public record MarketCodeDraft
{
    [JsonPropertyName("code")] public string? Code { get; init; }
    [JsonPropertyName("percentOff")] public int? PercentOff { get; init; }
    [JsonPropertyName("listings")] public List<string>? Listings { get; init; }
    [JsonPropertyName("maxUses")] public int? MaxUses { get; init; }
    [JsonPropertyName("startsAt")] public DateTime? StartsAt { get; init; }
    [JsonPropertyName("endsAt")] public DateTime? EndsAt { get; init; }
    [JsonPropertyName("active")] public bool? Active { get; init; }
}

public record MarketCodeQuote
{
    [JsonPropertyName("ok")] public bool Ok { get; init; }
    [JsonPropertyName("price")] public int Price { get; init; }
    [JsonPropertyName("finalPrice")] public int FinalPrice { get; init; }
    [JsonPropertyName("reason")] public string? Reason { get; init; }
}

// api service, accounts side
public record WalletInfo
{
    [JsonPropertyName("balance")] public long Balance { get; init; }
}

public static class WalletKinds
{
    public const string Grant = "grant";
    public const string Spend = "spend";
    public const string Refund = "refund";
    public const string Purchase = "purchase";
    public const string Payout = "payout";
}

public record WalletEntry
{
    [JsonPropertyName("at")] public DateTime At { get; init; }
    [JsonPropertyName("amount")] public long Amount { get; init; }
    [JsonPropertyName("balanceAfter")] public long BalanceAfter { get; init; }
    [JsonPropertyName("kind")] public string Kind { get; init; } = WalletKinds.Grant;
    [JsonPropertyName("note")] public string? Note { get; init; }
}

public record WalletHistory
{
    [JsonPropertyName("rows")] public List<WalletEntry> Rows { get; init; } = new();
    [JsonPropertyName("total")] public long Total { get; init; }
}
