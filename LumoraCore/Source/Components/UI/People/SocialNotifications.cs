// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using Lumora.Core.Localization;
using Lumora.Core.Social;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

// Show one notice at a time, a few seconds apart. Group people arriving together or leaving together.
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
        double now = World.Time.TotalTime;
        var focus = Engine.Current?.WorldManager?.FocusedWorld;
        Watch(focus, now);
        TakeRoster(now);
        NameArrivals(now);
        TakeOnline();
        // a kind switched off in settings drops what it had waiting, none of it shows later
        if (!EngineSettings.NoticeJoins)
            _joined.Clear();
        if (!EngineSettings.NoticeLeaves)
            _left.Clear();
        if (!EngineSettings.NoticeFriendsOnline)
            _online.Clear();

        if (now < _nextNotice)
            return;
        if (focus?.LocalUser?.Root == null || focus.IsDestroyed)
            return;
        if (_waiting.Count > 0)
        {
            var message = _waiting.Dequeue();
            if (!ShouldShow(social, message))
                return;
            ShowMessage(focus, social!, message);
            _nextNotice = now + Spacing;
            return;
        }
        if (Announce(focus, _joined, "Social.Toast.Joined".AsLocale("{0} joined", First(_joined)),
                "Social.Toast.JoinedMany".AsLocale("{0} people joined", _joined.Count))
            || Announce(focus, _left, "Social.Toast.Left".AsLocale("{0} left", First(_left)),
                "Social.Toast.LeftMany".AsLocale("{0} people left", _left.Count))
            || Announce(focus, _online, "Social.Toast.Online".AsLocale("{0} is online", First(_online)),
                "Social.Toast.OnlineMany".AsLocale("{0} friends are online", _online.Count)))
            _nextNotice = now + Spacing;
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
        body += "\n" + "Social.Toast.OpenChat".AsLocale("Open Friends to view or reply.").Resolve();
        focus.RunSynchronously(() => FavouriteNotice.ShowLocal(focus, null, title, body));
    }

    // one name shows who, more shows the count and lists them underneath
    private static bool Announce(Lumora.Core.World focus, List<string> names, LocaleText one, LocaleText many)
    {
        if (names.Count == 0)
            return false;
        string title = names.Count == 1 ? one.Resolve() : many.Resolve();
        string body = names.Count == 1 ? string.Empty : string.Join(", ", names);
        if (body.Length > 180)
            body = body[..177] + "...";
        names.Clear();
        focus.RunSynchronously(() => FavouriteNotice.ShowLocal(focus, null, title, body));
        return true;
    }

    private static string First(List<string> names) => names.Count > 0 ? names[0] : string.Empty;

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
            if (name.Length > 0)
                AddName(_online, Short(name));
        }
    }

    private void CheckAccount()
    {
        if (_account != _social?.SelfId)
        {
            _account = _social?.SelfId;
            _waiting.Clear();
            _seen.Clear();
            _seenOrder.Clear();
            _online.Clear();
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
