// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using Lumora.Core.Localization;
using Lumora.Core.Social;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

// one notice at a time a few seconds apart, people arriving or leaving together get grouped
[ComponentCategory("Hidden")]
public sealed class SocialNotifications : Component
{
    private const double Spacing = 6.5;
    // the User exists before its name decodes, past this it goes unannounced
    private const double NameWait = 10.0;
    // users present when a world takes focus count as already there, late decodes included
    private const double Settle = 2.0;
    private const int NameChars = 48;

    private ISocialService? _social;
    private string? _account;
    private readonly Queue<ChatMessageInfo> _waiting = new();
    private readonly HashSet<string> _seen = new(StringComparer.Ordinal);
    private readonly Queue<string> _seenOrder = new();
    private double _nextNotice;

    private Lumora.Core.World? _watched;
    private double _watchedSince;
    private Action<User>? _onAdded, _onRemoved;
    private readonly ConcurrentQueue<(Lumora.Core.World world, User user, bool added, string? name)> _roster = new();
    // present users with their last known name, by the time a leave is handled the users fields are gone so the
    // name comes from here
    private readonly Dictionary<User, string?> _present = new();
    // blocked users get no notice, checked while their account is still readable
    private readonly HashSet<User> _quiet = new();
    private readonly List<(User user, double at)> _arriving = new();
    private readonly List<string> _joined = new();
    private readonly List<string> _left = new();
    private readonly ConcurrentQueue<string> _cameOnline = new();
    private readonly List<string> _online = new();
    // the accounts behind _online, so one name can open that friend
    private readonly List<string> _onlineIds = new();
    private readonly ConcurrentQueue<(string? Account, ShareInbox.Arrival Arrival)> _shareArrivals = new();
    private readonly Queue<ShareInbox.Arrival> _shareWaiting = new();
    private readonly HashSet<string> _seenShares = new(StringComparer.Ordinal);
    private string? _shareAccount;
    private NoticeChime? _chime;
    // extra seconds, an ask needs an answer and nothing else shows over it meanwhile
    private const float AskExtra = 9f;
    private readonly Queue<JoinAskEntry> _asks = new();
    private string? _askUp;

    public override void OnAwake()
    {
        base.OnAwake();
        ShareInbox.Arrived += SharesArrived;
        SharesArrived(new ShareInbox.Arrival(ShareInbox.Requests, true));
    }

    public override void OnCommonUpdate()
    {
        base.OnCommonUpdate();
        var social = Engine.Current?.Social;
        if (!ReferenceEquals(social, _social))
        {
            if (_social != null)
            {
                _social.MessageReceived -= Received;
                _social.FriendCameOnline -= CameOnline;
            }
            _social = social;
            if (_social != null)
            {
                _social.MessageReceived += Received;
                _social.FriendCameOnline += CameOnline;
            }
        }
        CheckAccount();
        TakeShares();
        double now = World.Time.TotalTime;
        var focus = Engine.Current?.WorldManager?.FocusedWorld;
        Watch(focus, now);
        TakeRoster(now);
        NameArrivals(now);
        TakeOnline();
        TakeAsks(social);
        // a kind switched off in settings drops what it had waiting, none of it shows later
        if (!EngineSettings.NoticeJoins)
            _joined.Clear();
        if (!EngineSettings.NoticeLeaves)
            _left.Clear();
        if (!EngineSettings.NoticeFriendsOnline)
            ClearOnline();

        // the ask got answered, so show the next notice without waiting out the card
        if (_askUp != null && JoinAskDesk.Current.Find(_askUp) is null or { Working: true })
        {
            _askUp = null;
            _nextNotice = System.Math.Min(_nextNotice, now + 0.5);
        }
        if (now < _nextNotice)
            return;
        _askUp = null;
        if (focus?.LocalUser?.Root == null || focus.IsDestroyed)
            return;
        if (ShowAsk(focus, now) || ShowOutcome(focus, now))
            return;
        if (_waiting.Count > 0)
        {
            var message = _waiting.Dequeue();
            if (!ShouldShow(social, message))
                return;
            ShowMessage(focus, social!, message);
            Chime(message.IsInvite ? NoticeChime.Kind.Invite : NoticeChime.Kind.Message);
            _nextNotice = now + Spacing;
            return;
        }
        if (ShowShare(focus) || ShowBattery(focus))
        {
            _nextNotice = now + Spacing;
            return;
        }
        // one friend online opens that friend, more open the list. arrivals and leavers open the session's users
        var online = _onlineIds.Count == 1 && _online.Count == 1 ? NoticeTargets.Person(_onlineIds[0]) : NoticeTargets.Friends;
        if (Announce(focus, _joined, "Social.Toast.Joined".AsLocale("{0} joined", First(_joined)),
                "Social.Toast.JoinedMany".AsLocale("{0} people joined", _joined.Count), NoticeTargets.SessionUsers, NoticeChime.Kind.Join)
            || Announce(focus, _left, "Social.Toast.Left".AsLocale("{0} left", First(_left)),
                "Social.Toast.LeftMany".AsLocale("{0} people left", _left.Count), NoticeTargets.SessionUsers, NoticeChime.Kind.Leave)
            || Announce(focus, _online, "Social.Toast.Online".AsLocale("{0} is online", First(_online)),
                "Social.Toast.OnlineMany".AsLocale("{0} friends are online", _online.Count), online, NoticeChime.Kind.Online))
        {
            if (_online.Count == 0)
                _onlineIds.Clear();
            _nextNotice = now + Spacing;
        }
    }

