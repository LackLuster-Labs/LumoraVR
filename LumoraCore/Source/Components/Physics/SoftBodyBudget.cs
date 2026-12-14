// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Runtime.CompilerServices;
using Logger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components;

public sealed class SoftBodyBudget
{
    private static readonly ConditionalWeakTable<World, SoftBodyBudget> Budgets = new();

    private const double BudgetMilliseconds = 2.0;

    // frames before the budget applies. the first passes pay for JIT and a fresh world is still loading everything
    private const ulong WarmupFrames = 120;

    // per-frame scale steps. down fast to catch a room filling up, up slow so a body doesn't flicker between two
    // iteration counts at the boundary
    private const float ScaleDown = 0.85f;
    private const float ScaleUp = 1.05f;
    private const float MinScale = 0.25f;

    // headroom before the scale may climb back, so it settles and doesn't hunt
    private const double RecoverFraction = 0.6;

    private ulong _frame = ulong.MaxValue;
    private ulong _framesRun;
    private double _accumulator;
    private bool _reported;

    private SoftBodyBudget() { }

    public static SoftBodyBudget? For(World? world)
        => world == null ? null : Budgets.GetValue(world, static _ => new SoftBodyBudget());

    public float IterationScale { get; private set; } = 1f;

    // wall time in ms of the last finished frame's soft bodies, summed
    public double LastFrameMilliseconds { get; private set; }

    public int LastSteppedBodies { get; private set; }

    private int _stepped;

    // called by every body that stepped. the first call of a frame closes the previous one and sets the world's scale
    // until the next
    public void Report(ulong frame, double milliseconds)
    {
        if (frame != _frame)
        {
            LastFrameMilliseconds = _accumulator;
            LastSteppedBodies = _stepped;
            _frame = frame;
            _accumulator = 0.0;
            _stepped = 0;
            _framesRun++;
            Settle();
        }

        _accumulator += milliseconds;
        _stepped++;
    }

    private void Settle()
    {
        if (_framesRun < WarmupFrames)
        {
            IterationScale = 1f;
            return;
        }

        if (LastFrameMilliseconds > BudgetMilliseconds)
        {
            IterationScale = System.Math.Max(MinScale, IterationScale * ScaleDown);
            if (!_reported && IterationScale <= MinScale)
            {
                _reported = true;
                Logger.Warn($"SoftBodyBudget: {LastSteppedBodies} soft bodies cost {LastFrameMilliseconds:F2}ms in a " +
                            $"frame (budget {BudgetMilliseconds:F2}ms). Solver iterations are scaled to the floor " +
                            $"({MinScale:F2}); reported once per world.");
            }
        }
        else if (LastFrameMilliseconds < BudgetMilliseconds * RecoverFraction && IterationScale < 1f)
        {
            IterationScale = System.Math.Min(1f, IterationScale * ScaleUp);
        }
    }
}
