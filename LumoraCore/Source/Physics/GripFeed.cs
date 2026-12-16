// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Core.Physics;

// hand targets come in once a world update but get used once a physics step, and a step is only drawn after the hand
// has moved on, so every step gets where the hand will be by then - xlinka
public sealed class GripFeed
{
    // seconds, any further ahead is a guess and one hung frame would throw whatever is held
    private const float Furthest = 0.06f;

    // metres and radians a second, anything faster is a teleport. this high because the hand can be riding something quick
    private const float FastestHand = 400f;
    private const float FastestTurn = 60f;

    private double _at = double.NegativeInfinity;
    private float3 _position;
    private floatQ _turn = floatQ.Identity;
    private float3 _speed;
    private float3 _spin;
    private float3 _gain;
    private float3 _spinGain;
    private float3 _lastSpeed;
    private float3 _lastSpin;
    private float _ahead;

    public bool Known => !double.IsNegativeInfinity(_at);

    public float3 Position => _position;
    public floatQ Turn => _turn;
    public float3 Speed => _speed;

    // rest = seconds from now till the last step done is the one on screen
    public void Sample(double now, in float3 position, in floatQ turn, float rest)
    {
        double gap = now - _at;
        if (gap <= 1e-5)
        {
            _position = position;
            _turn = turn;
            return;
        }
        if (gap < 0.25)
        {
            float dt = (float)gap;
            var speed = (position - _position) / dt;
            var spin = GripSolve.Between(_turn, turn) / dt;
            bool put = !(speed.LengthSquared < FastestHand * FastestHand) || !(spin.LengthSquared < FastestTurn * FastestTurn);
            _speed = put ? float3.Zero : Both(_lastSpeed, speed, dt, SurelyMoves, out _gain);
            _spin = put ? float3.Zero : Both(_lastSpin, spin, dt, SurelyTurns, out _spinGain);
            if (put)
                _gain = _spinGain = float3.Zero;
            _lastSpeed = put ? float3.Zero : speed;
            _lastSpin = put ? float3.Zero : spin;
        }
        else
        {
            Stop();
        }
        _at = now;
        _position = position;
        _turn = turn;
        _ahead = float.IsFinite(rest) ? MathF.Max(0f, rest) : 0f;
    }

    // for teleports, the jump must never read as hand speed
    public void Moved(in float3 position, in floatQ turn)
    {
        _position = position;
        _turn = turn;
        Stop();
    }

    private void Stop()
    {
        _speed = _lastSpeed = _gain = float3.Zero;
        _spin = _lastSpin = _spinGain = float3.Zero;
    }

    // only as much speed as two samples in a row agree on, tracking jitter and a jumping beam never do
    // gain is the acceleration, leaving it out is most of what a step ahead gets wrong - xlinka
    private static float3 Both(in float3 last, in float3 now, float dt, float surely, out float3 gain)
    {
        gain = float3.Zero;
        float own = now.Length;
        if (own < 1e-6f)
            return float3.Zero;
        float agree = float3.Dot(last, now) / (own * own);
        var slow = now * System.Math.Clamp(agree, 0f, 1f);
        float sure = System.Math.Clamp((own - surely) / (surely * 3f), 0f, 1f) * System.Math.Clamp((agree - 0.4f) * 4f, 0f, 1f);
        if (sure <= 0f)
            return slow;
        gain = (now - last) * (sure / dt);
        return float3.Lerp(slow, now + (now - last) * 0.5f, sure);
    }

    // metres and radians a second, anything slower can just be tracking jitter
    private const float SurelyMoves = 0.3f;
    private const float SurelyTurns = 1f;

    // the out values are for the end of this step
    public void Step(float step, out float3 position, out floatQ turn, out float3 speed, out float3 spin)
    {
        _ahead += step;
        bool guess = _ahead <= Furthest;
        float ahead = guess ? _ahead : Furthest;
        position = _position + (_speed + _gain * (ahead * 0.5f)) * ahead;
        turn = Turned(_turn, (_spin + _spinGain * (ahead * 0.5f)) * ahead);
        speed = guess ? _speed + _gain * ahead : float3.Zero;
        spin = guess ? _spin + _spinGain * ahead : float3.Zero;
    }

    public static floatQ Turned(in floatQ from, in float3 by)
    {
        float angle = by.Length;
        return angle > 1e-7f ? (floatQ.AxisAngle(by / angle, angle) * from).Normalized : from;
    }
}
