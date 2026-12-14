// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core;
using Lumora.Core.Math;

namespace Lumora.Fluids;

// 4 Hz while awake, largest near diffs first, Moving 1/s, skip under 2% settled, 10% Moving unless kind changed
// cells only change in place. emptied stays at fill 0 on the free list, new cells take a free index first
// grow by 64 goes in its own send with values in the tail, grow plus value write sends the whole bloody array, about
// 29 KB
// origins are per session, restart on first sight, loaded cells' indices read as the world's until rewritten -xlinka
public sealed class FluidLedger
{
    public const float SettledThreshold = 0.02f;
    public const float MovingThreshold = 0.10f;
    public const int GrowBy = 64;
    public const int MinGrowBy = 16;
    public const int RefillBelow = 16;
    public const double MovingInterval = 1.0;
    // sparse entry = a 7-bit index, 2 bytes past 127, plus the 16 bytes of the int4
    public const int SparseEntryBytes = 18;
    public const int AppendEntryBytes = 16;
    public const int MaxOrigins = 255;
    public const int OriginScript = 1 << 24;
    public const int OriginFading = 1 << 25;
    public const int OriginMeasured = 1 << 26;
    // standalone and Low simulate at 1.6 x the High spacing, the coarsest any keeper runs
    public const float CoarsestSpacingScale = 1.6f;
    // s. a cell the host wrote itself like a spawn fill or judged report cant be emptied by a keeper's bins for this
    // long, gives the keeper's sim time to reseed it
    public const double ForeignHold = 2.0;
    public const int AccountPublished = 1;
    public const double AccountInterval = 0.25;
    // account gets rewritten once it moved by this share of itself or a millilitre
    public const double AccountStep = 0.0005;

    private readonly Dictionary<(int, int, int, int), int> _index = new();
    private readonly Stack<int> _free = new();
    private readonly Dictionary<(int, int, int, int), int4> _want = new();
    private readonly Dictionary<int, double> _movingWrittenAt = new();
    private readonly List<((int, int, int, int) Key, int4 Cell, float Score, int Index)> _candidates = new();
    private readonly HashSet<int> _staleOrigins = new();
    private readonly Dictionary<(int, int, int, int), double> _foreignAt = new();
    private readonly FluidLedgerRule? _rule;
    private int _indexedCount = -1;
    private double _tokens;
    private int _growBy = GrowBy;
    private double _lastPass = double.NaN;
    private double _accountAt = double.NegativeInfinity;
    private bool _originsReset;

    public FluidLedger(FluidSystem system, FluidLedgerRule? rule = null)
    {
        System = system;
        _rule = rule;
    }

    public FluidSystem System { get; }

    public World World => System.World;

    public float CellSize => CellSizeOf(System);

    public double CellLitres => FluidCell.CellLitres(CellSize);

    // sends this mirror made, for bandwidth checks
    public long BytesWritten { get; private set; }

    public int CellsWritten { get; private set; }

    public int Grows { get; private set; }

    public int Pending => _want.Count;

    public int FreeCount => _free.Count;

    // same cap the tiers use, MaxSpacing or the thinnest spawn volume's depth over 3 when thats 0
    public static float LedgerSpacingOf(FluidSystem system)
    {
        float spacing = system.HighSpacing * CoarsestSpacingScale;
        float max = system.EffectiveMaxSpacing;
        if (max > 0f && spacing > max)
            spacing = max;
        return Math.Max(spacing, 0.002f);
    }

    public static float CellSizeOf(FluidSystem system)
    {
        float size = system.CellSize.Value;
        return size > 0f ? size : 3f * LedgerSpacingOf(system);
    }

    // anchor index a in 1..255 = AnchorSlots entry a - 1, a packed RefID
    // null for the system's own space 0, an index past the list or a gone slot. any machine
    public static Slot? AnchorSlotOf(FluidSystem system, int anchor)
    {
        if (system == null || anchor <= FluidCell.NoAnchor || system.World == null)
            return null;
        var slots = system.AnchorSlots;
        if (anchor - 1 >= slots.Count)
            return null;
        var packed = slots[anchor - 1];
        ulong id = FluidRings.Join(packed.x, packed.y);
        if (id == 0)
            return null;
        return system.World.ReferenceController.GetObjectOrNull(new RefID(id)) is Slot { IsDestroyed: false } slot ? slot : null;
    }

