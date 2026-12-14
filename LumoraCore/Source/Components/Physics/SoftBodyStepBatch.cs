// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Lumora.Core.Math;
using Lumora.Simulation.SoftBody;

namespace Lumora.Core.Components;

// constraint half on the pool, contact half needs world physics and stays on the world thread
// flush runs inside the same synchronous drain the bodies queued from
// SOFT BODIES MEET HERE TOO. pairs found once a frame from snapshot bounds, met between the two halves -xlinka
internal sealed class SoftBodyStepBatch
{
    private static readonly ConditionalWeakTable<World, SoftBodyStepBatch> Batches = new();

    private readonly World _world;
    private readonly List<SquishyBody> _pending = new();
    private readonly List<SquishyBody> _resting = new();
    private readonly Action _flush;
    private readonly ParticleStepScheduler _scheduler;
    private readonly SoftBodyContacts _contacts = new();
    private readonly List<(int A, int B)> _pairs = new();
    private readonly List<SquishyBody> _held = new();
    private readonly List<(int A, int H)> _heldPairs = new();
    private SquishyBody[] _running = Array.Empty<SquishyBody>();
    private int _runningCount;
    private int _substep;
    private ulong _frame = ulong.MaxValue;
    private ulong _restingFrame = ulong.MaxValue;
    private bool _scheduled;

    private SoftBodyStepBatch(World world)
    {
        _world = world;
        _flush = Flush;
        _scheduler = new ParticleStepScheduler(SolveOne);
    }

    public static SoftBodyStepBatch For(World world)
        => Batches.GetValue(world, static w => new SoftBodyStepBatch(w));

    public int LastSoftContacts { get; private set; }

    public double LastSoftContactMilliseconds { get; private set; }

    public void Enqueue(SquishyBody body, ulong frame)
    {
        // a batch left from an earlier frame means its drain never came back, flush it so those bodies aren't a frame behind
        if (_scheduled && frame != _frame && _pending.Count > 0)
            Flush();
        _frame = frame;
        if (!_pending.Contains(body))
            _pending.Add(body);
        if (!_scheduled)
        {
            _scheduled = true;
            _world.RunSynchronously(_flush);
        }
    }

    // resting body this frame, kept in case a stepping body comes near
    public void NoteResting(SquishyBody body, ulong frame)
    {
        if (frame != _restingFrame)
        {
            _resting.Clear();
            _restingFrame = frame;
        }
        _resting.Add(body);
    }

    public void Remove(SquishyBody body)
    {
        _pending.Remove(body);
        _resting.Remove(body);
    }

    private void Flush()
    {
        _scheduled = false;
        int count = _pending.Count;
        if (count == 0)
            return;
        if (_running.Length < count + _resting.Count)
            _running = new SquishyBody[System.Math.Max(count + _resting.Count, 8)];
        _pending.CopyTo(_running, 0);
        _pending.Clear();
        _runningCount = count;

        long start = Stopwatch.GetTimestamp();
        if (_restingFrame == _frame)
            PullInResting();
        _resting.Clear();
        count = _runningCount;
        FindPairs();

        int substeps = 0;
        for (int i = 0; i < count; i++)
            substeps = System.Math.Max(substeps, _running[i].BatchedSteps);
        // a world past Running gets torn down on this thread a few steps later, no pool work into it
        bool pooled = count > 1 && _world.State == World.WorldState.Running;
        int softContacts = 0;
        long softTicks = 0;
        try
        {
            for (int s = 0; s < substeps; s++)
            {
                _substep = s;
                if (pooled)
                    _scheduler.Run(count);
                else
                    for (int i = 0; i < count; i++)
                        SolveOne(i);
                if (_pairs.Count > 0 || _heldPairs.Count > 0)
                {
                    long contactStart = Stopwatch.GetTimestamp();
                    for (int p = 0; p < _pairs.Count; p++)
                    {
                        var a = _running[_pairs[p].A];
                        var b = _running[_pairs[p].B];
                        if (s < a.BatchedSteps && s < b.BatchedSteps && !a.IsDestroyed && !b.IsDestroyed)
                            softContacts += _contacts.Collide(a.Solver, b.Solver);
                    }
                    for (int p = 0; p < _heldPairs.Count; p++)
                    {
                        var a = _running[_heldPairs[p].A];
                        var h = _held[_heldPairs[p].H];
                        if (s < a.BatchedSteps && !a.IsDestroyed && !h.IsDestroyed)
                            softContacts += _contacts.Collide(a.Solver, h.Solver, bHeld: true);
                    }
                    for (int i = 0; i < count; i++)
                        _running[i].Solver.ApplyContactMoves();
                    softTicks += Stopwatch.GetTimestamp() - contactStart;
                }
                for (int i = 0; i < count; i++)
                    _running[i].ResolveBatchedStep(s);
            }
        }
        finally
        {
            LastSoftContacts = softContacts;
            LastSoftContactMilliseconds = softTicks * 1000.0 / Stopwatch.Frequency;
            // the budget is world thread wall time, so each body is charged its share of the batch, not its pool
            // thread CPU time
            double each = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency / count;
            for (int i = 0; i < count; i++)
            {
                _running[i].FinishBatchedStep(each);
                _running[i] = null!;
            }
            _runningCount = 0;
            _held.Clear();
            _heldPairs.Clear();
        }
    }

