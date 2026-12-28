// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Net;
using System.Text.Json.Serialization;

namespace Lumora.Nexus.Cloud.Cdn;

public class ApiResponse
{
    public bool Success { get; init; }
    public HttpStatusCode Status { get; init; }
    public string? Message { get; init; }
    public string? RawBody { get; init; }
    // the service's refusal code ("quota", "folder", "no-session") when it gave one
    public string? Error { get; init; }
    // retry wait from the refusal, when it gives one
    public int RetryAfterSeconds { get; init; }

    public bool Failed => !Success;

    public static ApiResponse Ok(string? message = null) => new()
    {
        Success = true,
        Status = HttpStatusCode.OK,
        Message = message
    };

    public static ApiResponse Fail(HttpStatusCode status, string? message = null) => new()
    {
        Success = false,
        Status = status,
        Message = message
    };

    public static ApiResponse FromException(Exception ex) => new()
    {
        Success = false,
        Status = HttpStatusCode.InternalServerError,
        Message = ex.Message
    };

    public override string ToString() => Success
        ? $"OK: {Message ?? "Success"}"
        : $"Failed ({Status}): {Message ?? "Unknown error"}";
}

public class ApiResponse<T> : ApiResponse
{
    public T? Data { get; init; }

    public static ApiResponse<T> Ok(T data, string? message = null) => new()
    {
        Success = true,
        Status = HttpStatusCode.OK,
        Data = data,
        Message = message
    };

    public static new ApiResponse<T> Fail(HttpStatusCode status, string? message = null) => new()
    {
        Success = false,
        Status = status,
        Message = message
    };

    public static new ApiResponse<T> FromException(Exception ex) => new()
    {
        Success = false,
        Status = HttpStatusCode.InternalServerError,
        Message = ex.Message
    };

    public ApiResponse<TOut> Map<TOut>(Func<T, TOut> mapper) => Success && Data != null
        ? ApiResponse<TOut>.Ok(mapper(Data), Message)
        : ApiResponse<TOut>.Fail(Status, Message);
}

public record ContentInfo
{
    public required string Hash { get; init; }
    public string? Owner { get; init; }
    public long Size { get; init; }
    public string? ContentType { get; init; }
    public DateTime Uploaded { get; init; }
    public bool Public { get; init; }
    public string? Variant { get; init; }
}

public record TransferProgress
{
    public required string Hash { get; init; }
    public long TotalBytes { get; init; }
    public long TransferredBytes { get; init; }
    public TransferState State { get; init; }

    public double Percentage => TotalBytes > 0 ? (double)TransferredBytes / TotalBytes * 100 : 0;
    public bool IsComplete => State == TransferState.Completed;
}

public enum TransferState
{
    Queued,
    Active,
    Completed,
    Cancelled,
    Error
}

// auth session, API returns token + a per-login session id, user info comes from /api/user/me
public record Session
{
    [JsonPropertyName("token")]
    public string Token { get; init; } = "";

    // per-login session id, the JWT jti. our session public key is published under it so a game host can fetch it and
    // verify our account on join -xlinka
    [JsonPropertyName("sessionId")]
    public string SessionId { get; init; } = "";

    // only when this sign in spent a recovery code
    [JsonPropertyName("recoveryCodesLeft")]
    public int? RecoveryCodesLeft { get; init; }
}

// a user's published session public key (from GET /api/user/{id}/rsa/{sessionId})
public record SessionKeyInfo
{
    [JsonPropertyName("userId")] public string UserId { get; init; } = "";
    [JsonPropertyName("sessionId")] public string SessionId { get; init; } = "";
    [JsonPropertyName("publicKey")] public string PublicKey { get; init; } = ""; // base64 DER SPKI
    [JsonPropertyName("expiresAt")] public DateTime ExpiresAt { get; init; }
    // per host pseudonyms of the joiner's machine, only when the host asked signed in
    [JsonPropertyName("devices")] public List<string>? Devices { get; init; }
    // set only by a service with device checks on
    [JsonPropertyName("machine")] public MachineStanding? Machine { get; init; }
}