    // anchor slot, else the system's own slot
    public static Slot? SpaceOf(FluidSystem system, int4 cell)
        => FluidCell.Anchor(cell) == FluidCell.NoAnchor ? system?.Slot : AnchorSlotOf(system!, FluidCell.Anchor(cell));

    // cells the host wrote itself, spawn fill or judged report, in the last ForeignHold seconds by key
    public bool WroteOnItsOwn((int, int, int, int) key) => _foreignAt.TryGetValue(key, out double at) && World.Time.TotalTime - at < ForeignHold;

    // cell value once its pending proposal is written
    public int4 Expected((int, int, int, int) key)
    {
        if (_want.TryGetValue(key, out var want))
            return want;
        return _index.TryGetValue(key, out int i) && i < System.Cells.Count ? System.Cells[i] : default;
    }

    public bool TryGetIndex((int, int, int, int) key, out int index)
    {
        Reindex();
        return _index.TryGetValue(key, out index);
    }

    public void Propose(int4 cell)
    {
        _foreignAt[FluidCell.Key(cell)] = World.Time.TotalTime;
        Want(cell);
    }

    private void Want(int4 cell)
    {
        Reindex();
        var key = FluidCell.Key(cell);
        if (FluidCell.Fill(cell) == 0 && !_index.ContainsKey(key))
        {
            _want.Remove(key);
            return;
        }
        _want[key] = cell;
    }

    // complete bin sets only. every cell in it is proposed, and every ledger cell it lacks is proposed empty
    // except cells the host wrote itself a moment ago, the keeper may not have reseeded them yet
    public void ProposeComplete(ReadOnlySpan<int4> cells, int anchor = FluidCell.NoAnchor)
    {
        Reindex();
        double now = World.Time.TotalTime;
        var seen = new HashSet<(int, int, int, int)>();
        foreach (var cell in cells)
        {
            Want(cell);
            seen.Add(FluidCell.Key(cell));
        }
        foreach (var (key, index) in _index)
        {
            if (key.Item4 != anchor || seen.Contains(key))
                continue;
            if (_foreignAt.TryGetValue(key, out double at) && now - at < ForeignHold)
                continue;
            var current = System.Cells[index];
            if (FluidCell.Fill(current) > 0)
                _want[key] = FluidCell.WithFill(current, 0);
        }
    }

    public void ClearPending() => _want.Clear();

    // people = world positions. returns bytes put on the wire
    public int Pass(double now, int bytesPerSecond, IReadOnlyList<float3>? people = null)
    {
        Reindex();
        double rate = Math.Max(256, bytesPerSecond);
        // at most a quarter second saved up so no second carries more than 1.25 x the rate
        // a grow goes out whole so it takes as many cells as that allows, MinGrowBy..GrowBy
        double cap = Math.Max(rate * 0.25, 4 + MinGrowBy * AppendEntryBytes);
        _growBy = Math.Clamp((int)((cap - 4) / AppendEntryBytes), MinGrowBy, GrowBy);
        if (double.IsNaN(_lastPass))
            _tokens = cap;
        else
            _tokens = Math.Min(cap, _tokens + rate * Math.Max(0, now - _lastPass));
        _lastPass = now;
        if (_foreignAt.Count > 0)
        {
            List<(int, int, int, int)>? old = null;
            foreach (var (key, at) in _foreignAt)
                if (now - at >= ForeignHold)
                    (old ??= new()).Add(key);
            if (old != null)
                foreach (var key in old)
                    _foreignAt.Remove(key);
        }
        if (_want.Count == 0)
            return 0;
        // a grow goes out alone, so does the value pass after it
        // no session means nothing sends and nothing clears the dirty mark so the next grow waits forever, lovely
        if (System.Cells.IsSyncDirty && World.Session != null)
            return 0;

        Gather(now, people);
        if (_candidates.Count == 0)
            return 0;

        int fresh = 0;
        foreach (var c in _candidates)
            if (c.Index < 0)
                fresh++;
        int spent;
        using (World.DataModelPermissions?.EnterSystemBypass())
        {
            spent = fresh > _free.Count || (fresh > 0 && _free.Count < RefillBelow)
                ? Grow()
                : WriteValues();
        }
        if (spent > 0)
            _rule?.Close(System);
        return spent;
    }

