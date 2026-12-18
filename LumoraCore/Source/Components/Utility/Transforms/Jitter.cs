// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Components.Utility;

[ComponentCategory("Utility/Transforms")]
public class Jitter : Component
{
    // per axis, parent space
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float3> PositionMagnitude;

    // per axis, degrees
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float3> RotationMagnitude;

    // wanders per second, per axis
    public readonly Sync<float3> Speed;

    // changes the pattern, not its character
    public readonly Sync<int> Seed;

    public readonly Sync<float3> Phase;

    // wander about the parent's axes instead of the slot's own
    public readonly Sync<bool> TurnAboutParent;

    public readonly Sync<float3> BasePosition;

    public readonly Sync<floatQ> BaseRotation;

    // defaults to this slot's local position
    public readonly FieldDrive<float3> Position;

    // defaults to this slot's local rotation
    public readonly FieldDrive<floatQ> Rotation;

    public Jitter()
    {
        PositionMagnitude = new Sync<float3>(this, float3.Zero);
        RotationMagnitude = new Sync<float3>(this, new float3(5f, 5f, 5f));
        Speed = new Sync<float3>(this, float3.One);
        Seed = new Sync<int>(this, 0);
        Phase = new Sync<float3>(this, float3.Zero);
        TurnAboutParent = new Sync<bool>(this, false);
        BasePosition = new Sync<float3>(this, float3.Zero);
        BaseRotation = new Sync<floatQ>(this, floatQ.Identity);
        Position = new FieldDrive<float3>(this) { LocalValueOnly = true };
        Rotation = new FieldDrive<floatQ>(this) { LocalValueOnly = true };
    }

    public override void OnAttach()
    {
        base.OnAttach();
        BasePosition.Value = Slot.LocalPosition.Value;
        BaseRotation.Value = Slot.LocalRotation.Value;
    }

    public override void OnStart()
    {
        base.OnStart();
        // the maker wires the defaults and they replicate, see PlaceAtUser - xlinka
        if (!IsMintedHere)
            return;
        if (Position.ShouldApplyDefault)
            Position.DriveTarget(Slot.LocalPosition);
        if (Rotation.ShouldApplyDefault)
            Rotation.DriveTarget(Slot.LocalRotation);
    }

    public override void OnUpdate(float delta)
    {
        double now = UtilityClock.Seconds(World);
        var speed = Speed.Value;
        var phase = Phase.Value;
        int seed = Seed.Value;

        var wander = new float3(
            SmoothNoise(now * speed.x + phase.x, seed),
            SmoothNoise(now * speed.y + phase.y, seed + 8191),
            SmoothNoise(now * speed.z + phase.z, seed + 16381));

        if (Position.IsLinkValid)
            Position.SetValue(BasePosition.Value + wander * PositionMagnitude.Value);

        if (Rotation.IsLinkValid)
        {
            var degrees = wander * RotationMagnitude.Value;
            var turn = floatQ.Euler(degrees * (float)(System.Math.PI / 180.0));
            Rotation.SetValue(TurnAboutParent.Value ? turn * BaseRotation.Value : BaseRotation.Value * turn);
        }
    }

    private static float SmoothNoise(double t, int seed)
    {
        long cell = (long)System.Math.Floor(t);
        float fraction = (float)(t - cell);
        float eased = fraction * fraction * fraction * (fraction * (fraction * 6f - 15f) + 10f);
        float a = Hash(cell, seed) * fraction;
        float b = Hash(cell + 1, seed) * (fraction - 1f);
        return (a + (b - a) * eased) * NoiseScale;
    }

    private const float NoiseScale = 2.5f;

    private static float Hash(long cell, int seed)
    {
        ulong h = (ulong)cell * 0x9E3779B97F4A7C15UL ^ (ulong)(uint)seed * 0xBF58476D1CE4E5B9UL;
        h ^= h >> 33;
        h *= 0xFF51AFD7ED558CCDUL;
        h ^= h >> 29;
        // top 24 bits are the best mixed, and 2^24 is exact in a float
        return (h >> 40) / (float)(1 << 23) - 1f;
    }
}
