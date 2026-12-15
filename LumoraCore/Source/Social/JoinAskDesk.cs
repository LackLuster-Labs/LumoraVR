// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading.Tasks;
using Lumora.Core.Management;
using Lumora.Core.Networking.Session;
using Lumora.Nexus.Cloud.Cdn;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Social;

// friends who asked this account, plus people a guest passed on in a world it hosts or co-hosts
// ticked off the userspace update, the lists and the buttons all read from here - xlinka
public sealed class JoinAskDesk
{
    public static JoinAskDesk Current { get; } = new();

    private const int TickMs = 250;
    private const int NameRetryMs = 10_000;

    private readonly Dictionary<string, JoinAskEntry> _entries = new(StringComparer.Ordinal);
    private readonly List<JoinAskEntry> _shown = new();
    private readonly Queue<JoinAskEntry> _arrivals = new();
    private readonly ConcurrentQueue<(JoinAskEntry Entry, InviteOutcome Outcome)> _outcomes = new();
    // answered here, the host's copy takes a moment to catch up and it must not pop back meanwhile
    private readonly HashSet<string> _decided = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ProfileInfo> _people = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _peopleAskedAt = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<(string AccountId, ProfileInfo Profile)> _peopleLanded = new();
    private ISocialService? _social;
    private string? _account;
    private long _nextTick;

    // oldest first
    public IReadOnlyList<JoinAskEntry> Entries => _shown;

    public event Action? Changed;

    public JoinAskEntry? Find(string key) => _entries.GetValueOrDefault(key);

    public JoinAskEntry? FromFriend(string accountId)
    {
        foreach (var entry in _shown)
        {
            if (entry.Ask != null && string.Equals(entry.AccountId, accountId, StringComparison.Ordinal))
                return entry;
        }
        return null;
    }

    public int Waiting
    {
        get
        {
            int count = 0;
            foreach (var entry in _shown)
            {
                if (!entry.Working)
                    count++;
            }
            return count;
        }
    }

    public bool TryTakeArrival(out JoinAskEntry entry)
    {
        while (_arrivals.TryDequeue(out entry!))
        {
            if (_entries.ContainsKey(entry.Key) && !entry.Working)
                return true;
        }
        return false;
    }

    public bool TryTakeOutcome(out JoinAskEntry entry, out InviteOutcome outcome)
    {
        bool took = _outcomes.TryDequeue(out var ended);
        (entry, outcome) = ended;
        return took;
    }

    public void Tick()
    {
        var social = Engine.Current?.Social;
        if (!ReferenceEquals(social, _social) || _account != social?.SelfId)
        {
            _social = social;
            _account = social?.SelfId;
            Forget();
        }
        while (_peopleLanded.TryDequeue(out var landed))
            _people[landed.AccountId] = landed.Profile;
        long now = Environment.TickCount64;
        if (now < _nextTick || social is not { IsReady: true })
            return;
        _nextTick = now + TickMs;

        bool moved = false;
        var live = new HashSet<string>(StringComparer.Ordinal);
        foreach (var ask in social.JoinAsks)
            moved |= TakeAsk(social, ask, live);
        var worlds = Engine.Current?.WorldManager?.Worlds;
        if (worlds != null)
        {
            var waiting = new HashSet<string>(StringComparer.Ordinal);
            foreach (var world in worlds)
            {
                if (world == null || world.IsDestroyed || world.IsUserspace || world.State != World.WorldState.Running)
                    continue;
                foreach (var join in SessionInvites.WaitingFor(world))
                    moved |= TakeWaiting(social, world, join, live, waiting);
            }
            _decided.IntersectWith(waiting);
        }
        for (int i = _shown.Count - 1; i >= 0; i--)
        {
            if (live.Contains(_shown[i].Key))
                continue;
            _entries.Remove(_shown[i].Key);
            _shown.RemoveAt(i);
            moved = true;
        }
        if (moved)
            Raise();
    }

    private bool TakeAsk(ISocialService social, IncomingJoinAsk ask, HashSet<string> live)
    {
        if (!ask.Open || social.IsBlocked(ask.Info.UserId))
            return false;
        string key = "ask|" + ask.Info.Id;
        _entries.TryGetValue(key, out var entry);
        if (entry is { Working: true })
        {
            live.Add(key);
            return false;
        }
        var world = entry?.World ?? WorldOf(ask.Info.SessionId);
        // null means another game on this account has that world open, that one answers
        if (world == null)
            return false;
        if (world.IsDestroyed || world.Configuration is not { } config || config.Mature.Value)
        {
            Answer(social, ask, false);
            return false;
        }
        if (SessionInvites.UserOf(world, ask.Info.UserId) != null)
        {
            Answer(social, ask, true);
            return false;
        }
        bool invites = SessionInvites.RightOf(world, world.LocalUser).Allowed;
        if (!invites && !SessionInvites.MayPassOn(world, world.LocalUser))
        {
            Answer(social, ask, false);
            return false;
        }
        live.Add(key);
        if (entry != null)
        {
            if (entry.PassesOn == !invites)
                return false;
            entry.PassesOn = !invites;
            return true;
        }
        Add(new JoinAskEntry
        {
            Key = key,
            AccountId = ask.Info.UserId,
            World = world,
            Name = ask.Info.Username,
            NameColor = ask.Info.NameColor,
            AvatarHash = ask.Info.AvatarHash,
            AnimatedPictures = ask.Info.AnimatedPictures,
            PassesOn = !invites,
            Ask = ask,
        });
        return true;
    }