    private void Gather(double now, IReadOnlyList<float3>? people)
    {
        _candidates.Clear();
        var cells = System.Cells;
        float size = CellSize;
        var drop = new List<(int, int, int, int)>();
        foreach (var (key, want) in _want)
        {
            int index = _index.TryGetValue(key, out int i) ? i : -1;
            float diff;
            if (index >= 0)
            {
                var current = cells[index];
                bool moving = FluidCell.IsMoving(current) || FluidCell.IsMoving(want);
                diff = Math.Abs(FluidCell.Fill(want) - FluidCell.Fill(current)) / (float)FluidCell.FillMax;
                bool kindChanged = !FluidCell.SameKind(want, current) && (FluidCell.Fill(want) > 0 || FluidCell.Fill(current) > 0);
                if (!kindChanged && diff <= (moving ? MovingThreshold : SettledThreshold))
                {
                    // the keeper already accounted for this proposal. keep a small unwritten remainder, dropping it
                    // changes the account with no liquid moving -xlinka
                    if (current == want)
                        drop.Add(key);
                    continue;
                }
                if (moving && _movingWrittenAt.TryGetValue(index, out double at) && now - at < MovingInterval)
                    continue;
                if (kindChanged)
                    diff = Math.Max(diff, 1f);
            }
            else
            {
                if (FluidCell.Fill(want) == 0)
                {
                    drop.Add(key);
                    continue;
                }
                diff = FluidCell.Fill(want) / (float)FluidCell.FillMax;
            }
            float distance = NearestPerson(want, size, people);
            _candidates.Add((key, want, diff / (1f + distance), index));
        }
        foreach (var key in drop)
            _want.Remove(key);
        _candidates.Sort(static (a, b) => b.Score.CompareTo(a.Score));
    }

    private float NearestPerson(int4 cell, float size, IReadOnlyList<float3>? people)
    {
        if (people == null || people.Count == 0 || FluidCell.Anchor(cell) != FluidCell.NoAnchor || System.Slot == null)
            return 0f;
        var centre = System.Slot.LocalPointToGlobal(FluidCell.Centre(cell, size));
        float best = float.MaxValue;
        foreach (var p in people)
            best = Math.Min(best, float3.Distance(p, centre));
        return best;
    }

    private int Grow()
    {
        int cost = 4 + _growBy * AppendEntryBytes;
        if (_tokens < cost)
            return 0;
        var cells = System.Cells;
        int start = cells.Count;
        var tail = new int4[_growBy];
        int used = 0;
        var placed = new List<((int, int, int, int) Key, int Index)>();
        foreach (var c in _candidates)
        {
            if (c.Index >= 0 || used >= _growBy)
                continue;
            tail[used] = c.Cell;
            placed.Add((c.Key, start + used));
            used++;
        }
        cells.AddRange(tail);
        if (System.MixColours.Value)
            GrowTints(start + _growBy);
        foreach (var (key, index) in placed)
        {
            _index[key] = index;
            _want.Remove(key);
        }
        for (int i = _growBy - 1; i >= used; i--)
            _free.Push(start + i);
        _indexedCount = cells.Count;
        _tokens -= cost;
        Grows++;
        CellsWritten += used;
        BytesWritten += cost;
        return cost;
    }

    private void GrowTints(int length)
    {
        var tints = System.CellTint;
        if (tints.Count < length)
            tints.AddRange(new int[length - tints.Count]);
    }

