// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Nexus.Cloud.Cdn;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Social;

// refetch on reconnect because the feed has no replay; apply all changes idempotently, including local call results
// replace whole lists on the update thread so other threads can read snapshots
// reapply feed events received after each fetch started - xlinka
public sealed class SocialService : ISocialService, IDisposable
{
    private static readonly TimeSpan[] RetryLadder =
    {
        TimeSpan.FromSeconds(5),
        TimeSpan.FromSeconds(15),
        TimeSpan.FromSeconds(60),
        TimeSpan.FromMinutes(5),
    };
    private static readonly TimeSpan ProfileRefreshDelay = TimeSpan.FromSeconds(2);
    private const int MessagesRemembered = 256;

    // a friend back inside this long after going offline only dropped off for a moment, their feed reconnected or the
    // service restarted, so no new online notice. the service clears them the instant their last feed link drops and
    // tells everyone again on the reconnect - xlinka
    internal static TimeSpan OnlineAgainGrace = TimeSpan.FromMinutes(3);

    private sealed record FriendList(IReadOnlyList<FriendInfo> List, IReadOnlyDictionary<string, FriendInfo> ById);
    private sealed record BlockList(IReadOnlyList<BlockInfo> List, IReadOnlySet<string> Ids);
    private sealed record UnreadCounts(IReadOnlyDictionary<string, int> ByUser, int Total);

    private static readonly FriendList NoFriends = new(Array.Empty<FriendInfo>(), new Dictionary<string, FriendInfo>());
    private static readonly BlockList NoBlocks = new(Array.Empty<BlockInfo>(), new HashSet<string>());
    private static readonly UnreadCounts NoUnread = new(new Dictionary<string, int>(), 0);

    private readonly ISocialBackend _backend;
    private readonly Action<Action> _post;
    private readonly PresenceReporter? _presence;

    private volatile FriendList _friends = NoFriends;
    private volatile IReadOnlyList<FriendRequestInfo> _requests = Array.Empty<FriendRequestInfo>();
    private volatile BlockList _blocks = NoBlocks;
    private volatile UnreadCounts _unread = NoUnread;
    private volatile string? _selfId;
    private volatile bool _ready;
    private volatile string? _ownMode;
    private volatile string? _ownAvatar;
    private volatile bool _ownAnimated;

    // update thread only. the mode the service holds, for a refused press to revert to
    // and a count of local sets, so a profile read that started before a press doesn't clobber it
    private string? _ownModeHeld;
    private int _ownModeSets;

    // bumped on each sign in and out, on the update. cloud replies for an older account get dropped
    private int _account;

    // update-only state
    private readonly JoinAskLedger _asks = new();
    // an older service without join asks, stays set until the next sign in
    private volatile bool _noAsks;

    // update thread only. when each friend was last seen going from online to offline, Environment.TickCount64
    private readonly Dictionary<string, long> _wentOffline = new(StringComparer.Ordinal);

    private readonly HashSet<string> _seenMessages = new(StringComparer.Ordinal);
    private readonly Queue<string> _seenOrder = new();
    private readonly HashSet<string> _goneMessages = new(StringComparer.Ordinal);
    private readonly Queue<string> _goneOrder = new();
    private List<Action<bool>>? _journal;
    private bool _recountAfterReplay;

    private readonly SemaphoreSlim _refreshGate = new(1, 1);
    private readonly SemaphoreSlim _modeGate = new(1, 1);
    private int _refreshWanted;
    private int _retryStep;
    private int _profileRefreshQueued;
    private bool _disposed;

    // post runs an action on the engine update. where builds this machine's presence report, null = no reporting
    public SocialService(ISocialBackend backend, Action<Action> post, Func<PresenceReportBody>? where = null)
    {
        _backend = backend;
        _post = post;
        if (where != null)
            _presence = new PresenceReporter(backend, where, post);

        backend.SignedIn += OnSignedIn;
        backend.SignedOut += OnSignedOut;
        backend.FeedConnected += OnFeedConnected;
        backend.FriendRequestReceived += OnFriendRequestReceived;
        backend.FriendRequestRemoved += OnFriendRequestRemoved;
        backend.FriendAdded += OnFriendAdded;
        backend.FriendRemoved += OnFriendRemoved;
        backend.PresenceChanged += OnPresenceChanged;
        backend.ProfileChanged += OnProfileChanged;
        backend.MessageReceived += OnMessageReceived;
        backend.MessagesRead += OnMessagesRead;
        backend.ChatRead += OnChatRead;
        backend.Typing += OnTyping;
        backend.MessageDeleted += OnMessageDeleted;
        backend.JoinAsked += OnJoinAsked;
        backend.JoinAskClosed += OnJoinAskClosed;

        if (backend.AccountId is { } signedIn)
            OnSignedIn(signedIn);
    }

    public bool IsReady => _ready;
    public string? SelfId => _selfId;

    public IReadOnlyList<FriendInfo> Friends => _friends.List;
    public IReadOnlyList<FriendRequestInfo> Requests => _requests;
    public IReadOnlyList<BlockInfo> Blocks => _blocks.List;
    public int UnreadTotal => _unread.Total;

    public string? OwnStatusMode => _ownMode;
    public string? OwnAvatarHash => _ownAvatar;
    public bool OwnAnimatedPictures => _ownAnimated;

    public PresenceReportBody? LastPresenceReport => _presence?.LastSent;

    public FriendInfo? FindFriend(string userId)
        => userId != null && _friends.ById.TryGetValue(userId, out var friend) ? friend : null;

    public bool IsFriend(string userId) => userId != null && _friends.ById.ContainsKey(userId);

    public bool IsBlocked(string userId) => userId != null && _blocks.Ids.Contains(userId);

    public int UnreadFrom(string userId)
        => userId != null && _unread.ByUser.TryGetValue(userId, out int count) ? count : 0;

