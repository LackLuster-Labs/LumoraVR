// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Lumora.Nexus.Cloud.Cdn;

// lists are never null

public static class SocialRelations
{
    public const string Self = "Self";
    public const string None = "None";
    public const string Friend = "Friend";
    public const string RequestSent = "RequestSent";
    public const string RequestReceived = "RequestReceived";
    public const string Blocked = "Blocked";
}

public static class StatusModes
{
    public const string Online = "Online";
    public const string Away = "Away";
    public const string Busy = "Busy";
    public const string Invisible = "Invisible";
    public const string Offline = "Offline";
}

public static class LocationPrivacyModes
{
    public const string Friends = "Friends";
    public const string Nobody = "Nobody";
}

public static class AccountKinds
{
    public const string User = "User";
    public const string Headless = "Headless";

    public static bool IsBot(string? kind) => !string.IsNullOrEmpty(kind) && kind != User;
}

public static class SocialLimits
{
    public const int BioMax = 1000;
    public const int StatusTextMax = 64;
    public const int LanguagesMax = 5;
    public const int PronounsMax = 32;
    public const int PronounWordMax = 12;
    public const int NoteMax = 64;
    public const int MessageMax = 2000;
}

public record ProfileInfo : PublicUserInfo
{
    [JsonPropertyName("statusMode")] public string StatusMode { get; init; } = StatusModes.Offline;
    [JsonPropertyName("statusText")] public string StatusText { get; init; } = "";
    [JsonPropertyName("languages")] public List<string> Languages { get; init; } = new();
    [JsonPropertyName("timeZone")] public string TimeZone { get; init; } = "";
    // empty when the account shows none (ProfilePronouns)
    [JsonPropertyName("pronouns")] public string Pronouns { get; init; } = "";
    [JsonPropertyName("isModerator")] public bool IsModerator { get; init; }
    [JsonPropertyName("ageVerified")] public bool AgeVerified { get; init; }
    [JsonPropertyName("supporterTier")] public string? SupporterTier { get; init; }
    [JsonPropertyName("registrationDate")] public DateTime RegistrationDate { get; init; }
    [JsonPropertyName("badges")] public List<BadgeInfo> Badges { get; init; } = new();
    [JsonPropertyName("groups")] public List<ProfileGroupInfo> Groups { get; init; } = new();
    [JsonPropertyName("relation")] public string Relation { get; init; } = SocialRelations.None;
    [JsonPropertyName("requestId")] public string? RequestId { get; init; }
    [JsonPropertyName("pinned")] public bool Pinned { get; init; }
    [JsonPropertyName("note")] public string? Note { get; init; }
    [JsonPropertyName("presence")] public PresenceInfo? Presence { get; init; }
    [JsonPropertyName("locationPrivacy")] public string? LocationPrivacy { get; init; }
    // own profile only, null from anyone else's or an older service
    [JsonPropertyName("nameLook")] public string? NameLook { get; init; }
    [JsonPropertyName("looks")] public List<NameLookInfo>? Looks { get; init; }
    [JsonPropertyName("effects")] public List<NameLookInfo>? Effects { get; init; }
    [JsonPropertyName("earnedBadges")] public List<ProfileBadgeInfo>? EarnedBadges { get; init; }
}

public static class NameLookStates
{
    public const string Free = "free";
    public const string Tier = "tier";
    public const string Owned = "owned";
    public const string Locked = "locked";
}

public record NameLookInfo
{
    [JsonPropertyName("key")] public string Key { get; init; } = "";
    [JsonPropertyName("name")] public string Name { get; init; } = "";
    // "#RRGGBB"
    [JsonPropertyName("color")] public string Color { get; init; } = "";
    [JsonPropertyName("state")] public string State { get; init; } = NameLookStates.Free;
    // the tier that unlocks it, null for the free one
    [JsonPropertyName("tier")] public string? Tier { get; init; }
    [JsonPropertyName("source")] public string? Source { get; init; }
    [JsonPropertyName("note")] public string? Note { get; init; }
}

public static class NameplateEffects
{
    public const string None = "";
    public const string Snowfall = "snowfall";