// Visibility and MyRole arrive as strings, such as Public and Owner. - xlinka
public record GroupInfo
{
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("name")] public string Name { get; init; } = "";
    // 2 to 6 chars, uppercase, shown on nametags -xlinka
    [JsonPropertyName("tag")] public string Tag { get; init; } = "";
    [JsonPropertyName("description")] public string Description { get; init; } = "";
    [JsonPropertyName("ownerId")] public string OwnerId { get; init; } = "";
    [JsonPropertyName("visibility")] public string Visibility { get; init; } = "Public";
    [JsonPropertyName("mature")] public bool Mature { get; init; }
    [JsonPropertyName("iconHash")] public string? IconHash { get; init; }
    // wide banner, group page header and the plate over a representing members nametag
    [JsonPropertyName("bannerHash")] public string? BannerHash { get; init; }
    // "#RRGGBB", card chip and nametag card fill
    [JsonPropertyName("color")] public string Color { get; init; } = "";
    [JsonPropertyName("storageQuotaBytes")] public long StorageQuotaBytes { get; init; }
    [JsonPropertyName("usedStorageBytes")] public long UsedStorageBytes { get; init; }
    [JsonPropertyName("memberCount")] public int MemberCount { get; init; }
    [JsonPropertyName("createdAt")] public DateTime CreatedAt { get; init; }
    [JsonPropertyName("myRole")] public string? MyRole { get; init; } // caller's role, null if not a member
    // storage state from the owners billing, "Active" | "Grace" | "Locked", or null on list rows -xlinka
    [JsonPropertyName("storageStatus")] public string? StorageStatus { get; init; }
    [JsonPropertyName("storageLockAt")] public DateTime? StorageLockAt { get; init; }
    // caller's own slice of the pool, 0 when not a member
    [JsonPropertyName("myAllocatedBytes")] public long MyAllocatedBytes { get; init; }
    [JsonPropertyName("myUsedBytes")] public long MyUsedBytes { get; init; }
    // join level for a world hosted for the group until the host changes it, "GroupMembers" or "GroupPublic". empty
    // from an older service = members only
    [JsonPropertyName("defaultJoinLevel")] public string DefaultJoinLevel { get; init; } = "";
    // the caller asked to join and nobody has answered yet. group page only, null on list rows and from an older
    // service -xlinka
    [JsonPropertyName("myRequestPending")] public bool? MyRequestPending { get; init; }
    // each permission key -> the lowest role allowed, defaults filled in. group page only, null on list rows and from
    // an older service, which both mean the defaults -xlinka
    [JsonPropertyName("permissions")] public Dictionary<string, string>? Permissions { get; init; }
}

public record GroupStorageInfo
{
    [JsonPropertyName("totalBytes")] public long TotalBytes { get; init; }
    [JsonPropertyName("usedBytes")] public long UsedBytes { get; init; }
    [JsonPropertyName("status")] public string Status { get; init; } = "";
    [JsonPropertyName("lockAt")] public DateTime? LockAt { get; init; }
    [JsonPropertyName("groups")] public List<GroupPoolShare> Groups { get; init; } = new();
}

// one owned group's cut of the pool. PinnedBytes null = even share of what the owner's pins leave. SlicedBytes =
// already handed to members, the floor for any pin
public record GroupPoolShare
{
    [JsonPropertyName("groupId")] public string GroupId { get; init; } = "";
    [JsonPropertyName("name")] public string Name { get; init; } = "";
    [JsonPropertyName("tag")] public string Tag { get; init; } = "";
    [JsonPropertyName("shareBytes")] public long ShareBytes { get; init; }
    [JsonPropertyName("pinnedBytes")] public long? PinnedBytes { get; init; }
    [JsonPropertyName("usedBytes")] public long UsedBytes { get; init; }
    [JsonPropertyName("slicedBytes")] public long SlicedBytes { get; init; }
}

public record GroupAllowanceInfo
{
    // may make groups at all, the limit can still be used up
    [JsonPropertyName("allowed")] public bool Allowed { get; init; }
    [JsonPropertyName("maxGroups")] public int MaxGroups { get; init; }
    // the library group isn't counted
    [JsonPropertyName("owned")] public int Owned { get; init; }
    // cheapest supporter tier allowing more than MaxGroups, null when none does
    [JsonPropertyName("unlockTier")] public string? UnlockTier { get; init; }
}

