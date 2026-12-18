// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Social;

// lists get replaced whole, no half-updated reads. events fire on the engine update not a network thread
// calls return ApiResponse, expected refusals dont throw
public interface ISocialService
{
    // signed in and the first lists have arrived
    bool IsReady { get; }
    // the signed-in account, null when signed out
    string? SelfId { get; }

    IReadOnlyList<FriendInfo> Friends { get; }
    IReadOnlyList<FriendRequestInfo> Requests { get; }
    IReadOnlyList<BlockInfo> Blocks { get; }
    int UnreadTotal { get; }

    string? OwnStatusMode => null;
    string? OwnAvatarHash => null;
    bool OwnAnimatedPictures => false;

    FriendInfo? FindFriend(string userId);
    bool IsFriend(string userId);
    bool IsBlocked(string userId);
    int UnreadFrom(string userId);

    // friends, requests, blocks or unread counts changed
    event Action? Changed;
    // userId
    event Action<string>? PresenceChanged;
    // userId = a friend went from offline to Online. away, busy and coming back from either are status changes -xlinka
    event Action<string>? FriendCameOnline { add { } remove { } }
    // userId = profile edited, cached copy is stale
    event Action<string>? ProfileChanged;
    // a host told the room this account's card moved, raises ProfileChanged for it like a push would
    void NoteProfileMoved(string userId) { }
    event Action<FriendRequestInfo>? RequestReceived;
    event Action<ChatMessageInfo>? MessageReceived;
    // userId read this account's messages up to the given time
    event Action<string, DateTime>? MessagesRead;
    // friend typing, a ping every few seconds. no stop event so let it lapse or clear it when the message lands
    event Action<string>? Typing;
    // message removed from a chat, hidden by this account on any machine or retracted by its sender
    // once per message from the feed. unread counts already updated when raised
    event Action<ChatMessageDeletedInfo>? MessageDeleted;

    Task<ApiResponse<ProfileInfo>> GetProfileAsync(string userId);
    Task<ApiResponse<ProfileInfo>> UpdateProfileAsync(ProfileUpdate update);
    // optimistic, reads the new mode straight away and reverts on refusal. rapid presses apply in order, last one stays
    Task<ApiResponse> SetOwnStatusModeAsync(string mode) => Task.FromResult(ApiResponse.Fail(System.Net.HttpStatusCode.NotImplemented));
    Task<ApiResponse<List<UserSearchResult>>> SearchAsync(string query, int skip = 0, int take = 20);
    // empty or null text clears the note
    Task<ApiResponse> SetNoteAsync(string userId, string? text);

    Task<ApiResponse<FriendRequestResult>> SendRequestAsync(string userId);
    Task<ApiResponse<FriendInfo>> AcceptAsync(string requestId);
    Task<ApiResponse> DeclineAsync(string requestId);
    Task<ApiResponse> CancelAsync(string requestId);
    Task<ApiResponse> RemoveFriendAsync(string userId);
    Task<ApiResponse> SetPinnedAsync(string userId, bool pinned);
    Task<ApiResponse> BlockAsync(string userId);
    Task<ApiResponse> UnblockAsync(string userId);

    Task<ApiResponse<List<ChatSummaryInfo>>> GetChatsAsync();
    // newest last, before is a message id to page back from
    Task<ApiResponse<List<ChatMessageInfo>>> GetMessagesAsync(string userId, string? before = null, int take = 50);
    Task<ApiResponse<ChatMessageInfo>> SendTextAsync(string userId, string text);
    Task<ApiResponse<ChatMessageInfo>> SendItemAsync(string userId, ChatItemInfo item);
    // a recording, up to the content store then sent as a voice item (VoiceMessages) -xlinka
    Task<ApiResponse<ChatMessageInfo>> SendVoiceAsync(string userId, byte[] audio, string extension, double seconds)
        => Task.FromResult(ApiResponse<ChatMessageInfo>.Fail(System.Net.HttpStatusCode.NotImplemented, SocialLocale.NoVoice.Resolve()));
    // fetches voice message audio, verified against its hash -xlinka
    Task<ApiResponse<byte[]>> FetchVoiceAsync(string hash)
        => Task.FromResult(ApiResponse<byte[]>.Fail(System.Net.HttpStatusCode.NotImplemented, SocialLocale.NoVoice.Resolve()));
    // service fills world, host and addresses. session host decides entry through SessionInvites before this is sent
    Task<ApiResponse<ChatMessageInfo>> SendInviteAsync(string userId, string sessionId, string? thumbnailHash);
    // one result per id, 20 at most
    Task<ApiResponse<List<ChatInviteStateInfo>>> GetInviteStatesAsync(string userId, IReadOnlyList<string> messageIds);
    Task<ApiResponse> MarkReadAsync(string userId);
    Task<ApiResponse> ClearChatAsync(string userId);
    // forBoth removes an own message from both sides. already gone returns success
    Task<ApiResponse> DeleteMessageAsync(string userId, string messageId, bool forBoth);
    Task<bool> SendTypingAsync(string userId);

    // newest first. check Open, they run out by themselves
    IReadOnlyList<IncomingJoinAsk> JoinAsks => Array.Empty<IncomingJoinAsk>();
    JoinAskPhase JoinAskOf(string friendId, string? sessionId) => JoinAskPhase.None;
    // null once the invite has run out
    ChatMessageInfo? JoinInviteFrom(string friendId, string? sessionId) => null;
    Task<ApiResponse> AskToJoinAsync(string friendId, string sessionId)
        => Task.FromResult(ApiResponse.Fail(System.Net.HttpStatusCode.NotImplemented));
    // invited only once the invite itself is out. first answer counts, the accounts other games drop theirs
    Task<ApiResponse> AnswerJoinAskAsync(IncomingJoinAsk ask, bool invited)
        => Task.FromResult(ApiResponse.Fail(System.Net.HttpStatusCode.NotImplemented));

    // fetch every list again, as after a reconnect
    Task RefreshAsync();
}