    public event Action? Changed;
    public event Action<string>? PresenceChanged;
    public event Action<string>? FriendCameOnline;
    public event Action<string>? ProfileChanged;
    public event Action<FriendRequestInfo>? RequestReceived;
    // once per message, including ones this account sent from here or another game
    public event Action<ChatMessageInfo>? MessageReceived;
    public event Action<string, DateTime>? MessagesRead;
    public event Action<string>? Typing;
    public event Action<ChatMessageDeletedInfo>? MessageDeleted;

    public void ReportPresenceSoon() => _presence?.Poke();

    // SIGNING IN AND OUT

    private void OnSignedIn(string accountId) => _post(() =>
    {
        if (_disposed)
            return;
        if (string.Equals(_selfId, accountId, StringComparison.Ordinal))
        {
            _ = RefreshAsync();
            return;
        }
        Interlocked.Increment(ref _account);
        Clear();
        _selfId = accountId;
        _retryStep = 0;
        Raise(Changed);
        // restart presence so a new account right after this one doesn't carry the last one's reports
        _presence?.Stop();
        _presence?.Start();
        _ = LoadOwnProfileAsync(Volatile.Read(ref _account), accountId);
        _ = RefreshAsync();
    });

    private void OnSignedOut() => _post(() =>
    {
        Interlocked.Increment(ref _account);
        _presence?.Stop();
        bool had = _selfId != null;
        Clear();
        _selfId = null;
        if (had)
            Raise(Changed);
    });

    private void Clear()
    {
        _friends = NoFriends;
        _requests = Array.Empty<FriendRequestInfo>();
        _blocks = NoBlocks;
        _unread = NoUnread;
        _ready = false;
        _ownMode = null;
        _ownModeHeld = null;
        _ownAvatar = null;
        _ownAnimated = false;
        _journal = null;
        _recountAfterReplay = false;
        _asks.Clear();
        _noAsks = false;
        _wentOffline.Clear();
        _seenMessages.Clear();
        _seenOrder.Clear();
        _goneMessages.Clear();
        _goneOrder.Clear();
    }

    private async Task LoadOwnProfileAsync(int account, string accountId)
    {
        int sets = Volatile.Read(ref _ownModeSets);
        var profile = await Call(() => _backend.GetProfileAsync(accountId)).ConfigureAwait(false);
        if (profile.Failed || profile.Data == null)
            return;
        await OnUpdate(() =>
        {
            if (account != _account)
                return;
            KeepOwnPicture(profile.Data);
            if (sets == Volatile.Read(ref _ownModeSets))
                _ownMode = _ownModeHeld = Settable(profile.Data.StatusMode);
        }).ConfigureAwait(false);
    }

    private void KeepOwnPicture(ProfileInfo profile)
    {
        _ownAvatar = string.IsNullOrEmpty(profile.AvatarHash) ? null : profile.AvatarHash;
        _ownAnimated = profile.AnimatedPictures;
    }

    private static string? Settable(string? mode) => mode switch
    {
        StatusModes.Online or StatusModes.Away or StatusModes.Busy or StatusModes.Invisible => mode,
        _ => null,
    };

    // FETCHING

    private void OnFeedConnected()
    {
        _presence?.Resend();
        // the first read of the profile did not get through
        if (_ownMode == null && _selfId is { } self)
            _ = LoadOwnProfileAsync(Volatile.Read(ref _account), self);
        _ = RefreshAsync();
    }