    private static void ShowMessage(Lumora.Core.World focus, ISocialService social, ChatMessageInfo message)
    {
        string name = Short(social.FindFriend(message.SenderId)?.Username ?? message.SenderId);
        bool voice = VoiceMessages.Is(message);
        string title = message.IsInvite
            ? "Social.Toast.Invite".AsLocale("{0} invited you", name).Resolve()
            : voice ? "Social.Toast.Voice".AsLocale("Voice message from {0}", name).Resolve()
            : "Social.Toast.Message".AsLocale("Message from {0}", name).Resolve();
        string body = voice ? PeopleScreen.VoiceQuote(message) : message.Invite?.WorldName ?? message.Item?.Name ?? message.Body;
        body = body.Replace('\r', ' ').Replace('\n', ' ');
        if (body.Length > 180)
            body = body[..177] + "...";
        body += "\n" + "Social.Toast.ClickChat".AsLocale("Click to open the chat").Resolve();
        // the card opens the chat, where an invite's own card is. only the Join pill joins, a stray click on the card
        // never moves anyone to another world - xlinka
        var open = NoticeTargets.Chat(message.SenderId);
        FavouriteNotice.Pill? join = message.IsInvite
            ? new FavouriteNotice.Pill(InviteLocale.CardJoin.Resolve(), DashTheme.Accent, DashTheme.AccentHover, DashTheme.OnAccent,
                NoticeTargets.Join(message, title))
            : null;
        focus.RunSynchronously(() => FavouriteNotice.ShowLocal(focus, null, title, body, open, join));
    }

    private void TakeAsks(ISocialService? social)
    {
        JoinAskDesk.Current.Tick();
        while (JoinAskDesk.Current.TryTakeArrival(out var ask))
        {
            // no card or sound while busy or switched off, the ask still sits under Requests with its badge
            if (EngineSettings.NoticeJoinAsks && social?.OwnStatusMode != StatusModes.Busy)
                _asks.Enqueue(ask);
        }
    }

    private bool ShowAsk(Lumora.Core.World focus, double now)
    {
        while (_asks.TryDequeue(out var ask))
        {
            if (!ReferenceEquals(JoinAskDesk.Current.Find(ask.Key), ask) || ask.Working)
                continue;
            string name = Short(ask.Name);
            string world = Short(Management.WorldManager.DisplayName(ask.World));
            string title = (ask.FriendName != null ? JoinAskLocale.AsksIn(name) : JoinAskLocale.WantsIn(name)).Resolve();
            string body = (ask.FriendName != null ? JoinAskLocale.FriendOf(Short(ask.FriendName), world) : JoinAskLocale.In(world)).Resolve();
            if (ask.PassesOn)
                body += "\n" + JoinAskLocale.HostDecides.Resolve();
            var yes = new FavouriteNotice.Pill((ask.PassesOn ? JoinAskLocale.AskHost : JoinAskLocale.LetIn).Resolve(),
                DashTheme.Accent, DashTheme.AccentHover, DashTheme.OnAccent, NoticeTargets.Answer(ask.Key, true));
            var no = new FavouriteNotice.Pill(JoinAskLocale.NotNow.Resolve(),
                DashTheme.SurfaceHover, DashTheme.SurfacePressed, DashTheme.Text, NoticeTargets.Answer(ask.Key, false));
            focus.RunSynchronously(() => FavouriteNotice.ShowLocal(focus, null, title, body, NoticeTargets.Requests, yes, -AskExtra, no));
            Chime(NoticeChime.Kind.Invite);
            _askUp = ask.Key;
            _nextNotice = now + Spacing + AskExtra;
            return true;
        }
        return false;
    }