    private int WriteValues()
    {
        var cells = System.Cells;
        int spent = 0;
        foreach (var c in _candidates)
        {
            if (_tokens < SparseEntryBytes)
                break;
            int index = c.Index;
            if (index < 0)
            {
                if (_free.Count == 0)
                    continue;
                index = _free.Pop();
                _index[c.Key] = index;
            }
            cells[index] = c.Cell;
            if (FluidCell.Fill(c.Cell) == 0)
            {
                _index.Remove(c.Key);
                _free.Push(index);
                _movingWrittenAt.Remove(index);
            }
            else if (FluidCell.IsMoving(c.Cell))
            {
                _movingWrittenAt[index] = _lastPass;
            }
            _want.Remove(c.Key);
            _tokens -= SparseEntryBytes;
            spent += SparseEntryBytes;
            CellsWritten++;
        }
        BytesWritten += spent;
        return spent;
    }

    // rebuilt whenever Cells changed length behind this mirror, a load or the creator's writes in its window
    // after that the host is the only writer and keeps the index itself
    public void Reindex(bool force = false)
    {
        var cells = System.Cells;
        if (!force && cells.Count == _indexedCount)
            return;
        _index.Clear();
        _free.Clear();
        for (int i = cells.Count - 1; i >= 0; i--)
        {
            var cell = cells[i];
            if (FluidCell.Fill(cell) == 0)
                _free.Push(i);
            else
                _index[FluidCell.Key(cell)] = i;
        }
        _indexedCount = cells.Count;
    }

    // TOTALS

    // total once every pending proposal is written
    public double ExpectedTotal()
    {
        Reindex();
        double total = 0;
        float size = CellSize;
        var cells = System.Cells;
        for (int i = 0; i < cells.Count; i++)
            total += FluidCell.Litres(cells[i], size);
        foreach (var (key, want) in _want)
        {
            total += FluidCell.Litres(want, size);
            if (_index.TryGetValue(key, out int i) && i < cells.Count)
                total -= FluidCell.Litres(cells[i], size);
        }
        return total;
    }

    public void ExpectedCells(Dictionary<(int, int, int, int), int4> output)
    {
        Reindex();
        output.Clear();
        foreach (var cell in System.Cells)
            if (FluidCell.Fill(cell) > 0)
                output[FluidCell.Key(cell)] = cell;
        foreach (var (key, want) in _want)
        {
            if (FluidCell.Fill(want) > 0)
                output[key] = want;
            else
                output.Remove(key);
        }
    }

    public bool AccountDue(double now) => now - _accountAt >= AccountInterval;

    // Origins[0] w = millilitres, z = AccountPublished, x/y = measured world-origin amount and marker
    // moves with known flows only never a keeper's report, so a keeper's gain or loss cant reach the ledger
    // written on change, at most AccountInterval apart
    public int PublishAccount(double litres, double now)
    {
        if (!World.IsAuthority || now - _accountAt < AccountInterval || double.IsNaN(litres))
            return 0;
        var origins = System.Origins;
        int ml = (int)Math.Clamp(Math.Round(litres * 1000.0), 0, int.MaxValue);
        if (origins.Count > 0)
        {
            var was = origins[0];
            if (was.z == AccountPublished && Math.Abs(was.w - ml) < Math.Max(1, (int)(ml * AccountStep)))
                return 0;
        }
        _accountAt = now;
        using (World.DataModelPermissions?.EnterSystemBypass())
        {
            var first = origins.Count > 0 ? origins[0] : default;
            var entry = new int4(first.x, first.y, AccountPublished, ml);
            if (origins.Count == 0)
                origins.Add(entry);
            else
                origins[0] = entry;
        }
        AccountWrites++;
        BytesWritten += SparseEntryBytes;
        return SparseEntryBytes;
    }

    // any machine, the host's last published account in litres
    public static bool TryAccount(FluidSystem? system, out double litres)
    {
        litres = 0;
        var origins = system?.Origins;
        if (origins == null || origins.Count == 0)
            return false;
        var entry = origins[0];
        if (entry.z != AccountPublished)
            return false;
        litres = entry.w / 1000.0;
        return true;
    }