public record GroupMemberInfo
{
    [JsonPropertyName("userId")] public string UserId { get; init; } = "";
    // on the member list so the page never resolves names one profile at a time -xlinka
    [JsonPropertyName("username")] public string Username { get; init; } = "";
    [JsonPropertyName("role")] public string Role { get; init; } = "Member";
    [JsonPropertyName("joinedAt")] public DateTime JoinedAt { get; init; }
    [JsonPropertyName("allocatedBytes")] public long AllocatedBytes { get; init; }
    [JsonPropertyName("usedBytes")] public long UsedBytes { get; init; }
    [JsonPropertyName("avatarHash")] public string? AvatarHash { get; init; }
    // null from a service that doesn't send pictures with the list
    [JsonPropertyName("animatedPictures")] public bool? AnimatedPictures { get; init; }
}

// a pending join request on a private group, from GET /api/groups/{id}/requests -xlinka
public record GroupJoinRequestInfo
{
    [JsonPropertyName("userId")] public string UserId { get; init; } = "";
    [JsonPropertyName("username")] public string Username { get; init; } = "";
    [JsonPropertyName("requestedAt")] public DateTime RequestedAt { get; init; }
    [JsonPropertyName("avatarHash")] public string? AvatarHash { get; init; }
    [JsonPropertyName("animatedPictures")] public bool? AnimatedPictures { get; init; }
}

public record GroupInviteInfo
{
    [JsonPropertyName("userId")] public string UserId { get; init; } = "";
    [JsonPropertyName("username")] public string Username { get; init; } = "";
    [JsonPropertyName("invitedBy")] public string InvitedBy { get; init; } = "";
    [JsonPropertyName("invitedAt")] public DateTime InvitedAt { get; init; }
    [JsonPropertyName("avatarHash")] public string? AvatarHash { get; init; }
    [JsonPropertyName("animatedPictures")] public bool? AnimatedPictures { get; init; }
}

public record GroupInviteSummary
{
    [JsonPropertyName("mature")] public bool Mature { get; init; }
    [JsonPropertyName("groupId")] public string GroupId { get; init; } = "";
    [JsonPropertyName("name")] public string Name { get; init; } = "";
    [JsonPropertyName("tag")] public string Tag { get; init; } = "";
    [JsonPropertyName("iconHash")] public string? IconHash { get; init; }
    [JsonPropertyName("color")] public string Color { get; init; } = "";
    [JsonPropertyName("invitedBy")] public string InvitedBy { get; init; } = "";
    [JsonPropertyName("invitedAt")] public DateTime InvitedAt { get; init; }
}

public record GroupJoinResult
{
    [JsonPropertyName("joined")] public bool Joined { get; init; }
    [JsonPropertyName("requested")] public bool Requested { get; init; }
}

public record GroupEventInfo
{
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("groupId")] public string GroupId { get; init; } = "";
    [JsonPropertyName("title")] public string Title { get; init; } = "";
    [JsonPropertyName("description")] public string Description { get; init; } = "";
    [JsonPropertyName("worldName")] public string WorldName { get; init; } = "";
    [JsonPropertyName("startsAt")] public DateTime StartsAt { get; init; }
    [JsonPropertyName("endsAt")] public DateTime? EndsAt { get; init; }
    [JsonPropertyName("hostUserId")] public string HostUserId { get; init; } = "";
    [JsonPropertyName("createdAt")] public DateTime CreatedAt { get; init; }
}

public record GroupAnnouncementInfo
{
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("groupId")] public string GroupId { get; init; } = "";
    [JsonPropertyName("text")] public string Text { get; init; } = "";
    [JsonPropertyName("authorId")] public string AuthorId { get; init; } = "";
    [JsonPropertyName("createdAt")] public DateTime CreatedAt { get; init; }
}

public record GroupBanInfo
{
    [JsonPropertyName("userId")] public string UserId { get; init; } = "";
    [JsonPropertyName("username")] public string Username { get; init; } = "";
    [JsonPropertyName("bannedBy")] public string BannedBy { get; init; } = "";
    [JsonPropertyName("bannedAt")] public DateTime BannedAt { get; init; }
    [JsonPropertyName("reason")] public string Reason { get; init; } = "";
}