    private bool ShowOutcome(Lumora.Core.World focus, double now)
    {
        if (!JoinAskDesk.Current.TryTakeOutcome(out var ask, out var outcome))
            return false;
        string name = Short(ask.Name);
        string title = (outcome.Sent ? JoinAskLocale.Sent(name) : JoinAskLocale.NotIn(name)).Resolve();
        string body = outcome.Sent ? JoinAskLocale.SentText.Resolve()
            : outcome.Problem == InviteProblem.Service ? PeopleScreen.Why(outcome) : string.Empty;
        var open = outcome.Sent ? NoticeTargets.Chat(ask.AccountId) : NoticeTargets.Person(ask.AccountId);
        focus.RunSynchronously(() => FavouriteNotice.ShowLocal(focus, null, title, body, open));
        _nextNotice = now + Spacing;
        return true;
    }

    // one name shows who, more shows the count and lists them underneath
    private bool Announce(Lumora.Core.World focus, List<string> names, LocaleText one, LocaleText many, Action open, NoticeChime.Kind sound)
    {
        if (names.Count == 0)
            return false;
        string title = names.Count == 1 ? one.Resolve() : many.Resolve();
        string body = names.Count == 1 ? string.Empty : string.Join(", ", names);
        if (body.Length > 180)
            body = body[..177] + "...";
        names.Clear();
        focus.RunSynchronously(() => FavouriteNotice.ShowLocal(focus, null, title, body, open));
        Chime(sound);
        return true;
    }

    // the notice switches decide what shows, these only add the sound to it -xlinka
    private void Chime(NoticeChime.Kind kind)
    {
        bool on = kind switch
        {
            NoticeChime.Kind.Message => EngineSettings.NoticeSoundMessages,
            NoticeChime.Kind.Invite => EngineSettings.NoticeSoundInvites,
            NoticeChime.Kind.Join or NoticeChime.Kind.Leave => EngineSettings.NoticeSoundJoins,
            _ => EngineSettings.NoticeSoundOnline,
        };
        if (!on || Slot == null || Slot.IsDestroyed)
            return;
        if (_chime is not { IsDestroyed: false })
            _chime = NoticeChime.Make(Slot);
        _chime.Play(kind);
    }

    private static string First(List<string> names) => names.Count > 0 ? names[0] : string.Empty;

    private void SharesArrived(ShareInbox.Arrival arrival)
        => _shareArrivals.Enqueue((InventorySync.Account, arrival));

    private void TakeShares()
    {
        string? account = InventorySync.SignedIn ? InventorySync.Account : null;
        if (_shareAccount != account)
        {
            _shareAccount = account;
            _shareWaiting.Clear();
            _seenShares.Clear();
        }
        while (_shareArrivals.TryDequeue(out var incoming))
        {
            if (account == null || incoming.Account != account)
                continue;
            var fresh = new List<InventoryShareRequest>();
            foreach (var request in incoming.Arrival.Requests)
            {
                if (_seenShares.Add(request.Id))
                    fresh.Add(request);
            }
            if (incoming.Arrival.AtSignIn && fresh.Count > 0)
                _shareWaiting.Enqueue(new ShareInbox.Arrival(fresh, true));
            else
                foreach (var request in fresh)
                    _shareWaiting.Enqueue(new ShareInbox.Arrival(new[] { request }, false));
        }
    }