    public async Task RefreshAsync()
    {
        Interlocked.Increment(ref _refreshWanted);
        await _refreshGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (Interlocked.Exchange(ref _refreshWanted, 0) == 0)
                return;
            await FetchAllAsync().ConfigureAwait(false);
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    private async Task FetchAllAsync()
    {
        int account = Volatile.Read(ref _account);
        if (_selfId == null || _disposed)
            return;

        // journal opens on the update before any request, so it captures feed events the responses may miss
        await OnUpdate(() =>
        {
            if (account == _account)
                _journal = new List<Action<bool>>();
        }).ConfigureAwait(false);

        var friends = Call(_backend.GetFriendsAsync);
        var requests = Call(_backend.GetRequestsAsync);
        var blocks = Call(_backend.GetBlocksAsync);
        var chats = Call(_backend.GetChatsAsync);
        var asks = _noAsks ? Task.FromResult(ApiResponse<List<JoinAskInfo>>.Fail(HttpStatusCode.NotImplemented)) : Call(_backend.GetJoinAsksAsync);
        await Task.WhenAll(friends, requests, blocks, chats, asks).ConfigureAwait(false);

        bool complete = friends.Result.Success && requests.Result.Success && blocks.Result.Success;
        await OnUpdate(() =>
        {
            if (account != _account)
                return;
            var journal = _journal;
            _journal = null;

            if (friends.Result.Success)
                SetFriends(new List<FriendInfo>(friends.Result.Data ?? new List<FriendInfo>()));
            if (requests.Result.Success)
                SetRequests(new List<FriendRequestInfo>(requests.Result.Data ?? new List<FriendRequestInfo>()));
            if (blocks.Result.Success)
                SetBlocks(new List<BlockInfo>(blocks.Result.Data ?? new List<BlockInfo>()));
            if (asks.Result.Success)
                _asks.Replace(asks.Result.Data ?? new List<JoinAskInfo>());
            else if (asks.Result.Status is not (HttpStatusCode.ServiceUnavailable or HttpStatusCode.RequestTimeout
                or HttpStatusCode.Unauthorized or HttpStatusCode.TooManyRequests))
                _noAsks = true;

            Dictionary<string, DateTime>? lastSeen = null;
            if (chats.Result.Success)
            {
                lastSeen = new Dictionary<string, DateTime>(StringComparer.Ordinal);
                var unread = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (var chat in chats.Result.Data ?? new List<ChatSummaryInfo>())
                {
                    if (string.IsNullOrEmpty(chat.UserId))
                        continue;
                    if (chat.Unread > 0)
                        unread[chat.UserId] = chat.Unread;
                    if (chat.Last != null)
                        lastSeen[chat.UserId] = chat.Last.CreatedAt;
                }
                SetUnread(unread);
            }

            if (journal != null && journal.Count > 0)
            {
                _replayLast = lastSeen;
                try
                {
                    foreach (var apply in journal)
                        apply(false);
                }
                finally
                {
                    _replayLast = null;
                }
                if (_recountAfterReplay)
                {
                    _recountAfterReplay = false;
                    _ = GetChatsAsync();
                }
            }

            if (complete)
                _ready = true;
            Raise(Changed);
        }).ConfigureAwait(false);

        if (account != Volatile.Read(ref _account))
            return;
        if (complete)
        {
            _retryStep = 0;
            return;
        }

        var failed = !friends.Result.Success ? friends.Result : !requests.Result.Success ? (ApiResponse)requests.Result : blocks.Result;
        var wait = RetryLadder[System.Math.Min(_retryStep++, RetryLadder.Length - 1)];
        LumoraLogger.Warn($"Social: could not fetch the friends lists ({failed.Message ?? failed.Status.ToString()}), trying again in {wait.TotalSeconds:0}s");
        _ = Task.Delay(wait).ContinueWith(_ =>
        {
            if (account == Volatile.Read(ref _account) && !_disposed)
                _ = RefreshAsync();
        }, TaskScheduler.Default);
    }

    // newest message per chat from the fetch, set while the journal replays. anything at or before it the service
    // already counted
    private Dictionary<string, DateTime>? _replayLast;

    private void SetFriends(List<FriendInfo> list)
    {
        list.Sort(FriendOrder);
        var before = _friends.ById;
        long now = Environment.TickCount64;
        var byId = new Dictionary<string, FriendInfo>(StringComparer.Ordinal);
        foreach (var friend in list)
        {
            byId[friend.UserId] = friend;
            // fetch, feed or replay alike, any read that drops an online friend to offline counts
            if (!Online(friend) && before.TryGetValue(friend.UserId, out var was) && Online(was))
                _wentOffline[friend.UserId] = now;
        }
        _friends = new FriendList(list.AsReadOnly(), byId);
    }

    private bool JustDroppedOff(string userId)
        => _wentOffline.TryGetValue(userId, out long at) && Environment.TickCount64 - at < (long)OnlineAgainGrace.TotalMilliseconds;

    private void SetRequests(List<FriendRequestInfo> list)
    {
        list.Sort((a, b) => b.CreatedAt.CompareTo(a.CreatedAt));
        _requests = list.AsReadOnly();
    }

    private void SetBlocks(List<BlockInfo> list)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var block in list)
            ids.Add(block.UserId);
        _blocks = new BlockList(list.AsReadOnly(), ids);
    }

    private void SetUnread(Dictionary<string, int> byUser)
    {
        int total = 0;
        foreach (var count in byUser.Values)
            total += count;
        _unread = new UnreadCounts(byUser, total);
    }

    private static int FriendOrder(FriendInfo a, FriendInfo b)
    {
        int order = b.Pinned.CompareTo(a.Pinned);
        if (order != 0)
            return order;
        order = Online(b).CompareTo(Online(a));
        if (order != 0)
            return order;
        order = string.Compare(a.Username, b.Username, StringComparison.OrdinalIgnoreCase);
        return order != 0 ? order : string.CompareOrdinal(a.UserId, b.UserId);
    }

    private static bool Online(FriendInfo friend) => friend.Presence?.IsOnline ?? false;

    // THE FEED

    // applied on the update with events. while a fetch is out it's also journalled, then replayed silently over the fetch result
    private void Feed(Action<bool> apply) => _post(() =>
    {
        if (_selfId == null || _disposed)
            return;
        _journal?.Add(apply);
        apply(true);
    });

    private void OnFriendRequestReceived(FriendRequestInfo request) => Feed(live => AddRequest(request, live));
    private void OnFriendRequestRemoved(string requestId) => Feed(live => RemoveRequest(requestId, live));
    private void OnFriendAdded(FriendInfo friend) => Feed(live => AddFriend(friend, live));
    private void OnFriendRemoved(string userId) => Feed(live => RemoveFriend(userId, live));
    private void OnPresenceChanged(string userId, PresenceInfo presence) => Feed(live => SetPresence(userId, presence, live));
    private void OnMessageReceived(ChatMessageInfo message) => Feed(live => TakeMessage(message, live));
    private void OnMessageDeleted(ChatMessageDeletedInfo deleted) => Feed(live => DropMessage(deleted, live));

    private void OnJoinAsked(JoinAskInfo ask) => Feed(live =>
    {
        // friends only, so a blocked one never shows even if the service lets it through
        if (ask == null || !ask.Incoming || !IsFriend(ask.UserId) || IsBlocked(ask.UserId))
            return;
        if (_asks.TakeIncoming(ask) && live)
            Raise(Changed);
    });

    private void OnJoinAskClosed(JoinAskClosedInfo closed) => Feed(live =>
    {
        if (_asks.Closed(closed) && live)
        {
            Raise(Changed);
            ChangedAgainIn(TimeSpan.FromSeconds(closed.AgainSeconds));
        }
    });

    // an asks phase changes with the clock alone and nothing else would redraw it, so Changed gets raised again when its due
    private void ChangedAgainIn(TimeSpan wait)
    {
        int account = Volatile.Read(ref _account);
        _ = Task.Delay(wait + TimeSpan.FromMilliseconds(200)).ContinueWith(_ => _post(() =>
        {
            if (account == _account && !_disposed)
                Raise(Changed);
        }), TaskScheduler.Default);
    }

    private void OnMessagesRead(string byUserId, DateTime upTo) => _post(() =>
    {
        if (_selfId == null || _disposed || string.IsNullOrEmpty(byUserId) || MessagesRead == null)
            return;
        foreach (var listener in MessagesRead.GetInvocationList())
        {
            try { ((Action<string, DateTime>)listener)(byUserId, upTo); }
            catch (Exception ex) { LumoraLogger.Error($"Social: a listener failed: {ex}"); }
        }
    });

    // not journalled, a typing ping is only good for a few seconds and the next one replaces a lost one
    // friends only, so a blocked user never shows even if the service lets it through
    private void OnTyping(string fromUserId) => _post(() =>
    {
        if (_selfId == null || _disposed || string.IsNullOrEmpty(fromUserId) || !IsFriend(fromUserId) || IsBlocked(fromUserId))
            return;
        Raise(Typing, fromUserId);
    });

    private void OnChatRead(string withUserId, DateTime upTo) => Feed(live =>
    {
        if (string.IsNullOrEmpty(withUserId) || UnreadFrom(withUserId) == 0)
            return;
        // replayed over a fetch that already counted something newer than the read, the fetch is right
        if (!live && _replayLast != null && _replayLast.TryGetValue(withUserId, out var newest) && newest > upTo)
            return;
        Count(withUserId, 0);
        if (live)
            Raise(Changed);
    });

    // no friend list refetch, a friend gets the services own push for the same change
    public void NoteProfileMoved(string userId) => _post(() =>
    {
        if (_selfId == null || _disposed || string.IsNullOrEmpty(userId) || userId == _selfId)
            return;
        Raise(ProfileChanged, userId);
    });

    private void OnProfileChanged(string userId) => _post(() =>
    {
        if (_selfId == null || _disposed || string.IsNullOrEmpty(userId))
            return;
        Raise(ProfileChanged, userId);
        // friend rows carry status text and picture so refetch the list, concurrent edits coalesce into one fetch
        if (IsFriend(userId) && Interlocked.Exchange(ref _profileRefreshQueued, 1) == 0)
        {
            _ = Task.Delay(ProfileRefreshDelay).ContinueWith(_ =>
            {
                Interlocked.Exchange(ref _profileRefreshQueued, 0);
                if (!_disposed)
                    _ = RefreshAsync();
            }, TaskScheduler.Default);
        }
    });

    private void AddRequest(FriendRequestInfo request, bool live)
    {
        if (request == null || string.IsNullOrEmpty(request.Id))
            return;
        if (IsFriend(request.OtherId) || IsBlocked(request.OtherId))
            return;
        var list = new List<FriendRequestInfo>(_requests.Count + 1);
        bool known = false;
        foreach (var existing in _requests)
        {
            if (existing.Id == request.Id)
                known = true;
            else
                list.Add(existing);
        }
        list.Add(request);
        SetRequests(list);
        if (!live)
            return;
        Raise(Changed);
        if (!known && request.Incoming)
            Raise(RequestReceived, request);
    }

    private void RemoveRequest(string requestId, bool live)
    {
        if (string.IsNullOrEmpty(requestId))
            return;
        if (RemoveRequests(r => r.Id == requestId) && live)
            Raise(Changed);
    }

    private bool RemoveRequests(Predicate<FriendRequestInfo> match)
    {
        var list = new List<FriendRequestInfo>(_requests);
        if (list.RemoveAll(match) == 0)
            return false;
        _requests = list.AsReadOnly();
        return true;
    }

    private void AddFriend(FriendInfo friend, bool live)
    {
        if (friend == null || string.IsNullOrEmpty(friend.UserId))
            return;
        var list = new List<FriendInfo>(_friends.List.Count + 1);
        foreach (var existing in _friends.List)
        {
            if (existing.UserId != friend.UserId)
                list.Add(existing);
        }
        list.Add(friend);
        SetFriends(list);
        RemoveRequests(r => r.OtherId == friend.UserId);
        if (live)
            Raise(Changed);
    }

    private void RemoveFriend(string userId, bool live)
    {
        if (string.IsNullOrEmpty(userId) || !_friends.ById.ContainsKey(userId))
            return;
        var list = new List<FriendInfo>(_friends.List);
        list.RemoveAll(f => f.UserId == userId);
        SetFriends(list);
        _asks.Forget(userId);
        if (live)
            Raise(Changed);
    }

    private void SetPresence(string userId, PresenceInfo presence, bool live)
    {
        if (string.IsNullOrEmpty(userId) || presence == null || !_friends.ById.TryGetValue(userId, out var friend))
            return;
        var before = _friends.List;
        var list = new List<FriendInfo>(before.Count);
        foreach (var existing in before)
            list.Add(existing.UserId == userId ? existing with { Presence = presence } : existing);
        SetFriends(list);
        if (!live)
            return;
        // only an online/offline flip moves the row, nothing else touches the order
        if (Online(friend) != presence.IsOnline && !SameOrder(before, _friends.List))
            Raise(Changed);
        Raise(PresenceChanged, userId);
        if (!Online(friend) && presence.Mode == StatusModes.Online && !JustDroppedOff(userId))
            Raise(FriendCameOnline, userId);
    }

    private static bool SameOrder(IReadOnlyList<FriendInfo> a, IReadOnlyList<FriendInfo> b)
    {
        if (a.Count != b.Count)
            return false;
        for (int i = 0; i < a.Count; i++)
        {
            if (a[i].UserId != b[i].UserId)
                return false;
        }
        return true;
    }

    private void TakeMessage(ChatMessageInfo message, bool live)
    {
        if (message == null || string.IsNullOrEmpty(message.Id))
            return;
        var self = _selfId;
        bool incoming = message.RecipientId == self && message.SenderId != self && message.ReadAt == null;

        if (!live)
        {
            // on replay after a fetch, only count it if newer than what the service counted
            var last = _replayLast;
            if (last == null || !incoming)
                return;
            if (last.TryGetValue(message.SenderId, out var newest) && message.CreatedAt <= newest)
                return;
            Count(message.SenderId, +1);
            return;
        }

        if (!Remember(message.Id))
            return;
        if (incoming)
        {
            Count(message.SenderId, +1);
            _asks.Invited(message);
            Raise(Changed);
        }
        Raise(MessageReceived, message);
    }

    private bool Remember(string messageId) => Remember(_seenMessages, _seenOrder, messageId);

    private static bool Remember(HashSet<string> known, Queue<string> order, string messageId)
    {
        if (!known.Add(messageId))
            return false;
        order.Enqueue(messageId);
        while (order.Count > MessagesRemembered)
            known.Remove(order.Dequeue());
        return true;
    }

    // decrement once per message
    // replayed over a fetch it's unclear if the fetch counted it, so an unread one refetches counts
    private void DropMessage(ChatMessageDeletedInfo deleted, bool live)
    {
        if (deleted == null || string.IsNullOrEmpty(deleted.MessageId) || string.IsNullOrEmpty(deleted.WithUserId))
            return;
        if (!live)
        {
            _recountAfterReplay |= deleted.WasUnread;
            return;
        }
        if (!Remember(_goneMessages, _goneOrder, deleted.MessageId))
            return;
        bool moved = _asks.InviteGone(deleted.MessageId);
        if (deleted.WasUnread && UnreadFrom(deleted.WithUserId) > 0)
        {
            Count(deleted.WithUserId, -1);
            moved = true;
        }
        if (moved)
            Raise(Changed);
        Raise(MessageDeleted, deleted);
    }

    private void Count(string userId, int delta)
    {
        var byUser = new Dictionary<string, int>(_unread.ByUser, StringComparer.Ordinal);
        byUser.TryGetValue(userId, out int count);
        count = delta == 0 ? 0 : System.Math.Max(0, count + delta);
        if (count == 0)
            byUser.Remove(userId);
        else
            byUser[userId] = count;
        SetUnread(byUser);
    }

    // CALLS

    public Task<ApiResponse<ProfileInfo>> GetProfileAsync(string userId)
    {
        if (string.IsNullOrWhiteSpace(userId))
            return Task.FromResult(ApiResponse<ProfileInfo>.Fail(HttpStatusCode.BadRequest, SocialLocale.NoAccount.Resolve()));
        return Call(() => _backend.GetProfileAsync(userId));
    }

    public async Task<ApiResponse<ProfileInfo>> UpdateProfileAsync(ProfileUpdate update)
    {
        if (SignedOut<ProfileInfo>() is { } refused)
            return refused;
        var answer = await Call(() => _backend.UpdateProfileAsync(update)).ConfigureAwait(false);
        if (answer.Success)
        {
            int account = Volatile.Read(ref _account);
            await OnUpdate(() =>
            {
                if (account != _account)
                    return;
                if (answer.Data != null)
                    KeepOwnPicture(answer.Data);
                if (update.StatusMode != null && Settable(answer.Data?.StatusMode ?? update.StatusMode) is { } mode)
                {
                    _ownMode = _ownModeHeld = mode;
                    Interlocked.Increment(ref _ownModeSets);
                }
                _presence?.Resend();
                if (_selfId != null)
                    Raise(ProfileChanged, _selfId);
            }).ConfigureAwait(false);
        }
        return answer;
    }

    public async Task<ApiResponse> SetOwnStatusModeAsync(string mode)
    {
        if (SignedOut() is { } refused)
            return refused;
        if (Settable(mode) == null)
            return ApiResponse.Fail(HttpStatusCode.BadRequest, SocialLocale.NoSuchStatus.Resolve());

        int account = Volatile.Read(ref _account);
        _ownMode = mode;
        Interlocked.Increment(ref _ownModeSets);

        await _modeGate.WaitAsync().ConfigureAwait(false);
        try
        {
            // a newer press took over while this one was queued
            if (account != Volatile.Read(ref _account) || _ownMode != mode)
                return ApiResponse.Ok();

            var answer = await Call(() => _backend.UpdateProfileAsync(new ProfileUpdate { StatusMode = mode })).ConfigureAwait(false);
            await OnUpdate(() =>
            {
                if (account != _account)
                    return;
                if (answer.Failed)
                {
                    if (_ownMode == mode)
                        _ownMode = _ownModeHeld;
                    return;
                }
                _ownModeHeld = mode;
                _presence?.Resend();
                if (_selfId != null)
                    Raise(ProfileChanged, _selfId);
            }).ConfigureAwait(false);
            return answer;
        }
        finally
        {
            _modeGate.Release();
        }
    }

    public Task<ApiResponse<List<UserSearchResult>>> SearchAsync(string query, int skip = 0, int take = 20)
    {
        if (SignedOut<List<UserSearchResult>>() is { } refused)
            return Task.FromResult(refused);
        return Call(() => _backend.SearchAsync(query ?? string.Empty, skip, take));
    }

    public async Task<ApiResponse> SetNoteAsync(string userId, string? text)
    {
        if (SignedOut() is { } refused)
            return refused;
        var answer = await Call(() => _backend.SetNoteAsync(userId, text)).ConfigureAwait(false);
        if (answer.Success)
        {
            string? note = string.IsNullOrWhiteSpace(text) ? null : text!.Trim();
            await Apply(() =>
            {
                if (!_friends.ById.TryGetValue(userId, out var friend) || friend.Note == note)
                    return false;
                var list = new List<FriendInfo>(_friends.List.Count);
                foreach (var existing in _friends.List)
                    list.Add(existing.UserId == userId ? existing with { Note = note } : existing);
                SetFriends(list);
                return true;
            }).ConfigureAwait(false);
        }
        return answer;
    }

    public async Task<ApiResponse<FriendRequestResult>> SendRequestAsync(string userId)
    {
        if (SignedOut<FriendRequestResult>() is { } refused)
            return refused;
        var answer = await Call(() => _backend.SendRequestAsync(userId)).ConfigureAwait(false);
        if (answer.Success && answer.Data != null)
        {
            var result = answer.Data;
            await Apply(() =>
            {
                if (result.Friend != null)
                {
                    AddFriend(result.Friend, live: false);
                    return true;
                }
                if (result.Request != null)
                {
                    AddRequest(result.Request, live: false);
                    return true;
                }
                return false;
            }).ConfigureAwait(false);
        }
        return answer;
    }

    public async Task<ApiResponse<FriendInfo>> AcceptAsync(string requestId)
    {
        if (SignedOut<FriendInfo>() is { } refused)
            return refused;
        var answer = await Call(() => _backend.AcceptAsync(requestId)).ConfigureAwait(false);
        if (answer.Success)
        {
            var friend = answer.Data;
            await Apply(() =>
            {
                RemoveRequests(r => r.Id == requestId);
                if (friend != null)
                    AddFriend(friend, live: false);
                return true;
            }).ConfigureAwait(false);
        }
        return answer;
    }

    public Task<ApiResponse> DeclineAsync(string requestId)
        => RequestGone(requestId, () => _backend.DeclineAsync(requestId));

    public Task<ApiResponse> CancelAsync(string requestId)
        => RequestGone(requestId, () => _backend.CancelAsync(requestId));

    private async Task<ApiResponse> RequestGone(string requestId, Func<Task<ApiResponse>> call)
    {
        if (SignedOut() is { } refused)
            return refused;
        var answer = await Call(call).ConfigureAwait(false);
        if (answer.Success)
            await Apply(() => RemoveRequests(r => r.Id == requestId)).ConfigureAwait(false);
        return answer;
    }

    public async Task<ApiResponse> RemoveFriendAsync(string userId)
    {
        if (SignedOut() is { } refused)
            return refused;
        var answer = await Call(() => _backend.RemoveFriendAsync(userId)).ConfigureAwait(false);
        if (answer.Success)
        {
            await Apply(() =>
            {
                bool had = IsFriend(userId);
                RemoveFriend(userId, live: false);
                return had;
            }).ConfigureAwait(false);
        }
        return answer;
    }

    public async Task<ApiResponse> SetPinnedAsync(string userId, bool pinned)
    {
        if (SignedOut() is { } refused)
            return refused;
        var answer = await Call(() => _backend.SetPinnedAsync(userId, pinned)).ConfigureAwait(false);
        if (answer.Success)
        {
            await Apply(() =>
            {
                if (!_friends.ById.TryGetValue(userId, out var friend) || friend.Pinned == pinned)
                    return false;
                var list = new List<FriendInfo>(_friends.List.Count);
                foreach (var existing in _friends.List)
                    list.Add(existing.UserId == userId ? existing with { Pinned = pinned } : existing);
                SetFriends(list);
                return true;
            }).ConfigureAwait(false);
        }
        return answer;
    }

    // service also ends the friendship and any request and returns fuck all, so build the row here then refetch the list
    public async Task<ApiResponse> BlockAsync(string userId)
    {
        if (SignedOut() is { } refused)
            return refused;
        var answer = await Call(() => _backend.BlockAsync(userId)).ConfigureAwait(false);
        if (!answer.Success)
            return answer;

        int account = Volatile.Read(ref _account);
        await Apply(() =>
        {
            if (!IsBlocked(userId))
            {
                var list = new List<BlockInfo>(_blocks.List)
                {
                    new BlockInfo { UserId = userId, Username = KnownName(userId), CreatedAt = DateTime.UtcNow },
                };
                SetBlocks(list);
            }
            RemoveFriend(userId, live: false);
            RemoveRequests(r => r.OtherId == userId);
            return true;
        }).ConfigureAwait(false);

        var blocks = await Call(_backend.GetBlocksAsync).ConfigureAwait(false);
        if (blocks.Success)
        {
            await OnUpdate(() =>
            {
                if (account != _account)
                    return;
                SetBlocks(new List<BlockInfo>(blocks.Data ?? new List<BlockInfo>()));
                Raise(Changed);
            }).ConfigureAwait(false);
        }
        return answer;
    }

    private string KnownName(string userId)
    {
        if (_friends.ById.TryGetValue(userId, out var friend))
            return friend.Username;
        foreach (var request in _requests)
        {
            if (request.OtherId == userId)
                return request.OtherName;
        }
        return string.Empty;
    }

    public async Task<ApiResponse> UnblockAsync(string userId)
    {
        if (SignedOut() is { } refused)
            return refused;
        var answer = await Call(() => _backend.UnblockAsync(userId)).ConfigureAwait(false);
        if (answer.Success)
        {
            await Apply(() =>
            {
                if (!IsBlocked(userId))
                    return false;
                var list = new List<BlockInfo>(_blocks.List);
                list.RemoveAll(b => b.UserId == userId);
                SetBlocks(list);
                return true;
            }).ConfigureAwait(false);
        }
        return answer;
    }

    public async Task<ApiResponse<List<ChatSummaryInfo>>> GetChatsAsync()
    {
        if (SignedOut<List<ChatSummaryInfo>>() is { } refused)
            return refused;
        var answer = await Call(_backend.GetChatsAsync).ConfigureAwait(false);
        if (answer.Success)
        {
            var chats = answer.Data ?? new List<ChatSummaryInfo>();
            await Apply(() =>
            {
                var unread = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (var chat in chats)
                {
                    if (!string.IsNullOrEmpty(chat.UserId) && chat.Unread > 0)
                        unread[chat.UserId] = chat.Unread;
                }
                if (SameCounts(unread, _unread.ByUser))
                    return false;
                SetUnread(unread);
                return true;
            }).ConfigureAwait(false);
        }
        return answer;
    }

    private static bool SameCounts(IReadOnlyDictionary<string, int> a, IReadOnlyDictionary<string, int> b)
    {
        if (a.Count != b.Count)
            return false;
        foreach (var pair in a)
        {
            if (!b.TryGetValue(pair.Key, out int count) || count != pair.Value)
                return false;
        }
        return true;
    }

    public Task<ApiResponse<List<ChatMessageInfo>>> GetMessagesAsync(string userId, string? before = null, int take = 50)
    {
        if (SignedOut<List<ChatMessageInfo>>() is { } refused)
            return Task.FromResult(refused);
        return Call(() => _backend.GetMessagesAsync(userId, before, take));
    }

    public Task<ApiResponse<ChatMessageInfo>> SendTextAsync(string userId, string text)
    {
        string body = text?.Trim() ?? string.Empty;
        if (body.Length == 0)
            return Task.FromResult(ApiResponse<ChatMessageInfo>.Fail(HttpStatusCode.BadRequest, SocialLocale.NothingToSend.Resolve()));
        return Send(userId, new SendMessageBody { Body = body });
    }

    public Task<ApiResponse<ChatMessageInfo>> SendItemAsync(string userId, ChatItemInfo item)
    {
        if (item == null)
            return Task.FromResult(ApiResponse<ChatMessageInfo>.Fail(HttpStatusCode.BadRequest, SocialLocale.NothingToSend.Resolve()));
        return Send(userId, new SendMessageBody { Item = item });
    }

    // don't upload anything for a user the service would refuse the message to -xlinka
    public async Task<ApiResponse<ChatMessageInfo>> SendVoiceAsync(string userId, byte[] audio, string extension, double seconds)
    {
        if (SignedOut<ChatMessageInfo>() is { } refused)
            return refused;
        if (audio == null || audio.Length == 0 || string.IsNullOrEmpty(userId))
            return ApiResponse<ChatMessageInfo>.Fail(HttpStatusCode.BadRequest, SocialLocale.NothingToSend.Resolve());
        if (!IsFriend(userId) || IsBlocked(userId))
            return ApiResponse<ChatMessageInfo>.Fail(HttpStatusCode.Forbidden, SocialLocale.FriendsOnly.Resolve());
        string type = MimeTypes.FromExtension(extension ?? VoiceMessages.Extension);
        var uploaded = await Call(() => _backend.UploadContentAsync(audio, extension ?? VoiceMessages.Extension, type)).ConfigureAwait(false);
        if (uploaded.Failed || !VoiceMessages.IsContentHash(uploaded.Data))
            return ApiResponse<ChatMessageInfo>.Fail(uploaded.Status, uploaded.Message ?? SocialLocale.UploadFailed.Resolve());
        var item = new ChatItemInfo
        {
            Name = VoiceMessages.NameFor(seconds),
            Kind = VoiceMessages.Kind,
            FileHash = uploaded.Data!,
            FileBytes = audio.LongLength,
        };
        return await Send(userId, new SendMessageBody { Item = item }).ConfigureAwait(false);
    }

    // bytes that don't hash to the name they came under are not the recording -xlinka
    public async Task<ApiResponse<byte[]>> FetchVoiceAsync(string hash)
    {
        if (SignedOut<byte[]>() is { } refused)
            return refused;
        if (!VoiceMessages.IsContentHash(hash))
            return ApiResponse<byte[]>.Fail(HttpStatusCode.BadRequest, SocialLocale.NoSuchRecording.Resolve());
        var fetched = await Call(() => _backend.FetchContentAsync(hash)).ConfigureAwait(false);
        if (fetched.Failed || fetched.Data == null)
            return ApiResponse<byte[]>.Fail(fetched.Status, fetched.Message ?? SocialLocale.FetchFailed.Resolve());
        if (!string.Equals(VoiceMessages.HashOf(fetched.Data), hash, StringComparison.Ordinal))
            return ApiResponse<byte[]>.Fail(HttpStatusCode.BadGateway, SocialLocale.Damaged.Resolve());
        return fetched;
    }

    public Task<ApiResponse<ChatMessageInfo>> SendInviteAsync(string userId, string sessionId, string? thumbnailHash)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
            return Task.FromResult(ApiResponse<ChatMessageInfo>.Fail(HttpStatusCode.BadRequest, SocialLocale.NothingToSend.Resolve()));
        return Send(userId, new SendMessageBody { Invite = new SendInviteBody { SessionId = sessionId, ThumbnailHash = thumbnailHash } });
    }

    public Task<ApiResponse<List<ChatInviteStateInfo>>> GetInviteStatesAsync(string userId, IReadOnlyList<string> messageIds)
    {
        if (SignedOut<List<ChatInviteStateInfo>>() is { } refused)
            return Task.FromResult(refused);
        if (messageIds == null || messageIds.Count == 0)
            return Task.FromResult(ApiResponse<List<ChatInviteStateInfo>>.Ok(new List<ChatInviteStateInfo>()));
        return Call(() => _backend.GetInviteStatesAsync(userId, messageIds));
    }

    // raise MessageReceived here and skip the feed's copy, so a chat view needs only the one event
    private async Task<ApiResponse<ChatMessageInfo>> Send(string userId, SendMessageBody message)
    {
        if (SignedOut<ChatMessageInfo>() is { } refused)
            return refused;
        var answer = await Call(() => _backend.SendMessageAsync(userId, message)).ConfigureAwait(false);
        if (answer.Success && answer.Data != null)
        {
            int account = Volatile.Read(ref _account);
            await OnUpdate(() =>
            {
                if (account == _account)
                    TakeMessage(answer.Data, live: true);
            }).ConfigureAwait(false);
        }
        return answer;
    }

    public async Task<bool> SendTypingAsync(string userId)
    {
        if (_selfId == null || _disposed || string.IsNullOrEmpty(userId) || !IsFriend(userId) || IsBlocked(userId))
            return false;
        try
        {
            return await _backend.SendTypingAsync(userId).ConfigureAwait(false);
        }
        catch (Exception)
        {
            return false;
        }
    }

    private const int AskGuessSeconds = 300;
    private const string AskedLately = "asked_lately";

    public IReadOnlyList<IncomingJoinAsk> JoinAsks => _asks.Incoming;

    public JoinAskPhase JoinAskOf(string friendId, string? sessionId)
        => string.IsNullOrEmpty(friendId) ? JoinAskPhase.None : _asks.PhaseOf(friendId, sessionId);

    public ChatMessageInfo? JoinInviteFrom(string friendId, string? sessionId)
        => string.IsNullOrEmpty(friendId) ? null : _asks.InviteFrom(friendId, sessionId);

    public async Task<ApiResponse> AskToJoinAsync(string friendId, string sessionId)
    {
        if (SignedOut() is { } refused)
            return refused;
        if (!IsFriend(friendId) || IsBlocked(friendId) || string.IsNullOrEmpty(sessionId))
            return ApiResponse.Fail(HttpStatusCode.Forbidden, SocialLocale.FriendsOnly.Resolve());
        if (_asks.PhaseOf(friendId, sessionId) != JoinAskPhase.None)
            return ApiResponse.Ok();

        await Apply(() =>
        {
            _asks.Begin(friendId, sessionId, AskGuessSeconds);
            return true;
        }).ConfigureAwait(false);
        var answer = await Call(() => _backend.AskToJoinAsync(friendId)).ConfigureAwait(false);
        // asked again too soon, shown the same as a refusal
        bool tooSoon = answer.Failed && (answer.Error == AskedLately || answer.Status == HttpStatusCode.TooManyRequests);
        var ask = answer.Data;
        await Apply(() =>
        {
            if (answer.Success && ask != null && !string.IsNullOrEmpty(ask.Id))
                _asks.Asked(ask);
            else
                _asks.TurnedAway(friendId, tooSoon);
            return true;
        }).ConfigureAwait(false);
        if (answer.Success && ask != null)
        {
            ChangedAgainIn(JoinAskLedger.AskedFor);
            ChangedAgainIn(TimeSpan.FromSeconds(ask.SecondsLeft));
            ChangedAgainIn(TimeSpan.FromSeconds(ask.AgainSeconds));
        }
        return answer.Success || tooSoon ? ApiResponse.Ok() : answer;
    }

    public async Task<ApiResponse> AnswerJoinAskAsync(IncomingJoinAsk ask, bool invited)
    {
        if (SignedOut() is { } refused)
            return refused;
        await Apply(() => _asks.DropIncoming(ask.Info.Id)).ConfigureAwait(false);
        return await Call(() => _backend.AnswerJoinAskAsync(ask.Info.UserId, ask.Info.Id, invited)).ConfigureAwait(false);
    }

    public Task<ApiResponse> MarkReadAsync(string userId)
        => ChatCleared(userId, () => _backend.MarkReadAsync(userId));

    public Task<ApiResponse> ClearChatAsync(string userId)
        => ChatCleared(userId, () => _backend.ClearChatAsync(userId));

    // feed echoes it here with the unread delta, so the response changes nothing locally
    public Task<ApiResponse> DeleteMessageAsync(string userId, string messageId, bool forBoth)
    {
        if (SignedOut() is { } refused)
            return Task.FromResult(refused);
        if (string.IsNullOrEmpty(userId) || string.IsNullOrEmpty(messageId))
            return Task.FromResult(ApiResponse.Fail(HttpStatusCode.BadRequest, SocialLocale.NoMessage.Resolve()));
        return Call(() => _backend.DeleteMessageAsync(userId, messageId, forBoth));
    }

    private async Task<ApiResponse> ChatCleared(string userId, Func<Task<ApiResponse>> call)
    {
        if (SignedOut() is { } refused)
            return refused;
        var answer = await Call(call).ConfigureAwait(false);
        if (answer.Success)
        {
            await Apply(() =>
            {
                if (UnreadFrom(userId) == 0)
                    return false;
                Count(userId, 0);
                return true;
            }).ConfigureAwait(false);
        }
        return answer;
    }

    // PLUMBING

    private ApiResponse? SignedOut()
        => _selfId == null ? ApiResponse.Fail(HttpStatusCode.Unauthorized, SocialLocale.SignedOut.Resolve()) : null;

    private ApiResponse<T>? SignedOut<T>()
        => _selfId == null ? ApiResponse<T>.Fail(HttpStatusCode.Unauthorized, SocialLocale.SignedOut.Resolve()) : null;

    private static async Task<T> Call<T>(Func<Task<T>> call) where T : ApiResponse, new()
    {
        try
        {
            return await call().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            return new T { Success = false, Status = HttpStatusCode.InternalServerError, Message = ex.Message };
        }
    }

    // result of a local call, applied on the update only for the account that made it, raises Changed if anything changed
    private Task Apply(Func<bool> change)
    {
        int account = Volatile.Read(ref _account);
        return OnUpdate(() =>
        {
            if (account == _account && _selfId != null && change())
                Raise(Changed);
        });
    }

    private Task OnUpdate(Action action)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _post(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                LumoraLogger.Error($"Social: {ex.Message}");
            }
            finally
            {
                done.TrySetResult();
            }
        });
        return done.Task;
    }

    private static void Raise(Action? handler)
    {
        if (handler == null)
            return;
        foreach (var listener in handler.GetInvocationList())
        {
            try { ((Action)listener)(); }
            catch (Exception ex) { LumoraLogger.Error($"Social: a listener failed: {ex}"); }
        }
    }

    private static void Raise<T>(Action<T>? handler, T value)
    {
        if (handler == null)
            return;
        foreach (var listener in handler.GetInvocationList())
        {
            try { ((Action<T>)listener)(value); }
            catch (Exception ex) { LumoraLogger.Error($"Social: a listener failed: {ex}"); }
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _backend.SignedIn -= OnSignedIn;
        _backend.SignedOut -= OnSignedOut;
        _backend.FeedConnected -= OnFeedConnected;
        _backend.FriendRequestReceived -= OnFriendRequestReceived;
        _backend.FriendRequestRemoved -= OnFriendRequestRemoved;
        _backend.FriendAdded -= OnFriendAdded;
        _backend.FriendRemoved -= OnFriendRemoved;
        _backend.PresenceChanged -= OnPresenceChanged;
        _backend.ProfileChanged -= OnProfileChanged;
        _backend.MessageReceived -= OnMessageReceived;
        _backend.MessagesRead -= OnMessagesRead;
        _backend.ChatRead -= OnChatRead;
        _backend.Typing -= OnTyping;
        _backend.MessageDeleted -= OnMessageDeleted;
        _backend.JoinAsked -= OnJoinAsked;
        _backend.JoinAskClosed -= OnJoinAskClosed;
        _presence?.Dispose();
        _modeGate.Dispose();
        (_backend as IDisposable)?.Dispose();
    }
}