// null field = leave unchanged, so it cant race another admins edit of an untouched field -xlinka
public record GroupPatch
{
    [JsonPropertyName("mature")] public bool? Mature { get; init; }
    [JsonPropertyName("name")] public string? Name { get; init; }
    [JsonPropertyName("tag")] public string? Tag { get; init; }
    [JsonPropertyName("description")] public string? Description { get; init; }
    [JsonPropertyName("iconHash")] public string? IconHash { get; init; }
    // empty clears the banner
    [JsonPropertyName("bannerHash")] public string? BannerHash { get; init; }
    [JsonPropertyName("color")] public string? Color { get; init; }
    [JsonPropertyName("visibility")] public string? Visibility { get; init; }
    [JsonPropertyName("defaultJoinLevel")] public string? DefaultJoinLevel { get; init; }

    public bool IsEmpty => Name == null && Tag == null && Description == null
        && IconHash == null && BannerHash == null && Color == null && Visibility == null
        && DefaultJoinLevel == null && Mature == null;
}

public record RepresentedGroupInfo
{
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("tag")] public string Tag { get; init; } = "";
    [JsonPropertyName("name")] public string Name { get; init; } = "";
    [JsonPropertyName("color")] public string Color { get; init; } = "";
    [JsonPropertyName("iconHash")] public string? IconHash { get; init; }
    [JsonPropertyName("bannerHash")] public string? BannerHash { get; init; }
    [JsonPropertyName("role")] public string Role { get; init; } = "";
}

// GET /api/user/{id} exposes platform bans, not world bans. - xlinka
public record PublicUserInfo
{
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("username")] public string Username { get; init; } = "";
    [JsonPropertyName("isVerified")] public bool IsVerified { get; init; }
    [JsonPropertyName("bio")] public string Bio { get; init; } = "";
    [JsonPropertyName("status")] public string Status { get; init; } = "";
    [JsonPropertyName("tags")] public List<string> Tags { get; init; } = new(); // all tags = profile badges -xlinka
    [JsonPropertyName("nameplateBadges")] public List<string> NameplateBadges { get; init; } = new(); // subset shown on the nameplate
    // "#RRGGBB". empty from an older service
    [JsonPropertyName("nameColor")] public string NameColor { get; init; } = "";
    [JsonPropertyName("supporterColor")] public string? SupporterColor { get; init; }
    // tier name tag style as the tier file names it ("Animated"), null for a still one
    [JsonPropertyName("supporterStyle")] public string? SupporterStyle { get; init; }
    [JsonPropertyName("isStaff")] public bool IsStaff { get; init; }
    // the older single tester flag, folded into Titles on the card
    [JsonPropertyName("isQa")] public bool IsQa { get; init; }
    // StaffTitles ids, tags on the plate and profile, no power anywhere
    [JsonPropertyName("titles")] public List<string> Titles { get; init; } = new();
    // AccountKinds value. empty from an older service
    [JsonPropertyName("accountKind")] public string AccountKind { get; init; } = AccountKinds.User;
    [JsonPropertyName("isAccountBanned")] public bool IsAccountBanned { get; init; }
    [JsonPropertyName("isPublicBanned")] public bool IsPublicBanned { get; init; }
    [JsonPropertyName("isSpectatorBanned")] public bool IsSpectatorBanned { get; init; }
    [JsonPropertyName("isMuteBanned")] public bool IsMuteBanned { get; init; }
    // null when the user isn't representing a group
    [JsonPropertyName("representedGroup")] public RepresentedGroupInfo? RepresentedGroup { get; init; }
    [JsonPropertyName("animatedPictures")] public bool AnimatedPictures { get; init; }
    [JsonPropertyName("avatarHash")] public string? AvatarHash { get; init; }
    [JsonPropertyName("bannerHash")] public string? BannerHash { get; init; }
    // From Lumora ones first, then the earned ones the account picked. empty from an older service
    [JsonPropertyName("shownBadges")] public List<ProfileBadgeInfo> ShownBadges { get; init; } = new();
    // NameplateEffects id, only ever one the account owns. empty for none or from an older service
    [JsonPropertyName("nameplateEffect")] public string NameplateEffect { get; init; } = "";
}

