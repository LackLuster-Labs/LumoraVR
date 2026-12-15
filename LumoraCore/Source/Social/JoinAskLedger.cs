// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Social;

// asks to be let in, both ways. written on the update, whole collections swapped so any thread can read
internal sealed class JoinAskLedger
{
    public static readonly TimeSpan AskedFor = TimeSpan.FromSeconds(60);
    // how long a refusal from the service itself shows as Failed before asking again is possible
    private const int TurnedAwaySeconds = 60;

    private sealed record Own(string Id, string SessionId, long AskedAt, long EndsAt, long AgainAt, bool Over, ChatMessageInfo? Invite);

    private volatile IReadOnlyDictionary<string, Own> _own = new Dictionary<string, Own>();
    private volatile IReadOnlyList<IncomingJoinAsk> _incoming = Array.Empty<IncomingJoinAsk>();

    public IReadOnlyList<IncomingJoinAsk> Incoming => _incoming;

    private static long Now => Environment.TickCount64;

    public void Clear()
    {
        _own = new Dictionary<string, Own>();
        _incoming = Array.Empty<IncomingJoinAsk>();
    }

    // an ask only counts for the session it was made for
    public JoinAskPhase PhaseOf(string friendId, string? sessionId)
    {
        if (!_own.TryGetValue(friendId, out var own) || !string.Equals(own.SessionId, sessionId, StringComparison.Ordinal))
            return JoinAskPhase.None;
        if (Stands(own.Invite))
            return JoinAskPhase.Invited;
        long now = Now;
        if (!own.Over && now < own.EndsAt)
            return now - own.AskedAt < AskedFor.TotalMilliseconds ? JoinAskPhase.Asked : JoinAskPhase.Waiting;
        return now < own.AgainAt ? JoinAskPhase.Failed : JoinAskPhase.None;
    }

    public ChatMessageInfo? InviteFrom(string friendId, string? sessionId)
        => _own.TryGetValue(friendId, out var own) && string.Equals(own.SessionId, sessionId, StringComparison.Ordinal) && Stands(own.Invite)
            ? own.Invite
            : null;

    private static bool Stands(ChatMessageInfo? invite)
        => invite != null && (invite.ClaimableUntil is not DateTime until || until.ToUniversalTime() > DateTime.UtcNow);

    // shows as asked straight away, the service fills in the real id and times after
    public void Begin(string friendId, string sessionId, int seconds)
        => Put(friendId, new Own(string.Empty, sessionId, Now, Now + seconds * 1000L, Now + seconds * 1000L, false, null));

    public void Asked(JoinAskInfo ask)
    {
        long now = Now;
        var invite = _own.TryGetValue(ask.UserId, out var had) && had.SessionId == ask.SessionId ? had.Invite : null;
        Put(ask.UserId, new Own(ask.Id, ask.SessionId, now - ask.SecondsOld * 1000L, now + ask.SecondsLeft * 1000L,
            now + ask.AgainSeconds * 1000L, false, invite));
    }

    public void TurnedAway(string friendId, bool tooSoon)
    {
        if (!tooSoon)
            Put(friendId, null);
        else if (_own.TryGetValue(friendId, out var own))
            Put(friendId, own with { Over = true, AgainAt = Now + TurnedAwaySeconds * 1000L });
    }

    public bool TakeIncoming(JoinAskInfo ask)
    {
        if (ask == null || string.IsNullOrEmpty(ask.Id) || string.IsNullOrEmpty(ask.UserId) || ask.SecondsLeft <= 0)
            return false;
        var list = new List<IncomingJoinAsk>(_incoming.Count + 1) { new(ask, Now + ask.SecondsLeft * 1000L) };
        foreach (var held in _incoming)
        {
            if (held.Info.Id == ask.Id)
                return false;
            // one open ask per friend, a newer one replaces it
            if (held.Open && held.Info.UserId != ask.UserId)
                list.Add(held);
        }
        _incoming = list.AsReadOnly();
        return true;
    }

    public bool DropIncoming(string askId)
    {
        var list = new List<IncomingJoinAsk>(_incoming);
        if (list.RemoveAll(ask => ask.Info.Id == askId) == 0)
            return false;
        _incoming = list.AsReadOnly();
        return true;
    }

    public bool Closed(JoinAskClosedInfo closed)
    {
        if (closed == null || string.IsNullOrEmpty(closed.Id))
            return false;
        bool moved = DropIncoming(closed.Id);
        if (!_own.TryGetValue(closed.UserId ?? string.Empty, out var own) || own.Id != closed.Id || own.Over)
            return moved;
        // the service sends the invite before the answer, so when none has shown up by now there is nothing to wait for
        if (closed.Invited && own.Invite == null)
            Put(closed.UserId!, null);
        else
            Put(closed.UserId!, own with { Over = true, AgainAt = Now + closed.AgainSeconds * 1000L });
        return true;
    }

    public bool Invited(ChatMessageInfo message)
    {
        if (message.Invite == null || !_own.TryGetValue(message.SenderId, out var own) || own.SessionId != message.Invite.SessionId)
            return false;
        Put(message.SenderId, own with { Over = true, Invite = message });
        return true;
    }

    public bool InviteGone(string messageId)
    {
        foreach (var (friendId, own) in _own)
        {
            if (own.Invite?.Id != messageId)
                continue;
            Put(friendId, null);
            return true;
        }
        return false;
    }

    public bool Forget(string userId)
    {
        bool moved = _own.ContainsKey(userId);
        if (moved)
            Put(userId, null);
        var list = new List<IncomingJoinAsk>(_incoming);
        if (list.RemoveAll(ask => ask.Info.UserId == userId) > 0)
        {
            _incoming = list.AsReadOnly();
            moved = true;
        }
        return moved;
    }

    // the services full list after a reconnect, an ask of ours missing from it ended while we were offline
    public void Replace(IReadOnlyList<JoinAskInfo> all)
    {
        var known = new HashSet<string>(StringComparer.Ordinal);
        foreach (var ask in all)
            known.Add(ask.Id);
        var own = new Dictionary<string, Own>(_own, StringComparer.Ordinal);
        foreach (var (friendId, held) in _own)
        {
            if (!held.Over && held.Id.Length > 0 && !known.Contains(held.Id))
                own.Remove(friendId);
        }
        _own = own;
        var incoming = new List<IncomingJoinAsk>(_incoming);
        incoming.RemoveAll(ask => !known.Contains(ask.Info.Id));
        _incoming = incoming.AsReadOnly();
        for (int i = all.Count - 1; i >= 0; i--)
        {
            if (all[i].Incoming)
                TakeIncoming(all[i]);
            else
                Asked(all[i]);
        }
    }

    private void Put(string friendId, Own? own)
    {
        var next = new Dictionary<string, Own>(_own, StringComparer.Ordinal);
        if (own == null)
            next.Remove(friendId);
        else
            next[friendId] = own;
        _own = next;
    }
}