    public static readonly string[] All = { Snowfall };

    // owned look key for an id, effect.snowfall
    public static string KeyOf(string id) => "effect." + id;

    public static bool IsKnown(string? id) => id != null && Array.IndexOf(All, id) >= 0;
}

public static class ProfileBadgeKinds
{
    // staff, moderator and the like, shown while the role holds and never picked
    public const string Lumora = "lumora";
    public const string Earned = "earned";

    public const string StaffKey = "lumora:staff";
    public const string ModeratorKey = "lumora:moderator";
    public const string QaKey = "lumora:qa";
    // lumora:title:<StaffTitles id>
    public const string TitlePrefix = "lumora:title:";
    public const string TierPrefix = "tier:";
    public const string AwardPrefix = "award:";

    public const int Picked = 3;
}

public record ProfileBadgeInfo
{
    [JsonPropertyName("key")] public string Key { get; init; } = "";
    [JsonPropertyName("kind")] public string Kind { get; init; } = ProfileBadgeKinds.Earned;
    [JsonPropertyName("name")] public string Name { get; init; } = "";
    [JsonPropertyName("description")] public string Description { get; init; } = "";
    [JsonPropertyName("color")] public string Color { get; init; } = "";
    [JsonPropertyName("iconHash")] public string? IconHash { get; init; }
    [JsonPropertyName("since")] public DateTime? Since { get; init; }
    // earned list only, shown on the profile right now
    [JsonPropertyName("shown")] public bool Shown { get; init; }

    public bool IsLumora => Kind == ProfileBadgeKinds.Lumora;
}

public record BadgeInfo
{
    [JsonPropertyName("key")] public string Key { get; init; } = "";
    [JsonPropertyName("name")] public string Name { get; init; } = "";
    [JsonPropertyName("description")] public string Description { get; init; } = "";
    [JsonPropertyName("iconHash")] public string? IconHash { get; init; }
    [JsonPropertyName("color")] public string Color { get; init; } = "";
    [JsonPropertyName("grantedAt")] public DateTime? GrantedAt { get; init; }
}

// GET /api/patreon/supporters row, the list comes top tier first
public record SupporterInfo
{
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("username")] public string Username { get; init; } = "";
    [JsonPropertyName("avatarHash")] public string? AvatarHash { get; init; }
    [JsonPropertyName("tierName")] public string TierName { get; init; } = "";
    // "#RRGGBB" or null
    [JsonPropertyName("tierColor")] public string? TierColor { get; init; }
    // "Animated" or null
    [JsonPropertyName("tierStyle")] public string? TierStyle { get; init; }
    [JsonPropertyName("animatedPictures")] public bool AnimatedPictures { get; init; }
}

public record ProfileGroupInfo
{
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("tag")] public string Tag { get; init; } = "";
    [JsonPropertyName("name")] public string Name { get; init; } = "";
    [JsonPropertyName("color")] public string Color { get; init; } = "";
    [JsonPropertyName("iconHash")] public string? IconHash { get; init; }
    [JsonPropertyName("role")] public string Role { get; init; } = "";
    [JsonPropertyName("represented")] public bool Represented { get; init; }
}

// PUT /api/user/me/profile body. null field is left alone, empty hash clears the picture
public record ProfileUpdate
{
    [JsonPropertyName("bio")] public string? Bio { get; init; }
    [JsonPropertyName("statusText")] public string? StatusText { get; init; }
    [JsonPropertyName("statusMode")] public string? StatusMode { get; init; }
    [JsonPropertyName("languages")] public List<string>? Languages { get; init; }
    [JsonPropertyName("timeZone")] public string? TimeZone { get; init; }
    [JsonPropertyName("pronouns")] public string? Pronouns { get; init; }
    [JsonPropertyName("avatarHash")] public string? AvatarHash { get; init; }
    [JsonPropertyName("bannerHash")] public string? BannerHash { get; init; }
    [JsonPropertyName("locationPrivacy")] public string? LocationPrivacy { get; init; }
    // a colour this account may wear, the service refuses any other
    [JsonPropertyName("nameLook")] public string? NameLook { get; init; }
    // earned badge keys in the order they show, at most three
    [JsonPropertyName("shownBadges")] public List<string>? ShownBadges { get; init; }
    // a NameplateEffects id the account owns, "" takes it off
    [JsonPropertyName("nameplateEffect")] public string? NameplateEffect { get; init; }
}