public record UploadHandle
{
    [JsonPropertyName("uploadId")] public string? UploadId { get; init; }
    [JsonPropertyName("chunkSize")] public int ChunkSize { get; init; }
    [JsonPropertyName("totalChunks")] public int TotalChunks { get; init; }
    [JsonPropertyName("alreadyStored")] public bool AlreadyStored { get; init; }
}

public record MissingContentResponse
{
    [JsonPropertyName("missing")] public List<string> Missing { get; init; } = new();
}

// user profile from /api/user/me
public record UserProfile
{
    [JsonPropertyName("id")]
    public string Id { get; init; } = "";
    [JsonPropertyName("email")]
    public string? Email { get; init; }
    [JsonPropertyName("username")]
    public string Username { get; init; } = "";
    [JsonPropertyName("normalizedUsername")]
    public string? NormalizedUsername { get; init; }
    [JsonPropertyName("registrationDate")]
    public DateTime RegistrationDate { get; init; }
    [JsonPropertyName("isVerified")]
    public bool IsVerified { get; init; }
    [JsonPropertyName("ageVerified")]
    public bool AgeVerified { get; init; }
    // age checks are on and this account has no 18+ flag yet, Verify age shows only then
    [JsonPropertyName("ageCheckAvailable")]
    public bool AgeCheckAvailable { get; init; }
    [JsonPropertyName("isLocked")]
    public bool IsLocked { get; init; }
    [JsonPropertyName("nameColor")]
    public string NameColor { get; init; } = "#FFFFFF";
    [JsonPropertyName("twoFactorEnabled")]
    public bool TwoFactorEnabled { get; init; }
    // on your own profile while two-factor is on
    [JsonPropertyName("recoveryCodesLeft")]
    public int? RecoveryCodesLeft { get; init; }
    // this session signed in with a recovery code and may start a new setup without another
    [JsonPropertyName("mayReplaceWithoutCode")]
    public bool MayReplaceWithoutCode { get; init; }
    [JsonPropertyName("patreonData")]
    public PatreonInfo? PatreonData { get; init; }
    // roles + badges (admin/moderator/staff, supporter, patreon, tier:<name>) -xlinka
    [JsonPropertyName("tags")]
    public List<string> Tags { get; init; } = new();
    [JsonPropertyName("bio")]
    public string Bio { get; init; } = "";
    [JsonPropertyName("status")]
    public string Status { get; init; } = "";
    [JsonPropertyName("joinBlock")]
    public string? JoinBlock { get; init; }
}

public record PatreonInfo
{
    [JsonPropertyName("isActiveSupporter")]
    public bool IsActiveSupporter { get; init; }
    [JsonPropertyName("tierName")]
    public string TierName { get; init; } = "";
    [JsonPropertyName("tierColor")]
    public string? TierColor { get; init; }
    [JsonPropertyName("totalSupportMonths")]
    public int TotalSupportMonths { get; init; }
    // the pledge in cents, what the service weighs a tier by - xlinka
    [JsonPropertyName("lastTierCents")]
    public int LastTierCents { get; init; }
}

public record TwoFactorSetup
{
    public required string Secret { get; init; }
    public required string QrCode { get; init; }
    public required List<string> RecoveryCodes { get; init; }
}