    private bool ShowShare(Lumora.Core.World focus)
    {
        while (_shareWaiting.TryDequeue(out var arrival))
        {
            var pending = new HashSet<string>(StringComparer.Ordinal);
            foreach (var request in ShareInbox.Requests)
                pending.Add(request.Id);
            var requests = new List<InventoryShareRequest>();
            foreach (var request in arrival.Requests)
                if (pending.Contains(request.Id))
                    requests.Add(request);
            if (requests.Count == 0)
                continue;
            string title = InventoryScreenLocale.Incoming.Resolve();
            string body = arrival.AtSignIn
                ? InventoryLocale.SharesWaiting(requests.Count).Resolve()
                : InventoryLocale.WantsToShare(Short(requests[0].SenderName), Short(requests[0].Name)).Resolve();
            focus.RunSynchronously(() => FavouriteNotice.ShowLocal(focus, null, title, body, ShareInbox.RequestOpen));
            return true;
        }
        return false;
    }

    private static bool ShowBattery(Lumora.Core.World focus)
    {
        if (!EngineSettings.NoticeLowBattery
            || Input.Worn.BatteryNotices.Current.Next(Engine.Current?.InputInterface?.Worn) is not { } device)
            return false;
        string title = "Settings.Devices.Low".AsLocale("{0} is running low", Short(WornWords.NameOf(device))).Resolve();
        string body = device.Battery.HasLevel ? "Settings.Devices.Low.Left".AsLocale("{0}% left", device.Battery.Percent).Resolve() : WornWords.Battery(device.Battery);
        focus.RunSynchronously(() => FavouriteNotice.ShowLocal(focus, null, title, body, NoticeTargets.Devices));
        return true;
    }

    private static string Short(string name) => name.Length > NameChars ? name[..(NameChars - 3)] + "..." : name;

    private static void AddName(List<string> names, string name)
    {
        if (!names.Contains(name))
            names.Add(name);
    }

    private static bool ShouldShow(ISocialService? social, ChatMessageInfo message)
        => social?.SelfId is { Length: > 0 } self && message.RecipientId == self
           && message.SenderId != self && message.ReadAt == null && !social.IsBlocked(message.SenderId)
           && (!message.IsInvite || message.ClaimableUntil == null || message.ClaimableUntil > DateTime.UtcNow);

    private bool Blocked(User user)
        => user.AccountId.Value is { Length: > 0 } account && _social != null && _social.IsBlocked(account);

    // THE WORLD YOU'RE IN
    // only the focused world notifies. users there when it takes focus are the starting set
    // a world left behind stops counting at once so its teardown never looks like everyone leaving -xlinka
    private void Watch(Lumora.Core.World? focus, double now)
    {
        if (ReferenceEquals(focus, _watched))
            return;
        if (_watched != null)
        {
            _watched.UserAdded -= _onAdded;
            _watched.UserRemoved -= _onRemoved;
        }
        _watched = focus;
        _watchedSince = now;
        _present.Clear();
        _quiet.Clear();
        _arriving.Clear();
        _joined.Clear();
        _left.Clear();
        while (_roster.TryDequeue(out _))
        {
        }
        _onAdded = null;
        _onRemoved = null;
        if (focus == null || focus.IsDestroyed)
            return;
        // raised on the watched world's own update, only queued here with the world they came from
        _onAdded = user => _roster.Enqueue((focus, user, true, null));
        _onRemoved = user => _roster.Enqueue((focus, user, false, user?.UserName.Value));
        focus.UserAdded += _onAdded;
        focus.UserRemoved += _onRemoved;
        foreach (var user in focus.GetAllUsers())
        {
            _present[user] = user.UserName.Value;
            if (Blocked(user))
                _quiet.Add(user);
        }
    }

