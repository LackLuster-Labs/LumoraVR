// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Components;

public struct ShadowCandidate
{
    // 0 = may not hold a shadow at all
    public float Score;

    // in = holds a shadow now, out = holds one after the plan
    public bool Granted;

    // seconds on the current grant
    public float HeldSeconds;
}

// WHICH LIGHTS CAST
// a shadowed point light is six scene renders whenever anything in its range moves
// granted light keeps its shadow until a rival scores clearly higher and it has held a while. one swap per plan -xlinka
public static class ShadowBudgetPlanner
{
    // a rival has to beat the holder's score by this much to take the shadow
    public const float SwapMargin = 1.25f;

    // seconds a fresh grant can't be taken by a rival
    public const float MinHoldSeconds = 1f;

    // metres past a light's range its shadow is still worth drawing, before the user's shadow distance scale
    // past that its shadows are specks
    public const float BaseReach = 25f;

    // last plan's numbers, for the lighting tools and the profiler
    public static int LastGranted { get; private set; }
    public static int LastCandidates { get; private set; }
    public static int LastBudget { get; private set; }

    // inside range 1..2 by how close to the centre the viewer is, outside range / distance, falls like the lit
    // volumes screen size
    // brightness goes in as sqrt so a 10x light doesnt drown the rest. 0 when out of reach
    public static float Score(float distance, float range, float brightness, float reach)
    {
        if (!(brightness > 0f) || !(range > 0f))
            return 0f;
        if (distance < 0f)
            distance = 0f;
        if (distance - range > reach)
            return 0f;
        float proximity = distance <= range ? 2f - distance / range : range / distance;
        return MathF.Sqrt(brightness) * proximity;
    }

    public static int Plan(Span<ShadowCandidate> candidates, int budget)
    {
        if (budget < 0)
            budget = 0;
        int changes = 0;
        int granted = 0;
        int eligible = 0;

        for (int i = 0; i < candidates.Length; i++)
        {
            ref var c = ref candidates[i];
            if (c.Score > 0f)
                eligible++;
            if (!c.Granted)
                continue;
            if (c.Score <= 0f)
            {
                c.Granted = false;
                c.HeldSeconds = 0f;
                changes++;
            }
            else
            {
                granted++;
            }
        }

        // over budget because the budget got lowered, weakest holders go first
        while (granted > budget)
        {
            int weakest = Weakest(candidates, ignoreHold: true);
            if (weakest < 0)
                break;
            candidates[weakest].Granted = false;
            candidates[weakest].HeldSeconds = 0f;
            granted--;
            changes++;
        }

        // free slots go to the strongest waiting lights right away
        while (granted < budget)
        {
            int strongest = Strongest(candidates);
            if (strongest < 0)
                break;
            candidates[strongest].Granted = true;
            candidates[strongest].HeldSeconds = 0f;
            granted++;
            changes++;
        }

        // full, one swap max and only for a clear winner over a holder past its hold time
        if (granted > 0)
        {
            int challenger = Strongest(candidates);
            int holder = Weakest(candidates, ignoreHold: false);
            if (challenger >= 0 && holder >= 0
                && candidates[challenger].Score > candidates[holder].Score * SwapMargin)
            {
                candidates[holder].Granted = false;
                candidates[holder].HeldSeconds = 0f;
                candidates[challenger].Granted = true;
                candidates[challenger].HeldSeconds = 0f;
                changes += 2;
            }
        }

        LastGranted = granted;
        LastCandidates = eligible;
        LastBudget = budget;
        return changes;
    }

    // -1 when none
    private static int Strongest(Span<ShadowCandidate> candidates)
    {
        int best = -1;
        float bestScore = 0f;
        for (int i = 0; i < candidates.Length; i++)
        {
            ref var c = ref candidates[i];
            if (c.Granted || c.Score <= bestScore)
                continue;
            best = i;
            bestScore = c.Score;
        }
        return best;
    }

    private static int Weakest(Span<ShadowCandidate> candidates, bool ignoreHold)
    {
        int worst = -1;
        float worstScore = float.MaxValue;
        for (int i = 0; i < candidates.Length; i++)
        {
            ref var c = ref candidates[i];
            if (!c.Granted || (!ignoreHold && c.HeldSeconds < MinHoldSeconds))
                continue;
            if (c.Score < worstScore)
            {
                worst = i;
                worstScore = c.Score;
            }
        }
        return worst;
    }
}