// FolderId null at the top of the inventory
public record InventoryItemInfo
{
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("folderId")] public string? FolderId { get; init; }
    [JsonPropertyName("name")] public string Name { get; init; } = "";
    // "Object", "Avatar" or "World", plus the mode a world was saved in
    [JsonPropertyName("kind")] public string Kind { get; init; } = "";
    [JsonPropertyName("worldMode")] public string? WorldMode { get; init; }
    [JsonPropertyName("fileHash")] public string FileHash { get; init; } = "";
    [JsonPropertyName("fileBytes")] public long FileBytes { get; init; }
    // whole item: saved file plus thumbnail, textures, meshes and sounds, not counting the smaller texture copies
    // made for loading
    [JsonPropertyName("totalBytes")] public long TotalBytes { get; init; }
    [JsonPropertyName("thumbnailHash")] public string? ThumbnailHash { get; init; }
    // +1 on every change to the item
    [JsonPropertyName("version")] public long Version { get; init; }
    [JsonPropertyName("createdAt")] public DateTime CreatedAt { get; init; }
    [JsonPropertyName("updatedAt")] public DateTime UpdatedAt { get; init; }
    // search rows only, null from a folder listing
    [JsonPropertyName("path")] public string? Path { get; init; }
    // saver when it isnt the inventorys owner, a group member or a friend saving into a share
    [JsonPropertyName("savedBy")] public string? SavedBy { get; init; }
    [JsonPropertyName("savedByName")] public string? SavedByName { get; init; }
    [JsonPropertyName("shareCount")] public int ShareCount { get; init; }
    [JsonPropertyName("isPublic")] public bool IsPublic { get; init; }
    [JsonPropertyName("link")] public InventoryLinkInfo? Link { get; init; }
    [JsonPropertyName("deleteRequest")] public InventoryDeleteMark? DeleteRequest { get; init; }
    // lowercase hashes. null or empty when none, and from an older service
    [JsonPropertyName("missingParts")] public List<string>? MissingParts { get; init; }
    // the caller's role in the group does not let them open or spawn it, FileHash comes empty
    [JsonPropertyName("locked")] public bool Locked { get; init; }
    // a Market-folder copy, the listing and version it came from. the service keeps it as it came
    [JsonPropertyName("marketListing")] public string? MarketListing { get; init; }
    [JsonPropertyName("marketVersion")] public int? MarketVersion { get; init; }
    // root marked 18+. false from an older service
    [JsonPropertyName("mature")] public bool Mature { get; init; }
}

public record InventoryDeleteMark
{
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("byName")] public string ByName { get; init; } = "";
    [JsonPropertyName("at")] public DateTime At { get; init; }
}

// group builder's delete request waiting on a moderator. FolderId null at the top
public record InventoryDeleteRequest
{
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    // "folder" or "item"
    [JsonPropertyName("targetKind")] public string TargetKind { get; init; } = "";
    [JsonPropertyName("targetId")] public string TargetId { get; init; } = "";
    [JsonPropertyName("name")] public string Name { get; init; } = "";
    [JsonPropertyName("folderId")] public string? FolderId { get; init; }
    [JsonPropertyName("requestedBy")] public string RequestedBy { get; init; } = "";
    [JsonPropertyName("requestedByName")] public string RequestedByName { get; init; } = "";
    [JsonPropertyName("requestedAt")] public DateTime RequestedAt { get; init; }
}

// "link" kept here, "user" share to this account, "group" share to one of its groups, "library" the games
// Id is the links or shares, never the targets, the librarys row carries the librarys own id
public record InventoryLinkInfo
{
    [JsonPropertyName("via")] public string Via { get; init; } = "";
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("ownerId")] public string OwnerId { get; init; } = "";
    [JsonPropertyName("ownerName")] public string OwnerName { get; init; } = "";
    // "folder" or "item"
    [JsonPropertyName("targetKind")] public string TargetKind { get; init; } = "";
    [JsonPropertyName("targetId")] public string TargetId { get; init; } = "";
    // "read", "write", or "none" once it is unshared or gone
    [JsonPropertyName("access")] public string Access { get; init; } = "";
    // group a group grant came through
    [JsonPropertyName("viaName")] public string? ViaName { get; init; }
    // library row only, this accounts staff role there ("Owner", "Admin", "Builder")
    [JsonPropertyName("role")] public string? Role { get; init; }
    // a kept entry this account took from a share, who shared it - xlinka
    [JsonPropertyName("sharedBy")] public string? SharedBy { get; init; }
    [JsonPropertyName("sharedByName")] public string? SharedByName { get; init; }
}

public record InventoryShareListing
{
    [JsonPropertyName("targetId")] public string TargetId { get; init; } = "";
    [JsonPropertyName("targetKind")] public string TargetKind { get; init; } = "";
    [JsonPropertyName("name")] public string Name { get; init; } = "";
    [JsonPropertyName("canShare")] public bool CanShare { get; init; }
    [JsonPropertyName("grants")] public List<InventoryShareGrant> Grants { get; init; } = new();
    [JsonPropertyName("inherited")] public List<InventoryInheritedGrant> Inherited { get; init; } = new();
}