public record UserSearchResult
{
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("username")] public string Username { get; init; } = "";
    [JsonPropertyName("nameColor")] public string NameColor { get; init; } = "";
    [JsonPropertyName("avatarHash")] public string? AvatarHash { get; init; }
    [JsonPropertyName("accountKind")] public string AccountKind { get; init; } = AccountKinds.User;
    [JsonPropertyName("relation")] public string Relation { get; init; } = SocialRelations.None;
    [JsonPropertyName("animatedPictures")] public bool AnimatedPictures { get; init; }
}

// WorldName and SessionId empty when location hidden or world private (IsPrivate)
public record PresenceInfo
{
    [JsonPropertyName("mode")] public string Mode { get; init; } = StatusModes.Offline;
    [JsonPropertyName("sessionId")] public string? SessionId { get; init; }
    [JsonPropertyName("worldName")] public string? WorldName { get; init; }
    // world id from the directory listing of its session, empty whenever WorldName is
    [JsonPropertyName("worldId")] public string? WorldId { get; init; }
    [JsonPropertyName("joinable")] public bool Joinable { get; init; }
    [JsonPropertyName("joinStatus")] public string? JoinStatus { get; init; }
    // only set next to "restricted", the friends game accepts join asks. an older service never sends it
    [JsonPropertyName("takesAsks")] public bool TakesAsks { get; init; }
    [JsonPropertyName("isPrivate")] public bool IsPrivate { get; init; }
    [JsonPropertyName("platform")] public string? Platform { get; init; }
    [JsonPropertyName("lastSeen")] public DateTime? LastSeen { get; init; }

    [JsonIgnore] public bool IsOnline => Mode != StatusModes.Offline;
}

// PUT /api/presence/me body, sent every minute and on change
// no status mode, the service uses the accounts stored one so a late report from another machine cant restore an old mode
public record PresenceReportBody
{
    [JsonPropertyName("sessionId")] public string? SessionId { get; init; }
    [JsonPropertyName("worldName")] public string? WorldName { get; init; }
    [JsonPropertyName("accessLevel")] public string? AccessLevel { get; init; }
    [JsonPropertyName("joinable")] public bool Joinable { get; init; }
    [JsonPropertyName("platform")] public string? Platform { get; init; }
    // this game shows asks from friends who cant get in here
    [JsonPropertyName("takesAsks")] public bool TakesAsks { get; init; }
}

public record FriendInfo
{
    [JsonPropertyName("userId")] public string UserId { get; init; } = "";
    [JsonPropertyName("username")] public string Username { get; init; } = "";
    [JsonPropertyName("nameColor")] public string NameColor { get; init; } = "";
    [JsonPropertyName("avatarHash")] public string? AvatarHash { get; init; }
    [JsonPropertyName("statusText")] public string StatusText { get; init; } = "";
    [JsonPropertyName("accountKind")] public string AccountKind { get; init; } = AccountKinds.User;
    // mirrors PublicUserInfo.AnimatedPictures for the row's picture
    [JsonPropertyName("animatedPictures")] public bool AnimatedPictures { get; init; }
    [JsonPropertyName("pinned")] public bool Pinned { get; init; }
    [JsonPropertyName("since")] public DateTime Since { get; init; }
    [JsonPropertyName("note")] public string? Note { get; init; }
    [JsonPropertyName("presence")] public PresenceInfo Presence { get; init; } = new();
}