    // steps only near a fast mover, near a settling one its met held still or a creeping pile never fucking sleeps
    // every RecheckFrames it steps once anyway so lost support gets noticed -xlinka
    private const float LivelySpeed = 0.2f;
    private const ulong RecheckFrames = 15;

    private void PullInResting()
    {
        bool joined = true;
        while (joined && _resting.Count > 0)
        {
            joined = false;
            for (int r = _resting.Count - 1; r >= 0; r--)
            {
                var body = _resting[r];
                if (body.IsDestroyed || !body.TouchesSoftBodies)
                {
                    _resting.RemoveAt(r);
                    continue;
                }
                bool near = false, lively = false;
                for (int i = 0; i < _runningCount && !lively; i++)
                {
                    var other = _running[i];
                    if (!other.TouchesSoftBodies || !BoundsNear(body, other))
                        continue;
                    near = true;
                    lively = other.Solver.LastFastestSpeed > LivelySpeed;
                }
                if (!near)
                    continue;
                if (!lively && _frame - body.RestCheckedFrame < RecheckFrames)
                    continue;
                if (body.JoinStep())
                {
                    body.RestCheckedFrame = _frame;
                    _running[_runningCount++] = body;
                    joined = true;
                }
                _resting.RemoveAt(r);
            }
        }

        // resting bodies left near a stepping one are met held still
        for (int r = 0; r < _resting.Count; r++)
        {
            var body = _resting[r];
            if (body.IsDestroyed || !body.TouchesSoftBodies)
                continue;
            int held = -1;
            for (int i = 0; i < _runningCount; i++)
            {
                var other = _running[i];
                if (!other.TouchesSoftBodies || !BoundsNear(body, other))
                    continue;
                if (held < 0)
                {
                    held = _held.Count;
                    _held.Add(body);
                }
                _heldPairs.Add((i, held));
            }
        }
    }

    private void FindPairs()
    {
        _pairs.Clear();
        for (int i = 0; i < _runningCount; i++)
        {
            var a = _running[i];
            if (!a.TouchesSoftBodies)
                continue;
            for (int j = i + 1; j < _runningCount; j++)
            {
                var b = _running[j];
                if (b.TouchesSoftBodies && BoundsNear(a, b))
                    _pairs.Add((i, j));
            }
        }
    }

    // snapshot bounds of both bodies, grown by the max travel in a frame of steps plus the contact distance
    private static bool BoundsNear(SquishyBody a, SquishyBody b)
    {
        var sa = a.Solver;
        var sb = b.Solver;
        float reach = MathF.Max(sa.ParticleRadius, sb.ParticleRadius) + 2f * (sa.AverageEdgeLength + sb.AverageEdgeLength) + 0.05f;
        var ca = a.FrameBoundsCentre;
        var cb = b.FrameBoundsCentre;
        var ha = a.FrameBoundsSize * 0.5f;
        var hb = b.FrameBoundsSize * 0.5f;
        return MathF.Abs(ca.x - cb.x) <= ha.x + hb.x + reach
            && MathF.Abs(ca.y - cb.y) <= ha.y + hb.y + reach
            && MathF.Abs(ca.z - cb.z) <= ha.z + hb.z + reach;
    }

    private void SolveOne(int index) => _running[index].SolveBatchedStep(_substep);
}