    public int AccountWrites { get; private set; }

    public double TotalLitres()
    {
        double total = 0;
        float size = CellSize;
        foreach (var cell in System.Cells)
            total += FluidCell.Litres(cell, size);
        return total;
    }

    public double LitresIn(float3 localCentre, float radius)
    {
        double total = 0;
        float size = CellSize;
        float r2 = radius * radius;
        foreach (var cell in System.Cells)
        {
            if (FluidCell.Fill(cell) == 0 || FluidCell.Anchor(cell) != FluidCell.NoAnchor)
                continue;
            if (float3.DistanceSquared(FluidCell.Centre(cell, size), localCentre) <= r2)
                total += FluidCell.Litres(cell, size);
        }
        return total;
    }

    // litres inside a shape on a slot like a sensor's, counted from cell centres
    public double LitresIn(Slot space, FluidShape shape, float3 size)
    {
        if (space == null || System.Slot == null)
            return 0;
        double total = 0;
        float cellSize = CellSize;
        foreach (var cell in System.Cells)
        {
            if (FluidCell.Fill(cell) == 0 || FluidCell.Anchor(cell) != FluidCell.NoAnchor)
                continue;
            var global = System.Slot.LocalPointToGlobal(FluidCell.Centre(cell, cellSize));
            if (FluidSpawnFill.Inside(shape, size, space.GlobalPointToLocal(global)))
                total += FluidCell.Litres(cell, cellSize);
        }
        return total;
    }

    // keeper bins each origin separately even in a mixed cell so keep those amounts on the origin, dont charge every
    // mixed cell to its largest share
    // origins without a sample still use cells -xlinka
    public void PublishOrigin(int origin, double litres)
    {
        var origins = System.Origins;
        if (!World.IsAuthority || origin < 0 || origin >= origins.Count || !double.IsFinite(litres))
            return;
        var entry = origins[origin];
        int ml = (int)Math.Clamp(Math.Round(litres * 1000.0), 0, int.MaxValue);
        // world origin has no user or pour number, so its spare words hold the measured amount. w stays the conserved
        // whole-system account
        // a pour that disappears must not turn into authored fluid -xlinka
        if (origin == 0)
        {
            if (entry.y == OriginMeasured && entry.x == ml)
                return;
            using (World.DataModelPermissions?.EnterSystemBypass())
                origins[0] = new int4(ml, OriginMeasured, entry.z, entry.w);
            BytesWritten += SparseEntryBytes;
            return;
        }
        if ((entry.z & OriginMeasured) != 0 && entry.w == ml)
            return;
        using (World.DataModelPermissions?.EnterSystemBypass())
            origins[origin] = new int4(entry.x, entry.y, entry.z | OriginMeasured, ml);
        BytesWritten += SparseEntryBytes;
    }

    // litres per origin index, stale origins count as the world's
    public void OriginLitres(Dictionary<int, double> output)
    {
        output.Clear();
        float size = CellSize;
        foreach (var cell in System.Cells)
        {
            int fill = FluidCell.Fill(cell);
            if (fill == 0)
                continue;
            int origin = OriginOf(cell);
            output[origin] = output.GetValueOrDefault(origin) + FluidCell.Litres(cell, size);
        }
        double total = 0;
        foreach (double litres in output.Values)
            total += litres;
        double measured = 0;
        if (System.Origins.Count > 0 && System.Origins[0].y == OriginMeasured)
            output[0] = Math.Max(0, System.Origins[0].x) * 0.001;
        measured += output.GetValueOrDefault(0);
        for (int origin = 1; origin < System.Origins.Count; origin++)
        {
            var entry = System.Origins[origin];
            if (!_staleOrigins.Contains(origin) && (entry.z & OriginMeasured) != 0)
                output[origin] = Math.Max(0, entry.w) * 0.001;
            measured += output.GetValueOrDefault(origin);
        }
        // reports and cells arrive over several frames so attribution cant mint extra volume in the meantime -xlinka
        if (measured > total && measured > 0)
            for (int origin = 0; origin < System.Origins.Count; origin++)
                if (output.TryGetValue(origin, out double litres))
                    output[origin] = litres * total / measured;
    }