public record FriendRequestInfo
{
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("fromUserId")] public string FromUserId { get; init; } = "";
    [JsonPropertyName("fromUsername")] public string FromUsername { get; init; } = "";
    [JsonPropertyName("toUserId")] public string ToUserId { get; init; } = "";
    [JsonPropertyName("toUsername")] public string ToUsername { get; init; } = "";
    [JsonPropertyName("incoming")] public bool Incoming { get; init; }
    [JsonPropertyName("createdAt")] public DateTime CreatedAt { get; init; }
    // other account's name color, picture and account kind
    [JsonPropertyName("nameColor")] public string NameColor { get; init; } = "";
    [JsonPropertyName("avatarHash")] public string? AvatarHash { get; init; }
    [JsonPropertyName("accountKind")] public string AccountKind { get; init; } = AccountKinds.User;
    [JsonPropertyName("animatedPictures")] public bool AnimatedPictures { get; init; }

    [JsonIgnore] public string OtherId => Incoming ? FromUserId : ToUserId;
    [JsonIgnore] public string OtherName => Incoming ? FromUsername : ToUsername;
}

public record FriendRequestResult
{
    [JsonPropertyName("request")] public FriendRequestInfo? Request { get; init; }
    [JsonPropertyName("friend")] public FriendInfo? Friend { get; init; }
}

public record BlockInfo
{
    [JsonPropertyName("userId")] public string UserId { get; init; } = "";
    [JsonPropertyName("username")] public string Username { get; init; } = "";
    [JsonPropertyName("nameColor")] public string NameColor { get; init; } = "";
    [JsonPropertyName("avatarHash")] public string? AvatarHash { get; init; }
    [JsonPropertyName("createdAt")] public DateTime CreatedAt { get; init; }
}

public record ChatItemInfo
{
    [JsonPropertyName("name")] public string Name { get; init; } = "";
    [JsonPropertyName("kind")] public string Kind { get; init; } = "";
    [JsonPropertyName("fileHash")] public string FileHash { get; init; } = "";
    [JsonPropertyName("thumbnailHash")] public string? ThumbnailHash { get; init; }
    [JsonPropertyName("fileBytes")] public long FileBytes { get; init; }
    // a world's saved mode, keeping it files it under that mode. null for non-worlds
    [JsonPropertyName("worldMode")] public string? WorldMode { get; init; }
}

// snapshot at send. Addresses are the session's own, so the invited account can dial even when unlisted for it
public record ChatInviteInfo
{
    [JsonPropertyName("sessionId")] public string SessionId { get; init; } = "";
    [JsonPropertyName("worldName")] public string WorldName { get; init; } = "";
    [JsonPropertyName("thumbnailHash")] public string? ThumbnailHash { get; init; }
    [JsonPropertyName("hostId")] public string HostId { get; init; } = "";
    [JsonPropertyName("hostName")] public string HostName { get; init; } = "";
    [JsonPropertyName("accessLevel")] public string AccessLevel { get; init; } = "";
    [JsonPropertyName("users")] public int Users { get; init; }
    [JsonPropertyName("maxUsers")] public int MaxUsers { get; init; }
    [JsonPropertyName("addresses")] public List<string> Addresses { get; init; } = new();
}

// ClaimableUntil = item stops being claimable, invite expires
public record ChatMessageInfo
{
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("senderId")] public string SenderId { get; init; } = "";
    [JsonPropertyName("recipientId")] public string RecipientId { get; init; } = "";
    [JsonPropertyName("kind")] public string Kind { get; init; } = "Text";
    [JsonPropertyName("body")] public string Body { get; init; } = "";
    [JsonPropertyName("item")] public ChatItemInfo? Item { get; init; }
    [JsonPropertyName("invite")] public ChatInviteInfo? Invite { get; init; }
    [JsonPropertyName("createdAt")] public DateTime CreatedAt { get; init; }
    [JsonPropertyName("readAt")] public DateTime? ReadAt { get; init; }
    [JsonPropertyName("claimableUntil")] public DateTime? ClaimableUntil { get; init; }

    [JsonIgnore] public bool IsItem => Item != null;
    [JsonIgnore] public bool IsInvite => Invite != null;
}

// POST /api/chats/{userId}/messages body. exactly one of Body (text), Item or Invite
public record SendMessageBody
{
    [JsonPropertyName("body")] public string? Body { get; init; }
    [JsonPropertyName("item")] public ChatItemInfo? Item { get; init; }
    [JsonPropertyName("invite")] public SendInviteBody? Invite { get; init; }
}