    // the line in the session only names an account, who that is comes from the service and never from the guest
    private bool TakeWaiting(ISocialService social, World world, in WaitingJoin join, HashSet<string> live, HashSet<string> waiting)
    {
        string key = "in|" + world.SessionID.Value + "|" + join.AccountId;
        waiting.Add(key);
        if (_decided.Contains(key) || social.IsBlocked(join.AccountId) || live.Contains(key))
            return false;
        if (_entries.ContainsKey(key))
        {
            live.Add(key);
            return false;
        }
        if (!_people.TryGetValue(join.AccountId, out var person))
        {
            LookUp(social, join.AccountId);
            return false;
        }
        live.Add(key);
        Add(new JoinAskEntry
        {
            Key = key,
            AccountId = join.AccountId,
            World = world,
            Name = person.Username,
            NameColor = person.NameColor,
            AvatarHash = person.AvatarHash,
            AnimatedPictures = person.AnimatedPictures,
            FriendName = SessionInvites.UserOf(world, join.ByAccountId)?.UserName.Value ?? string.Empty,
        });
        return true;
    }

    private void Add(JoinAskEntry entry)
    {
        _entries[entry.Key] = entry;
        _shown.Add(entry);
        _arrivals.Enqueue(entry);
    }

    private void LookUp(ISocialService social, string accountId)
    {
        long now = Environment.TickCount64;
        if (_peopleAskedAt.TryGetValue(accountId, out long at) && now - at < NameRetryMs)
            return;
        _peopleAskedAt[accountId] = now;
        _ = social.GetProfileAsync(accountId).ContinueWith(t =>
        {
            if (t.IsCompletedSuccessfully && t.Result is { Success: true, Data: { Username.Length: > 0 } profile })
                _peopleLanded.Enqueue((accountId, profile));
        }, TaskScheduler.Default);
    }

    private static World? WorldOf(string sessionId)
    {
        var manager = Engine.Current?.WorldManager;
        if (manager == null || string.IsNullOrEmpty(sessionId))
            return null;
        foreach (var world in manager.Worlds)
        {
            if (world != null && !world.IsDestroyed && !world.IsUserspace && world.State == World.WorldState.Running
                && string.Equals(world.SessionID.Value, sessionId, StringComparison.Ordinal))
                return world;
        }
        return null;
    }

    // false when it was answered, withdrawn or ran out already
    public bool LetIn(string key)
    {
        if (!_entries.TryGetValue(key, out var entry) || entry.Working)
            return false;
        if (entry.Ask is not { } ask)
            return Decide(entry, true);
        if (!ask.Open || _social is not { } social)
            return false;
        entry.Working = true;
        Raise();
        _ = LetInAsync(social, entry, ask);
        return true;
    }

    public bool NotNow(string key)
    {
        if (!_entries.TryGetValue(key, out var entry) || entry.Working)
            return false;
        if (entry.Ask is not { } ask)
            return Decide(entry, false);
        if (_social is { } social)
            Answer(social, ask, false);
        Drop(entry);
        return true;
    }

    private async Task LetInAsync(ISocialService social, JoinAskEntry entry, IncomingJoinAsk ask)
    {
        InviteOutcome outcome;
        try
        {
            outcome = await InviteSender.LetInAsync(entry.World, entry.AccountId, ask.Left).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            outcome = new InviteOutcome(entry.AccountId, InviteProblem.Service, ex.Message);
        }
        _outcomes.Enqueue((entry, outcome));
        Answer(social, ask, outcome.Sent);
    }

    private bool Decide(JoinAskEntry entry, bool letIn)
    {
        var world = entry.World;
        string accountId = entry.AccountId;
        _decided.Add(entry.Key);
        Drop(entry);
        if (world.IsDestroyed || world.IsDisposed)
            return false;
        world.RunSynchronously(() =>
        {
            if (!world.IsDestroyed)
                SessionInvites.Decide(world, accountId, letIn);
        });
        return true;
    }

    private static void Answer(ISocialService social, IncomingJoinAsk ask, bool invited)
        => _ = social.AnswerJoinAskAsync(ask, invited).ContinueWith(t =>
        {
            if (t.IsFaulted)
                LumoraLogger.Warn($"JoinAskDesk: an answer did not go out - {t.Exception?.GetBaseException().Message}");
        }, TaskScheduler.Default);

    private void Drop(JoinAskEntry entry)
    {
        _entries.Remove(entry.Key);
        if (_shown.Remove(entry))
            Raise();
    }

    private void Forget()
    {
        bool any = _shown.Count > 0;
        _entries.Clear();
        _shown.Clear();
        _arrivals.Clear();
        _outcomes.Clear();
        _decided.Clear();
        _people.Clear();
        _peopleAskedAt.Clear();
        if (any)
            Raise();
    }

    private void Raise()
    {
        try
        {
            Changed?.Invoke();
        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"JoinAskDesk: a listener failed: {ex.Message}");
        }
    }
}
