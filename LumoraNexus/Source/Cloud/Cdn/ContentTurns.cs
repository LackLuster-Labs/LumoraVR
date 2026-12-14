// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Lumora.Nexus.Cloud.Cdn;

// Prioritize first-visible content, then distance, per host. Refinements get limited bandwidth until initial loads finish; large downloads consume more capacity than small ones. - xlinka
public sealed class ContentTurns
{
    // weight units per host. small file 1, big one 4, so 48 small or 12 big at once
    public const int Capacity = 48;

    // lookups get their own lane, theyre a few hundred bytes each and sharing the main one made every mesh wait for
    // a whole worlds worth of them first
    public const int LookupCapacity = 24;

    // what better copies may hold while anything that shows nothing yet is still on the wire, a sliver so they keep
    // moving without eating the link. once thats done they get most of it, the rest stays free so something new
    // coming into view doesnt queue behind a wall of them
    public const int LaterShareBusy = 8;
    public const int LaterShareIdle = 32;
    public const int FinalShareIdle = 24;

    // Increase capacity on successful downloads, halve it on resets/load shedding without dropping below LeastCapacity. Recover more slowly after strain. - xlinka
    public const int StartCapacity = 16;
    public const int LeastCapacity = 16;
    private const double StrainSpacingSeconds = 0.1;

    // a ranked waiter with no rank yet sorts as this many metres away
    public const double UnknownRank = 200;

    private static readonly Dictionary<string, ContentTurns> _hosts = new(StringComparer.OrdinalIgnoreCase);

    private readonly object _lock = new();
    private readonly List<Waiter> _waiting = new();
    private int _limit;
    private long _strainedAt;
    private bool _everStrained;
    private int _earned;
    private int _used;
    private int _lookupUsed;
    private int _laterUsed;
    private int _finalUsed;
    private long _seq;

    private ContentTurns(int limit) => _limit = limit;

    public static ContentTurns For(string? host) => For(host, StartCapacity);

    public static ContentTurns For(Uri? url) => For(url?.Authority, StartCapacity);

    // a peer's files over a session, nothing there resets or sheds so it starts at full. asking for more at once
    // measured worse, the host shares its link round robin across everything asked so more asks means the near
    // stuff gets less of it
    public static ContentTurns ForSession(string key) => For(key, Capacity);

    private static ContentTurns For(string? host, int start)
    {
        host ??= string.Empty;
        lock (_hosts)
        {
            if (!_hosts.TryGetValue(host, out var turns))
                _hosts[host] = turns = new ContentTurns(start);
            return turns;
        }
    }

    // waiting on every host, read every frame by whatever sorts work by what is still coming so no locks
    public static int Waiting => Volatile.Read(ref _waitingEverywhere);
    private static int _waitingEverywhere;

    // a burst of failures counts once, every download on the wire hit the same trouble
    public void Strained()
    {
        lock (_lock)
        {
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            if (now - _strainedAt < (long)(StrainSpacingSeconds * System.Diagnostics.Stopwatch.Frequency))
                return;
            _strainedAt = now;
            _everStrained = true;
            _earned = 0;
            _limit = System.Math.Max(LeastCapacity, _limit / 2);
        }
    }

    public void Eased()
    {
        List<Waiter>? granted = null;
        lock (_lock)
        {
            if (_limit >= Capacity)
                return;
            if (_everStrained && ++_earned < _limit)
                return;
            _earned = 0;
            _limit++;
            granted = GrantLocked();
        }
        Release(granted);
    }

    private static int Weigh(long size) => size <= 0 ? 2 : size <= 64 * 1024 ? 1 : size <= 1024 * 1024 ? 2 : 4;

    private sealed class Waiter
    {
        public required ContentAsk Ask;
        public required int Weight;
        public required long Seq;
        public readonly TaskCompletionSource<Turn> Granted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public CancellationTokenRegistration Cancel;
        public double SortRank;
    }

    public Task<Turn> WaitAsync(ContentAsk ask, CancellationToken ct = default)
    {
        if (ct.IsCancellationRequested)
            return Task.FromCanceled<Turn>(ct);
        var waiter = new Waiter { Ask = ask, Weight = Weigh(ask.Size), Seq = Interlocked.Increment(ref _seq) };
        List<Waiter>? granted;
        lock (_lock)
        {
            _waiting.Add(waiter);
            Interlocked.Increment(ref _waitingEverywhere);
            granted = GrantLocked();
        }
        Release(granted);
        if (!waiter.Granted.Task.IsCompleted && ct.CanBeCanceled)
        {
            waiter.Cancel = ct.Register(static state =>
            {
                var (turns, w) = ((ContentTurns, Waiter))state!;
                bool removed;
                lock (turns._lock)
                    removed = turns._waiting.Remove(w);
                if (removed)
                {
                    Interlocked.Decrement(ref _waitingEverywhere);
                    w.Granted.TrySetCanceled();
                }
            }, (this, waiter));
        }
        return waiter.Granted.Task;
    }