// session by id, the service fills in the rest from its directory
// ThumbnailHash is a world preview already in the content store
public record SendInviteBody
{
    [JsonPropertyName("sessionId")] public string SessionId { get; init; } = "";
    [JsonPropertyName("thumbnailHash")] public string? ThumbnailHash { get; init; }
}

public record ChatInviteStateInfo
{
    [JsonPropertyName("messageId")] public string MessageId { get; init; } = "";
    [JsonPropertyName("live")] public bool Live { get; init; }
    [JsonPropertyName("users")] public int Users { get; init; }
    [JsonPropertyName("maxUsers")] public int MaxUsers { get; init; }
}

public record ChatMessageDeletedInfo
{
    [JsonPropertyName("withUserId")] public string WithUserId { get; init; } = "";
    [JsonPropertyName("messageId")] public string MessageId { get; init; } = "";
    [JsonPropertyName("forBoth")] public bool ForBoth { get; init; }
    [JsonPropertyName("wasUnread")] public bool WasUnread { get; init; }
}

// an open ask to be let in where a friend is, the person fields are the other account's
// seconds count from when the service answered, two clocks never have to agree
public record JoinAskInfo
{
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("userId")] public string UserId { get; init; } = "";
    [JsonPropertyName("username")] public string Username { get; init; } = "";
    [JsonPropertyName("nameColor")] public string NameColor { get; init; } = "";
    [JsonPropertyName("avatarHash")] public string? AvatarHash { get; init; }
    [JsonPropertyName("animatedPictures")] public bool AnimatedPictures { get; init; }
    [JsonPropertyName("incoming")] public bool Incoming { get; init; }
    [JsonPropertyName("sessionId")] public string SessionId { get; init; } = "";
    [JsonPropertyName("secondsOld")] public int SecondsOld { get; init; }
    [JsonPropertyName("secondsLeft")] public int SecondsLeft { get; init; }
    // seconds until another ask is accepted when nothing comes of this one
    [JsonPropertyName("againSeconds")] public int AgainSeconds { get; init; }
}

// Invited false is any no, the service never says whose
public record JoinAskClosedInfo
{
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("userId")] public string UserId { get; init; } = "";
    [JsonPropertyName("invited")] public bool Invited { get; init; }
    [JsonPropertyName("againSeconds")] public int AgainSeconds { get; init; }
}

public record ChatSummaryInfo
{
    [JsonPropertyName("userId")] public string UserId { get; init; } = "";
    [JsonPropertyName("username")] public string Username { get; init; } = "";
    [JsonPropertyName("avatarHash")] public string? AvatarHash { get; init; }
    [JsonPropertyName("last")] public ChatMessageInfo? Last { get; init; }
    [JsonPropertyName("unread")] public int Unread { get; init; }
}

public static class SocialHubEvents
{
    public const string FriendRequestReceived = "FriendRequestReceived";   // FriendRequestInfo
    public const string FriendRequestRemoved = "FriendRequestRemoved";     // string requestId
    public const string FriendAdded = "FriendAdded";                       // FriendInfo
    public const string FriendRemoved = "FriendRemoved";                   // string userId
    public const string PresenceChanged = "PresenceChanged";               // string userId, PresenceInfo
    public const string ProfileChanged = "ProfileChanged";                 // string userId
    public const string MessageReceived = "MessageReceived";               // ChatMessageInfo
    public const string MessagesRead = "MessagesRead";                     // string byUserId, DateTime upTo
    public const string ChatRead = "ChatRead";                             // string withUserId, DateTime upTo
    public const string Typing = "Typing";                                 // string fromUserId
    public const string MessageDeleted = "MessageDeleted";                 // ChatMessageDeletedInfo
    public const string JoinAsked = "JoinAsked";                           // JoinAskInfo
    public const string JoinAskClosed = "JoinAskClosed";                   // JoinAskClosedInfo
}

public static class SocialHubMethods
{
    public const string Typing = "Typing";                                 // string withUserId
}