    public int OriginOf(int4 cell)
    {
        int origin = FluidCell.Origin(cell);
        return _staleOrigins.Contains(origin) ? 0 : origin;
    }

    // ORIGINS (host)

    // per session reset, index 0 = world, origins carried by loaded cells are stale
    public void ResetOrigins()
    {
        if (_originsReset)
            return;
        _originsReset = true;
        _staleOrigins.Clear();
        foreach (var cell in System.Cells)
        {
            int origin = FluidCell.Origin(cell);
            if (origin != 0 && FluidCell.Fill(cell) > 0)
                _staleOrigins.Add(origin);
        }
        using (World.DataModelPermissions?.EnterSystemBypass())
        {
            var origins = System.Origins;
            // the world's entry keeps the account
            var first = origins.Count > 0 && origins[0].z == AccountPublished ? origins[0] : default;
            if (origins.Count != 1 || origins[0] != first)
            {
                origins.Clear();
                origins.Add(first);
            }
        }
    }

    public int OriginCount => System.Origins.Count;

    public int4 OriginEntry(int index) => index > 0 && index < System.Origins.Count ? System.Origins[index] : default;

    public static ulong OriginUser(int4 entry) => FluidRings.Join(entry.x, entry.y);

    public static int OriginNumber(int4 entry) => entry.z & 0xFFFFFF;

    public static bool OriginIsScript(int4 entry) => (entry.z & OriginScript) != 0;

    // any machine, reads the pour's origin off the replicated table. -1 until the host makes it
    public static int OriginIn(FluidSystem system, ulong user, int number)
    {
        var origins = system.Origins;
        for (int i = 1; i < origins.Count; i++)
        {
            var e = origins[i];
            if (OriginUser(e) == user && OriginNumber(e) == (number & 0xFFFFFF))
                return i;
        }
        return -1;
    }

    public int FindOrigin(ulong user, int number)
    {
        var origins = System.Origins;
        for (int i = 1; i < origins.Count; i++)
        {
            var e = origins[i];
            if (OriginUser(e) == user && OriginNumber(e) == (number & 0xFFFFFF) && !_staleOrigins.Contains(i))
                return i;
        }
        return -1;
    }

    // made on first use, 0 = the world when the table is full
    public int OriginFor(ulong user, int number, bool script = false)
    {
        ResetOrigins();
        int found = FindOrigin(user, number);
        if (found > 0)
            return found;
        var origins = System.Origins;
        var entry = new int4(FluidRings.Low(user), FluidRings.High(user), (number & 0xFFFFFF) | (script ? OriginScript : 0), 0);
        using (World.DataModelPermissions?.EnterSystemBypass())
        {
            for (int i = 1; i < origins.Count; i++)
            {
                if (origins[i] == default && !_staleOrigins.Contains(i) && !InUse(i))
                {
                    origins[i] = entry;
                    return i;
                }
            }
            if (origins.Count >= MaxOrigins)
                return 0;
            while (_staleOrigins.Contains(origins.Count))
                origins.Add(default);
            if (origins.Count >= MaxOrigins)
                return 0;
            origins.Add(entry);
            return origins.Count - 1;
        }
    }

    private bool InUse(int origin)
    {
        foreach (var cell in System.Cells)
            if (FluidCell.Fill(cell) > 0 && FluidCell.Origin(cell) == origin)
                return true;
        return false;
    }

    public void MarkOriginFading(int origin)
    {
        var origins = System.Origins;
        if (origin <= 0 || origin >= origins.Count)
            return;
        var e = origins[origin];
        if ((e.z & OriginFading) != 0)
            return;
        using (World.DataModelPermissions?.EnterSystemBypass())
            origins[origin] = new int4(e.x, e.y, e.z | OriginFading, e.w);
    }
}
