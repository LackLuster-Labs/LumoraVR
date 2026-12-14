// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core;
using Lumora.Core.Math;

namespace Lumora.Fluids;

// failure gets dropped and logged once, three in 30 s bench the keeper. never a denial, that score leads toward a
// kick
// a bad keeper can still shove settled fluid round inside the bounds, worlds that care set KeeperAccess to Builders -xlinka
public sealed class FluidReportJudge
{
    public const float Tolerance = 0.03f;
    public const float BoundsMargin = 1f;
    public const double QuietSeconds = 30.0;
    public const int EntryBytes = 2 * FluidLedger.SparseEntryBytes;
    public const double LatencySeconds = 1.0;

    private readonly Queue<(double At, int Bytes)> _sent = new();
    private readonly Queue<(double At, double Litres)> _recent = new();
    private double _recentSum;
    private bool _loggedFailure;

    public FluidReportJudge(FluidLedger ledger)
    {
        Ledger = ledger;
    }

    public FluidLedger Ledger { get; }

    public FluidSystem System => Ledger.System;

    // litres known in (+) or out (-) that no accepted report has shown yet
    public double Credit { get; private set; }

    public int Passed { get; private set; }

    // totals since this judge started, known in, known out and what accepted reports changed
    public double KnownIn { get; private set; }

    public double KnownOut { get; private set; }

    public double Reported { get; private set; }

    public int Failed { get; private set; }

    public string LastFailure { get; private set; } = string.Empty;

    public void Known(double litres, double now)
    {
        if (litres == 0 || !double.IsFinite(litres))
            return;
        Credit += litres;
        if (litres > 0)
            KnownIn += litres;
        else
            KnownOut -= litres;
        _recent.Enqueue((now, Math.Abs(litres)));
        _recentSum += Math.Abs(litres);
    }

    // litres known to have moved either way over the last LatencySeconds
    public double Recent(double now)
    {
        while (_recent.Count > 0 && now - _recent.Peek().At > LatencySeconds)
            _recentSum -= _recent.Dequeue().Litres;
        if (_recent.Count == 0)
            _recentSum = 0;
        return Math.Max(0, _recentSum);
    }

    // only the latency allowance expires, the balance is conserved
    // fading a negative credit would turn tolerated excess into new authorised fluid after every quiet spell or
    // keeper change -xlinka
    public void Decay(double now) => Recent(now);

    // written cells plus known in/out that no accepted report has shown yet
    // keeper's reports aim their total at this via FluidLedger.PublishAccount
    public double ShouldHold => Ledger.ExpectedTotal() + Credit;

    // host keeping a system itself, its proposals draw on the account like an accepted report
    public void Spend(double delta)
    {
        Credit -= delta;
        Reported += delta;
    }

    // one whole report. on a pass its cells become ledger proposals and its events land in events
    public bool Judge(User sender, IReadOnlyList<FluidReportEntry> report, double now, int ledgerBytesPerSecond, List<FluidReportEntry> events)
    {
        string? why = Check(sender, report, now, ledgerBytesPerSecond, out double delta);
        if (why != null)
        {
            Failed++;
            LastFailure = why;
            if (!_loggedFailure)
            {
                _loggedFailure = true;
                Lumora.Core.Logging.Logger.Log($"Fluids: dropped a keeper report for {System.Slot?.Name?.Value ?? "a system"}: {why}.");
            }
            return false;
        }
        Passed++;
        Credit -= delta;
        Reported += delta;
        foreach (var entry in report)
        {
            if (entry.Kind == FluidReportKind.Cell)
                Ledger.Propose(entry.Payload);
            else
                events.Add(entry);
        }
        return true;
    }

    private string? Check(User sender, IReadOnlyList<FluidReportEntry> report, double now, int ledgerBytesPerSecond, out double delta)
    {
        delta = 0;
        if (sender == null || !ReferenceEquals(System.Keeper.Target, sender))
            return "the sender does not keep this system";
        ulong id = System.ReferenceID.RawValue;
        float size = Ledger.CellSize;
        var bounds = System.Bounds.Value;
        bool bounded = bounds.x > 0f || bounds.y > 0f || bounds.z > 0f;
        var centre = System.BoundsCenter.Value;
        int anchors = System.AnchorSlots.Count;
        var seen = new HashSet<(int, int, int, int)>();
        foreach (var entry in report)
        {
            if (entry.System != id)
                return "an entry for another system";
            if (entry.Kind == FluidReportKind.OriginLitres)
            {
                // attribution weights, bounded by the ledger total when read so a stale simulator overestimating
                // invents no volume -xlinka
                if (entry.Payload.x < 0 || entry.Payload.x >= System.Origins.Count || entry.Payload.y < 0)
                    return "an invalid origin amount";
            }
            if (entry.Kind != FluidReportKind.Cell)
                continue;
            var cell = entry.Payload;
            int anchor = FluidCell.Anchor(cell);
            if (anchor != FluidCell.NoAnchor)
            {
                if (anchor > anchors)
                    return "a cell keyed to an anchor slot the system does not have";
            }
            else if (bounded)
            {
                var p = FluidCell.Centre(cell, size) - centre;
                if (Math.Abs(p.x) > bounds.x * 0.5f + BoundsMargin || Math.Abs(p.y) > bounds.y * 0.5f + BoundsMargin
                    || Math.Abs(p.z) > bounds.z * 0.5f + BoundsMargin)
                    return "a cell outside the system's bounds";
            }
            var key = FluidCell.Key(cell);
            if (!seen.Add(key))
                continue;
            delta += FluidCell.Litres(cell, size) - FluidCell.Litres(Ledger.Expected(key), size);
        }

        int bytes = report.Count * EntryBytes;
        while (_sent.Count > 0 && now - _sent.Peek().At > 1.0)
            _sent.Dequeue();
        int window = bytes;
        foreach (var (_, b) in _sent)
            window += b;
        if (window > ledgerBytesPerSecond * 0.5 * 1.25 + EntryBytes)
            return "over its byte budget";
        _sent.Enqueue((now, bytes));

        // partial reports are fine both ways, from nothing changed up to everything known, with slack
        double allowed = Tolerance * Math.Max(Ledger.TotalLitres(), 0) + Ledger.CellLitres + Recent(now);
        double low = Math.Min(0, Credit) - allowed;
        double high = Math.Max(0, Credit) + allowed;
        if (delta < low || delta > high)
            return $"{delta:0.000} L changed against {Credit:0.000} L known";
        return null;
    }
}