    private void TakeRoster(double now)
    {
        while (_roster.TryDequeue(out var change))
        {
            var world = _watched;
            var user = change.user;
            if (world == null || user == null || !ReferenceEquals(change.world, world) || ReferenceEquals(user, world.LocalUser))
                continue;
            if (change.added)
            {
                if (!_present.TryAdd(user, user.UserName.Value))
                    continue;
                if (Blocked(user))
                    _quiet.Add(user);
                if (world.State != Lumora.Core.World.WorldState.Running || now - _watchedSince < Settle)
                    continue;
                _arriving.Add((user, now));
                continue;
            }

            bool wasHere = _present.Remove(user, out var known);
            bool quiet = _quiet.Remove(user);
            int waiting = _arriving.FindIndex(a => ReferenceEquals(a.user, user));
            if (waiting >= 0)
            {
                // came and went before their name decoded, neither half is worth a notice
                _arriving.RemoveAt(waiting);
                continue;
            }
            if (!wasHere || world.IsDestroyed || world.State != Lumora.Core.World.WorldState.Running
                || world.LocalUser == null || world.LocalUser.IsDestroyed)
                continue;
            string? name = !string.IsNullOrWhiteSpace(change.name) ? change.name : known;
            if (!string.IsNullOrWhiteSpace(name) && !quiet)
                AddName(_left, Short(name));
        }
        RememberNames();
    }

    // names decode a little after the User, so the starting set's names are picked up as they arrive
    private void RememberNames()
    {
        List<User>? named = null;
        foreach (var (user, name) in _present)
        {
            if (!string.IsNullOrWhiteSpace(name) || user.IsDestroyed || string.IsNullOrWhiteSpace(user.UserName.Value))
                continue;
            (named ??= new List<User>()).Add(user);
        }
        if (named == null)
            return;
        foreach (var user in named)
            _present[user] = user.UserName.Value;
    }

    private void NameArrivals(double now)
    {
        for (int i = 0; i < _arriving.Count; i++)
        {
            var (user, at) = _arriving[i];
            string? name = user.IsDestroyed ? null : user.UserName.Value;
            if (string.IsNullOrWhiteSpace(name))
            {
                if (user.IsDestroyed || now - at > NameWait)
                    _arriving.RemoveAt(i--);
                continue;
            }
            _arriving.RemoveAt(i--);
            _present[user] = name;
            if (Blocked(user))
                _quiet.Add(user);
            else
                AddName(_joined, Short(name));
        }
    }

    // FRIENDS COMING ONLINE
    // the service raises it only for offline to Online, so away, busy and back from either never land here
    private void CameOnline(string userId) => _cameOnline.Enqueue(userId);

    private void TakeOnline()
    {
        while (_cameOnline.TryDequeue(out var userId))
        {
            var social = _social;
            if (social == null || string.IsNullOrEmpty(userId) || social.IsBlocked(userId))
                continue;
            string name = social.FindFriend(userId)?.Username ?? string.Empty;
            if (name.Length == 0)
                continue;
            AddName(_online, Short(name));
            if (!_onlineIds.Contains(userId))
                _onlineIds.Add(userId);
        }
    }

    private void ClearOnline()
    {
        _online.Clear();
        _onlineIds.Clear();
    }

    private void CheckAccount()
    {
        if (_account != _social?.SelfId)
        {
            _account = _social?.SelfId;
            _waiting.Clear();
            _seen.Clear();
            _seenOrder.Clear();
            _asks.Clear();
            _askUp = null;
            ClearOnline();
            while (_cameOnline.TryDequeue(out _))
            {
            }
        }
    }

    private void Received(ChatMessageInfo message)
    {
        CheckAccount();
        if (!ShouldShow(_social, message) || string.IsNullOrEmpty(message.Id) || !_seen.Add(message.Id))
            return;
        _seenOrder.Enqueue(message.Id);
        while (_seenOrder.Count > 128)
            _seen.Remove(_seenOrder.Dequeue());
        // caps a burst of messages while loading. history replay and outgoing messages never reach the toast queue,
        // private text never hits the log -xlinka
        if (_waiting.Count >= 8)
            _waiting.Dequeue();
        _waiting.Enqueue(message);
    }

    public override void OnDestroy()
    {
        ShareInbox.Arrived -= SharesArrived;
        if (_social != null)
        {
            _social.MessageReceived -= Received;
            _social.FriendCameOnline -= CameOnline;
        }
        if (_watched != null)
        {
            _watched.UserAdded -= _onAdded;
            _watched.UserRemoved -= _onRemoved;
            _watched = null;
        }
        _waiting.Clear();
        base.OnDestroy();
    }
}
