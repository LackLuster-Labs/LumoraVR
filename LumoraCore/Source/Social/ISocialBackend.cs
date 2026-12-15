// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Social;

// events may arrive on any thread - xlinka
public interface ISocialBackend
{
    // null until known. read it after subscribing to SignedIn so a sign in that finished earlier isn't missed
    string? AccountId { get; }

    event Action<string>? SignedIn;
    event Action? SignedOut;

    // feed connected, first time or after a drop. nothing pushed while down gets replayed
    event Action? FeedConnected;

    event Action<FriendRequestInfo>? FriendRequestReceived;
    event Action<string>? FriendRequestRemoved;
    event Action<FriendInfo>? FriendAdded;
    event Action<string>? FriendRemoved;
    event Action<string, PresenceInfo>? PresenceChanged;
    event Action<string>? ProfileChanged;
    event Action<ChatMessageInfo>? MessageReceived;
    event Action<string, DateTime>? MessagesRead;
    event Action<string, DateTime>? ChatRead;
    // fromUserId is typing to this account
    event Action<string>? Typing;
    event Action<ChatMessageDeletedInfo>? MessageDeleted;
    event Action<JoinAskInfo>? JoinAsked { add { } remove { } }
    event Action<JoinAskClosedInfo>? JoinAskClosed { add { } remove { } }

    Task<ApiResponse<ProfileInfo>> GetProfileAsync(string userId);
    Task<ApiResponse<ProfileInfo>> UpdateProfileAsync(ProfileUpdate update);
    Task<ApiResponse<List<UserSearchResult>>> SearchAsync(string query, int skip, int take);
    Task<ApiResponse> SetNoteAsync(string userId, string? text);

    Task<ApiResponse<List<FriendInfo>>> GetFriendsAsync();
    Task<ApiResponse<List<FriendRequestInfo>>> GetRequestsAsync();
    Task<ApiResponse<FriendRequestResult>> SendRequestAsync(string userId);
    Task<ApiResponse<FriendInfo>> AcceptAsync(string requestId);
    Task<ApiResponse> DeclineAsync(string requestId);
    Task<ApiResponse> CancelAsync(string requestId);
    Task<ApiResponse> RemoveFriendAsync(string userId);
    Task<ApiResponse> SetPinnedAsync(string userId, bool pinned);

    Task<ApiResponse<List<BlockInfo>>> GetBlocksAsync();
    Task<ApiResponse> BlockAsync(string userId);
    Task<ApiResponse> UnblockAsync(string userId);

    Task<ApiResponse> ReportPresenceAsync(PresenceReportBody report);

    Task<ApiResponse<List<ChatSummaryInfo>>> GetChatsAsync();
    Task<ApiResponse<List<ChatMessageInfo>>> GetMessagesAsync(string userId, string? before, int take);
    Task<ApiResponse<ChatMessageInfo>> SendMessageAsync(string userId, SendMessageBody message);
    Task<ApiResponse> MarkReadAsync(string userId);
    Task<ApiResponse> ClearChatAsync(string userId);
    Task<ApiResponse> DeleteMessageAsync(string userId, string messageId, bool forBoth);
    Task<ApiResponse<List<ChatInviteStateInfo>>> GetInviteStatesAsync(string userId, IReadOnlyList<string> messageIds);

    Task<ApiResponse<List<JoinAskInfo>>> GetJoinAsksAsync()
        => Task.FromResult(ApiResponse<List<JoinAskInfo>>.Fail(System.Net.HttpStatusCode.NotImplemented));
    Task<ApiResponse<JoinAskInfo>> AskToJoinAsync(string friendId)
        => Task.FromResult(ApiResponse<JoinAskInfo>.Fail(System.Net.HttpStatusCode.NotImplemented));
    Task<ApiResponse> AnswerJoinAskAsync(string askerId, string askId, bool invited)
        => Task.FromResult(ApiResponse.Fail(System.Net.HttpStatusCode.NotImplemented));

    // over the live feed, false when it couldnt go
    Task<bool> SendTypingAsync(string userId);

    // uploads to the content store, returns the hash. voice message audio goes up this way -xlinka
    Task<ApiResponse<string>> UploadContentAsync(byte[] data, string extension, string? contentType)
        => Task.FromResult(ApiResponse<string>.Fail(System.Net.HttpStatusCode.NotImplemented, SocialLocale.NoContentStore.Resolve()));

    Task<ApiResponse<byte[]>> FetchContentAsync(string hash)
        => Task.FromResult(ApiResponse<byte[]>.Fail(System.Net.HttpStatusCode.NotImplemented, SocialLocale.NoContentStore.Resolve()));
}
