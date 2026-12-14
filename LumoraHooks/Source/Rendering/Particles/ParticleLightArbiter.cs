// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;
using Lumora.Simulation.Particles.Modules;

namespace Lumora.Godot.Hooks.Particles;

public struct ArbitratedLight
{
    public bool InUse;
    public uint Key;
    public float3 Position;
    public colorHDR Color;
    public float Intensity;
    public float Range;
    public float Rank;

    public ParticleLightKind Kind;

    // spot only, unit, simulation space, and degrees from the cones axis to its edge
    public float3 Direction;
    public float SpotAngle;

    // 0..1 over RampSeconds
    public float Ramp;

    // 0 or 1. a slot fading out sits at 0 with Ramp still falling
    public float Target;

    // candidate that beat the current light, waits for the fade out to finish
    public bool HasPending;
    public ParticleLightCandidate Pending;

    // seconds this slot's key has been missing from the candidate list
    public float Missing;
}

public sealed class ParticleLightArbiter
{
    // a challenger must beat the current light by this factor to take its slot
    public const float ChallengeMargin = 1.25f;

    // seconds, fade in or out
    public const float RampSeconds = 0.1f;

    // not zero, compaction shifts a live particle off the EveryNth stride for a frame and fading on a miss shimmers
    // like shit -xlinka
    public const float GraceSeconds = 0.06f;

    private ArbitratedLight[] _lights = System.Array.Empty<ArbitratedLight>();
    private bool[] _claimed = System.Array.Empty<bool>();
    private int _capacity;

    // entries past this are untouched, don't read them
    public int Capacity => _capacity;

    public ArbitratedLight[] Lights => _lights;

    public float EffectiveIntensity(int index) => _lights[index].Intensity * _lights[index].Ramp;

    public bool IsLit(int index) => _lights[index].InUse && _lights[index].Ramp > 1e-4f;

    public int LitCount
    {
        get
        {
            int n = 0;
            for (int i = 0; i < _capacity; i++)
            {
                if (IsLit(i))
                    n++;
            }
            return n;
        }
    }

    // all slots go dark and stay dark. for leaving view distance, the sim stops stepping out there so a light left on
    // would just sit frozen
    public void Extinguish()
    {
        for (int i = 0; i < _capacity; i++)
        {
            _lights[i].Target = 0f;
            _lights[i].HasPending = false;
        }
    }

    public void Clear()
    {
        for (int i = 0; i < _capacity; i++)
            _lights[i] = default;
    }

    public void Update(ReadOnlySpan<ParticleLightCandidate> candidates, int candidateCount, int budget, float deltaTime, bool visible)
    {
        budget = System.Math.Clamp(budget, 0, ParticleLighting.CandidateLimit);
        if (!visible)
            budget = 0;

        int count = System.Math.Clamp(candidateCount, 0, candidates.Length);
        EnsureCapacity(budget);
        EnsureClaims(count);
        for (int i = 0; i < count; i++)
            _claimed[i] = false;

        // past the budget fades out however good it is. the budget shrinks when MaxLights drops or the candidate list runs dry
        for (int i = budget; i < _capacity; i++)
        {
            _lights[i].Target = 0f;
            _lights[i].HasPending = false;
        }

        RefreshIncumbents(candidates, count, budget, deltaTime);
        FillFreeSlots(candidates, count, budget);
        Challenge(candidates, count, budget);
        Advance(deltaTime);
    }

    private void RefreshIncumbents(ReadOnlySpan<ParticleLightCandidate> candidates, int count, int budget, float deltaTime)
    {
        for (int i = 0; i < budget; i++)
        {
            ref var light = ref _lights[i];
            if (!light.InUse || light.HasPending)
                continue;

            int match = -1;
            for (int c = 0; c < count; c++)
            {
                if (_claimed[c] || candidates[c].Key != light.Key)
                    continue;
                match = c;
                break;
            }

            if (match < 0)
            {
                light.Rank = 0f;
                light.Missing += deltaTime;
                if (light.Missing >= GraceSeconds)
                    light.Target = 0f;
                continue;
            }

            _claimed[match] = true;
            Adopt(ref light, candidates[match]);
            light.Missing = 0f;
            light.Target = 1f;
        }
    }

    private void FillFreeSlots(ReadOnlySpan<ParticleLightCandidate> candidates, int count, int budget)
    {
        int cursor = 0;
        for (int i = 0; i < budget; i++)
        {
            ref var light = ref _lights[i];
            if (light.InUse)
                continue;

            while (cursor < count && _claimed[cursor])
                cursor++;
            if (cursor >= count)
                return;

            _claimed[cursor] = true;
            light.InUse = true;
            light.Ramp = 0f;
            light.HasPending = false;
            light.Missing = 0f;
            Adopt(ref light, candidates[cursor]);
            light.Target = 1f;
        }
    }