// "user", "group" or "public" (Id empty), and "read" or "write"
public record InventoryShareGrant
{
    [JsonPropertyName("kind")] public string Kind { get; init; } = "";
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("name")] public string Name { get; init; } = "";
    [JsonPropertyName("access")] public string Access { get; init; } = "";
    [JsonPropertyName("createdAt")] public DateTime CreatedAt { get; init; }
    // a person's "pending", "accepted" or "not-accepted", a decline and a block read the same
    [JsonPropertyName("status")] public string? Status { get; init; }
    // how many of a group's members took it
    [JsonPropertyName("accepted")] public int? Accepted { get; init; }
}

// a share waiting on this account's yes, straight to it or through one of its groups (ViaGroupId)
public record InventoryShareRequest
{
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    // "folder" or "item"
    [JsonPropertyName("targetKind")] public string TargetKind { get; init; } = "";
    [JsonPropertyName("targetId")] public string TargetId { get; init; } = "";
    [JsonPropertyName("name")] public string Name { get; init; } = "";
    [JsonPropertyName("itemKind")] public string? ItemKind { get; init; }
    [JsonPropertyName("worldMode")] public string? WorldMode { get; init; }
    [JsonPropertyName("thumbnailHash")] public string? ThumbnailHash { get; init; }
    // whose it is, a person or a group
    [JsonPropertyName("ownerId")] public string OwnerId { get; init; } = "";
    [JsonPropertyName("ownerName")] public string OwnerName { get; init; } = "";
    [JsonPropertyName("senderId")] public string SenderId { get; init; } = "";
    [JsonPropertyName("senderName")] public string SenderName { get; init; } = "";
    [JsonPropertyName("viaGroupId")] public string? ViaGroupId { get; init; }
    [JsonPropertyName("viaGroupName")] public string? ViaGroupName { get; init; }
    // "read" or "write"
    [JsonPropertyName("access")] public string Access { get; init; } = "";
    [JsonPropertyName("createdAt")] public DateTime CreatedAt { get; init; }
}

public record InventoryShareBlock
{
    [JsonPropertyName("userId")] public string UserId { get; init; } = "";
    [JsonPropertyName("username")] public string Username { get; init; } = "";
    [JsonPropertyName("createdAt")] public DateTime CreatedAt { get; init; }
}

public record InventoryInheritedGrant
{
    [JsonPropertyName("kind")] public string Kind { get; init; } = "";
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("name")] public string Name { get; init; } = "";
    [JsonPropertyName("access")] public string Access { get; init; } = "";
    [JsonPropertyName("fromId")] public string FromId { get; init; } = "";
    [JsonPropertyName("fromName")] public string FromName { get; init; } = "";
}

// no slice means it draws from the main pool (FromPool) and MyLimitBytes is the pools
// Status is the owners billing, "Active", "Grace" (locks at LockAt) or "Locked" (nothing new goes in)
public record GroupInventoryQuota
{
    [JsonPropertyName("groupId")] public string GroupId { get; init; } = "";
    [JsonPropertyName("usedBytes")] public long UsedBytes { get; init; }
    [JsonPropertyName("myUsedBytes")] public long MyUsedBytes { get; init; }
    [JsonPropertyName("myLimitBytes")] public long MyLimitBytes { get; init; }
    [JsonPropertyName("fromPool")] public bool FromPool { get; init; }
    [JsonPropertyName("poolBytes")] public long PoolBytes { get; init; }
    [JsonPropertyName("poolUsedBytes")] public long PoolUsedBytes { get; init; }
    [JsonPropertyName("status")] public string Status { get; init; } = "Active";
    [JsonPropertyName("lockAt")] public DateTime? LockAt { get; init; }

    public bool IsLocked => Status == "Locked";
    public bool InGrace => Status == "Grace";
    public long RoomUsed => FromPool ? PoolUsedBytes : MyUsedBytes;
    public bool HasRoom => MyLimitBytes > RoomUsed;
    // no slice for this member and no pool access, only the owner and admins draw from the pool
    public bool NoStorage => !FromPool && MyLimitBytes <= 0;
}

public record VariantInfo
{
    [JsonPropertyName("variantId")] public string VariantId { get; init; } = "";
    [JsonPropertyName("resultHash")] public string ResultHash { get; init; } = "";
    [JsonPropertyName("size")] public long Size { get; init; }
}