    private void Done(Turn turn)
    {
        List<Waiter>? granted;
        lock (_lock)
        {
            _used -= turn.Weight;
            if (turn.Lookup)
                _lookupUsed -= turn.Weight;
            if (turn.Later)
                _laterUsed -= turn.Weight;
            if (turn.Final)
                _finalUsed -= turn.Weight;
            granted = GrantLocked();
        }
        Release(granted);
    }

    // completed outside the lock, a continuation running inline mustnt hold up the next grant
    private void Release(List<Waiter>? granted)
    {
        if (granted == null)
            return;
        foreach (var w in granted)
        {
            w.Cancel.Dispose();
            var turn = new Turn(this, w.Weight, w.Ask.Urgency);
            if (!w.Granted.TrySetResult(turn))
                turn.Dispose();
        }
    }

    // refine and final sort together so the thing next to you gets sharp before something across the map does
    private static int Class(ContentUrgency urgency) => urgency >= ContentUrgency.Refine ? 2 : (int)urgency;

    // ranks in one band count as the same distance and the smaller file goes first, more done sooner for the same
    // bytes. an unknown size sorts as a middling one
    public const double RankBand = 8;
    private const long UnknownSize = 512 * 1024;

    // better copies weigh bytes against distance instead, a megabyte counts as this many metres further away. pure
    // distance had every small picture across the map stuck behind each 4 MB one a bit nearer -xlinka
    public const double LaterMetresPerMegabyte = 12;

    private static double SortKey(Waiter w)
    {
        double rank = w.Ask.Rank?.Rank ?? UnknownRank;
        if (w.Ask.Urgency < ContentUrgency.Refine)
            return rank;
        long size = w.Ask.Size > 0 ? w.Ask.Size : UnknownSize;
        return rank + size / 1048576.0 * LaterMetresPerMegabyte;
    }

    private static int Compare(Waiter a, Waiter b)
    {
        int byUrgency = Class(a.Ask.Urgency).CompareTo(Class(b.Ask.Urgency));
        if (byUrgency != 0)
            return byUrgency;
        if (Class(a.Ask.Urgency) == 2)
        {
            int byCost = a.SortRank.CompareTo(b.SortRank);
            return byCost != 0 ? byCost : a.Seq.CompareTo(b.Seq);
        }
        int byBand = System.Math.Floor(a.SortRank / RankBand).CompareTo(System.Math.Floor(b.SortRank / RankBand));
        if (byBand != 0)
            return byBand;
        int bySize = (a.Ask.Size > 0 ? a.Ask.Size : UnknownSize).CompareTo(b.Ask.Size > 0 ? b.Ask.Size : UnknownSize);
        if (bySize != 0)
            return bySize;
        int byRank = a.SortRank.CompareTo(b.SortRank);
        return byRank != 0 ? byRank : a.Seq.CompareTo(b.Seq);
    }

    private List<Waiter>? GrantLocked()
    {
        if (_waiting.Count == 0)
            return null;
        // read once a pass, they move under us as things get nearer
        foreach (var w in _waiting)
            w.SortRank = SortKey(w);
        if (_waiting.Count > 1)
            _waiting.Sort(Compare);

        List<Waiter>? granted = null;
        for (int i = 0; i < _waiting.Count;)
        {
            var w = _waiting[i];
            var urgency = w.Ask.Urgency;
            if (urgency == ContentUrgency.Lookup)
            {
                if (_lookupUsed + w.Weight > LookupCapacity * _limit / Capacity)
                {
                    i++;
                    continue;
                }
                _lookupUsed += w.Weight;
            }
            else
            {
                if (_used - _lookupUsed + w.Weight > _limit)
                    break;
                // later ones sort last so reaching one means nothing more urgent is waiting, maybe still running
                if (urgency >= ContentUrgency.Refine)
                {
                    int room = _used - _laterUsed > 0 ? LaterShareBusy : LaterShareIdle * _limit / Capacity;
                    if (_laterUsed + w.Weight > room)
                        break;
                    // a final over its share lets a refine behind it through instead of holding the lane
                    if (urgency == ContentUrgency.Final && _finalUsed + w.Weight > FinalShareIdle)
                    {
                        i++;
                        continue;
                    }
                    _laterUsed += w.Weight;
                    if (urgency == ContentUrgency.Final)
                        _finalUsed += w.Weight;
                }
            }
            _used += w.Weight;
            _waiting.RemoveAt(i);
            Interlocked.Decrement(ref _waitingEverywhere);
            (granted ??= new List<Waiter>()).Add(w);
        }
        return granted;
    }

    public sealed class Turn : IDisposable
    {
        private ContentTurns? _owner;
        internal readonly int Weight;
        internal readonly bool Lookup;
        internal readonly bool Later;
        internal readonly bool Final;

        internal Turn(ContentTurns owner, int weight, ContentUrgency urgency)
        {
            _owner = owner;
            Weight = weight;
            Lookup = urgency == ContentUrgency.Lookup;
            Later = urgency >= ContentUrgency.Refine;
            Final = urgency == ContentUrgency.Final;
        }

        public void Dispose() => Interlocked.Exchange(ref _owner, null)?.Done(this);
    }
}