    // candidates come sorted by rank descending, so the first unclaimed one is the best
    // it only gets a slot by beating the weakest lit one by ChallengeMargin
    private void Challenge(ReadOnlySpan<ParticleLightCandidate> candidates, int count, int budget)
    {
        for (int pass = 0; pass < budget; pass++)
        {
            int challenger = -1;
            for (int c = 0; c < count; c++)
            {
                if (_claimed[c])
                    continue;
                challenger = c;
                break;
            }
            if (challenger < 0)
                return;

            int weakest = -1;
            float weakestRank = float.MaxValue;
            for (int i = 0; i < budget; i++)
            {
                ref var light = ref _lights[i];
                if (!light.InUse || light.Target <= 0f || light.HasPending)
                    continue;
                if (light.Rank < weakestRank)
                {
                    weakestRank = light.Rank;
                    weakest = i;
                }
            }
            if (weakest < 0)
                return;

            if (!(candidates[challenger].Rank > weakestRank * ChallengeMargin))
                return;

            _claimed[challenger] = true;
            ref var loser = ref _lights[weakest];
            loser.Target = 0f;
            loser.HasPending = true;
            loser.Pending = candidates[challenger];
        }
    }

    private void Advance(float deltaTime)
    {
        float step = deltaTime > 0f ? deltaTime / RampSeconds : 0f;

        for (int i = 0; i < _capacity; i++)
        {
            ref var light = ref _lights[i];
            if (!light.InUse)
                continue;

            if (light.Ramp < light.Target)
                light.Ramp = System.Math.Min(light.Target, light.Ramp + step);
            else if (light.Ramp > light.Target)
                light.Ramp = System.Math.Max(light.Target, light.Ramp - step);

            if (light.Target > 0f || light.Ramp > 0f)
                continue;

            if (light.HasPending)
            {
                Adopt(ref light, light.Pending);
                light.HasPending = false;
                light.Missing = 0f;
                light.Target = 1f;
            }
            else
            {
                light.InUse = false;
                light.Key = 0;
                light.Rank = 0f;
            }
        }
    }

    private static void Adopt(ref ArbitratedLight light, in ParticleLightCandidate candidate)
    {
        light.Key = candidate.Key;
        light.Position = candidate.Position;
        light.Color = candidate.Color;
        light.Intensity = candidate.Intensity;
        light.Range = candidate.Range;
        light.Rank = candidate.Rank;
        light.Kind = candidate.Kind;
        light.Direction = candidate.Direction;
        light.SpotAngle = candidate.SpotAngle;
    }

    // a spot light shines down its -Z, so the columns of a frame whose -Z is the direction, up kept as close to world
    // up as the direction allows. a zero direction points down
    public static void SpotFrame(in float3 direction, out float3 x, out float3 y, out float3 z)
    {
        float length = direction.Length;
        var forward = length > 1e-6f ? direction / length : new float3(0f, -1f, 0f);
        z = -forward;
        var hint = MathF.Abs(forward.y) > 0.999f ? new float3(0f, 0f, 1f) : new float3(0f, 1f, 0f);
        var side = float3.Cross(hint, z);
        x = side / MathF.Max(side.Length, 1e-6f);
        y = float3.Cross(z, x);
    }

    // godot shades lights by their range but counts node scale in cluster culling, of course it does, so the parent
    // basis gets cancelled to leave the light unscaled with spot -Z following the transformed direction, and range
    // gets multiplied by rangeScale instead
    // false for a degenerate parent basis - xlinka
    public static bool PlaceUnder(in float3 bx, in float3 by, in float3 bz, bool spot, in float3 direction,
        out float3 x, out float3 y, out float3 z, out float rangeScale)
    {
        var yz = float3.Cross(by, bz);
        float det = float3.Dot(bx, yz);
        if (!(MathF.Abs(det) > 1e-18f) || float.IsInfinity(det))
        {
            x = y = z = float3.Zero;
            rangeScale = 0f;
            return false;
        }
        rangeScale = MathF.Cbrt(MathF.Abs(det));

        float3 wx, wy, wz;
        if (spot)
        {
            var aim = bx * direction.x + by * direction.y + bz * direction.z;
            SpotFrame(in aim, out wx, out wy, out wz);
        }
        else
        {
            wx = new float3(1f, 0f, 0f);
            wy = new float3(0f, 1f, 0f);
            wz = new float3(0f, 0f, 1f);
        }

        // rows of the node basis' inverse
        float inverse = 1f / det;
        var r0 = yz * inverse;
        var r1 = float3.Cross(bz, bx) * inverse;
        var r2 = float3.Cross(bx, by) * inverse;
        x = new float3(float3.Dot(r0, wx), float3.Dot(r1, wx), float3.Dot(r2, wx));
        y = new float3(float3.Dot(r0, wy), float3.Dot(r1, wy), float3.Dot(r2, wy));
        z = new float3(float3.Dot(r0, wz), float3.Dot(r1, wz), float3.Dot(r2, wz));
        return true;
    }

    // grows, never shrinks, a slot below the current budget can still be fading out and dropping the array kills its node mid-fade
    private void EnsureCapacity(int budget)
    {
        if (budget > _capacity)
        {
            if (_lights.Length < budget)
                System.Array.Resize(ref _lights, budget);
            _capacity = budget;
        }
    }

    private void EnsureClaims(int count)
    {
        if (_claimed.Length < count)
            _claimed = new bool[System.Math.Max(count, _claimed.Length * 2)];
    }
}