public record AssetManifestEntry
{
    [JsonPropertyName("hash")] public string Hash { get; init; } = "";
    [JsonPropertyName("name")] public string Name { get; init; } = "";
    [JsonPropertyName("extension")] public string Extension { get; init; } = "";
    [JsonPropertyName("type")] public string Type { get; init; } = "other";
    [JsonPropertyName("sizeBytes")] public long SizeBytes { get; init; }
}

// ParentId null at the top. counts are direct children
public record FolderSummary
{
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("parentId")] public string? ParentId { get; init; }
    [JsonPropertyName("name")] public string Name { get; init; } = "";
    [JsonPropertyName("itemCount")] public int ItemCount { get; init; }
    [JsonPropertyName("folderCount")] public int FolderCount { get; init; }
    [JsonPropertyName("createdAt")] public DateTime CreatedAt { get; init; }
    [JsonPropertyName("updatedAt")] public DateTime UpdatedAt { get; init; }
    // search rows only, null from a folder listing
    [JsonPropertyName("path")] public string? Path { get; init; }
    [JsonPropertyName("shareCount")] public int ShareCount { get; init; }
    [JsonPropertyName("isPublic")] public bool IsPublic { get; init; }
    [JsonPropertyName("link")] public InventoryLinkInfo? Link { get; init; }
    [JsonPropertyName("deleteRequest")] public InventoryDeleteMark? DeleteRequest { get; init; }
}

// a folders direct children or search rows. Access is the callers there, "owner", "write" or "read". older services
// send none = the callers own
public record FolderContents
{
    [JsonPropertyName("folders")] public List<FolderSummary> Folders { get; init; } = new();
    [JsonPropertyName("items")] public List<InventoryItemInfo> Items { get; init; } = new();
    [JsonPropertyName("access")] public string Access { get; init; } = "owner";
    [JsonPropertyName("canShare")] public bool CanShare { get; init; }
    // a groups inventory only, false when the callers role asks before deleting. null elsewhere and from an older service
    [JsonPropertyName("canDelete")] public bool? CanDelete { get; init; }
}

// bytes. Used = what its items list plus uploads nothing lists yet (pending)
public record UserQuotaResponse
{
    [JsonPropertyName("userId")] public string UserId { get; init; } = "";
    [JsonPropertyName("usedBytes")] public long UsedBytes { get; init; }
    [JsonPropertyName("pendingBytes")] public long PendingBytes { get; init; }
    [JsonPropertyName("limitBytes")] public long LimitBytes { get; init; }
    // set while saving is blocked, only "email_not_verified" so far
    [JsonPropertyName("saveBlock")] public string? SaveBlock { get; init; }
    // staff-gifted storage on top of the normal allowance (already in LimitBytes) and each live gift. both absent
    // from older services or with no gifts
    [JsonPropertyName("giftedBytes")] public long GiftedBytes { get; init; }
    [JsonPropertyName("gifts")] public List<StorageGiftInfo>? Gifts { get; init; }
}

// Reason is event, bug-bounty, translation or other, end time is optional
public record StorageGiftInfo
{
    [JsonPropertyName("bytes")] public long Bytes { get; init; }
    [JsonPropertyName("category")] public string Category { get; init; } = "";
    [JsonPropertyName("expiresAt")] public DateTime? ExpiresAt { get; init; }
}

// one account-synced setting. Removed (no value) when deleted on some machine so the delete reaches the others
// Changed is Unix ms, newer side wins -xlinka
public record AccountSettingEntry
{
    [JsonPropertyName("key")]
    public string Key { get; init; } = "";
    [JsonPropertyName("value")]
    public string? Value { get; init; }
    [JsonPropertyName("changed")]
    public long Changed { get; init; }
    [JsonPropertyName("removed")]
    public bool Removed { get; init; }
}

// from /api/user/settings
public record AccountSettingsResponse
{
    [JsonPropertyName("entries")]
    public List<AccountSettingEntry> Entries { get; init; } = new();
}

public record OnlineCounts
{
    [JsonPropertyName("total")]
    public int Total { get; init; }
    [JsonPropertyName("windows")]
    public int Windows { get; init; }
    [JsonPropertyName("linux")]
    public int Linux { get; init; }
    [JsonPropertyName("android")]
    public int Android { get; init; }
    [JsonPropertyName("other")]
    public int Other { get; init; }
}
