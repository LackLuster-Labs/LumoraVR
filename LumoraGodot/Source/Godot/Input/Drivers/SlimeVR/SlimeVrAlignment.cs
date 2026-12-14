// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Source.Godot.Input.Drivers;

// lines the senders space up with ours from the head it sends back. its head is not the headset, it is the base of
// the neck its body hangs from, behind and under the headset by its head and neck lengths, turning with the head
// so each head sample says turn * sent + shift = headset + headset rotation * neck, and with the head turning about
// the neck both the shift and the neck come out of a least squares fit over the last half minute. samples are kept
// as they came so a new heading from the sender applies to all of them, and a run of samples that stops fitting
// means the senders space moved, so the older ones go. the neck stays at the last well measured one till the head
// has turned enough to measure it again - xlinka
internal sealed class SlimeVrAlignment
{
    private static readonly float3 NeckGuess = new(0f, -0.1f, 0.1f);
    private const double NeckGuessWeight = 0.2;
    // head turning the fit must hold before its neck is trusted, in samples times squared radians
    private const double NeckTrusted = 1.0;
    private const long Window = 30000;
    private const long SampleGap = 20;
    private const float Misfit = 0.1f;
    private const int MisfitRun = 5;
    private const float TurnFollowRate = 1f;
    private const long TurnStreamTimeout = 10000;

    private struct HeadSample
    {
        public float3 Sent;
        public float3 Headset;
        // the headset rotation's columns
        public float3 X, Y, Z;
        public float Weight;
        public long At;
    }

    private readonly HeadSample[] _samples = new HeadSample[2048];
    private int _first;
    private int _count;
    private int _misfits;
    private float3 _neckCentre = NeckGuess;
    private bool _turnStreaming;
    private float _turnGoal;
    private long _turnAt;

    public float Turn { get; private set; }
    public bool Turned { get; private set; }
    public float3 Shift { get; private set; }
    public float3 Neck { get; private set; } = NeckGuess;
    public int Samples => _count;

    public floatQ TurnRotation => floatQ.AxisAngle(float3.Up, Turn);

    public float3 Position(float3 sent) => TurnRotation * sent + Shift;

    public floatQ Rotation(floatQ sent) => (TurnRotation * sent).Normalized;

    public void Reset()
    {
        _first = _count = _misfits = 0;
        _neckCentre = NeckGuess;
        _turnStreaming = false;
        _turnGoal = 0f;
        Turn = 0f;
        Turned = false;
        Shift = float3.Zero;
        Neck = NeckGuess;
    }

    // a head turn from the sender against our headset's heading. a lone one is taken at once, a stream is followed
    public void HeadTurn(float sentYaw, float headsetYaw, bool stream, long now)
    {
        _turnGoal = SlimeVrProtocol.Wrap(headsetYaw - sentYaw);
        _turnAt = now;
        _turnStreaming = Turned && stream;
        if (_turnStreaming)
            return;
        Turn = _turnGoal;
        Turned = true;
        Solve(now);
    }

    public void Step(float delta, long now)
    {
        if (!_turnStreaming)
            return;
        if (now - _turnAt > TurnStreamTimeout)
        {
            _turnStreaming = false;
            return;
        }
        Turn = SlimeVrProtocol.Wrap(Turn + SlimeVrProtocol.Wrap(_turnGoal - Turn) * (1f - MathF.Exp(-MathF.Max(delta, 0f) * TurnFollowRate)));
        Solve(now);
    }

    // one new head position from the sender with where our headset was. weight below 1 for a head on the move, the
    // sender's head lags ours a little
    public void Sample(float3 sent, float3 headset, floatQ headsetRotation, float weight, long now)
    {
        if (_count > 0 && now - _samples[(_first + _count - 1) % _samples.Length].At < SampleGap)
            return;
        bool misfit = _count > 0 && (Position(sent) - headset - headsetRotation * Neck).Length > Misfit;
        _misfits = misfit ? _misfits + 1 : 0;
        if (_count == _samples.Length)
        {
            _first = (_first + 1) % _samples.Length;
            _count--;
        }
        _samples[(_first + _count) % _samples.Length] = new HeadSample
        {
            Sent = sent,
            Headset = headset,
            X = headsetRotation * float3.Right,
            Y = headsetRotation * float3.Up,
            Z = headsetRotation * new float3(0f, 0f, 1f),
            Weight = MathF.Max(weight, 1e-4f),
            At = now,
        };
        _count++;
        if (_misfits >= MisfitRun)
        {
            // the senders space moved, only the run that shows it stays
            _first = (_first + _count - _misfits) % _samples.Length;
            _count = _misfits;
            _misfits = 0;
        }
        Solve(now);
    }

    // with W the summed weight, C the summed weighted headset rotation and m = turn * sent - headset, the shift is
    // (C neck - sum w m) / W and the neck solves ((W + prior) I - C^T C / W) neck = sum w R^T m - C^T sum w m / W + prior centre
    private void Solve(long now)
    {
        while (_count > 1 && now - _samples[_first].At > Window)
        {
            _first = (_first + 1) % _samples.Length;
            _count--;
        }
        if (_count == 0)
            return;
        var turn = TurnRotation;
        double w = 0;
        double c00 = 0, c01 = 0, c02 = 0, c10 = 0, c11 = 0, c12 = 0, c20 = 0, c21 = 0, c22 = 0;
        double m0 = 0, m1 = 0, m2 = 0, r0 = 0, r1 = 0, r2 = 0;
        for (int k = 0; k < _count; k++)
        {
            ref readonly var s = ref _samples[(_first + k) % _samples.Length];
            float3 m = turn * s.Sent - s.Headset;
            float3 x = s.X, y = s.Y, z = s.Z;
            double sw = s.Weight;
            w += sw;
            c00 += sw * x.x; c01 += sw * y.x; c02 += sw * z.x;
            c10 += sw * x.y; c11 += sw * y.y; c12 += sw * z.y;
            c20 += sw * x.z; c21 += sw * y.z; c22 += sw * z.z;
            m0 += sw * m.x; m1 += sw * m.y; m2 += sw * m.z;
            r0 += sw * (x.x * m.x + x.y * m.y + x.z * m.z);
            r1 += sw * (y.x * m.x + y.y * m.y + y.z * m.z);
            r2 += sw * (z.x * m.x + z.y * m.y + z.z * m.z);
        }
        if (w < 1e-9)
            return;

        // C^T C / W, what the shift takes out of the neck's information
        double k00 = (c00 * c00 + c10 * c10 + c20 * c20) / w;
        double k01 = (c00 * c01 + c10 * c11 + c20 * c21) / w;
        double k02 = (c00 * c02 + c10 * c12 + c20 * c22) / w;
        double k11 = (c01 * c01 + c11 * c11 + c21 * c21) / w;
        double k12 = (c01 * c02 + c11 * c12 + c21 * c22) / w;
        double k22 = (c02 * c02 + c12 * c12 + c22 * c22) / w;
        double held = Smallest(w - k00, -k01, -k02, w - k11, -k12, w - k22);

        double a00 = w + NeckGuessWeight - k00, a11 = w + NeckGuessWeight - k11, a22 = w + NeckGuessWeight - k22;
        double b0 = r0 - (c00 * m0 + c10 * m1 + c20 * m2) / w + NeckGuessWeight * _neckCentre.x;
        double b1 = r1 - (c01 * m0 + c11 * m1 + c21 * m2) / w + NeckGuessWeight * _neckCentre.y;
        double b2 = r2 - (c02 * m0 + c12 * m1 + c22 * m2) / w + NeckGuessWeight * _neckCentre.z;
        double i00 = a11 * a22 - k12 * k12, i01 = -(-k01 * a22 - k12 * k02), i02 = k01 * k12 + a11 * k02;
        double det = a00 * i00 + (-k01) * i01 + (-k02) * i02;
        if (System.Math.Abs(det) < 1e-12)
            return;
        double i11 = a00 * a22 - k02 * k02, i12 = -(a00 * -k12 - k01 * k02), i22 = a00 * a11 - k01 * k01;
        var neck = new float3(
            (float)((i00 * b0 + i01 * b1 + i02 * b2) / det),
            (float)((i01 * b0 + i11 * b1 + i12 * b2) / det),
            (float)((i02 * b0 + i12 * b1 + i22 * b2) / det));
        var shift = new float3(
            (float)((c00 * neck.x + c01 * neck.y + c02 * neck.z - m0) / w),
            (float)((c10 * neck.x + c11 * neck.y + c12 * neck.z - m1) / w),
            (float)((c20 * neck.x + c21 * neck.y + c22 * neck.z - m2) / w));
        if (!SlimeVrProtocol.Finite(shift) || !SlimeVrProtocol.Finite(neck))
            return;
        Shift = shift;
        Neck = neck;
        if (held >= NeckTrusted && _misfits == 0 && !_turnStreaming)
            _neckCentre = neck;
    }

    // smallest eigenvalue of the symmetric 3x3 (a b c, b d e, c e f)
    private static double Smallest(double a, double b, double c, double d, double e, double f)
    {
        double q = (a + d + f) / 3.0;
        double p2 = (a - q) * (a - q) + (d - q) * (d - q) + (f - q) * (f - q) + 2.0 * (b * b + c * c + e * e);
        if (p2 < 1e-18)
            return q;
        double p = System.Math.Sqrt(p2 / 6.0);
        double ba = (a - q) / p, bd = (d - q) / p, bf = (f - q) / p, bb = b / p, bc = c / p, be = e / p;
        double half = (ba * (bd * bf - be * be) - bb * (bb * bf - be * bc) + bc * (bb * be - bd * bc)) / 2.0;
        double phi = System.Math.Acos(System.Math.Clamp(half, -1.0, 1.0)) / 3.0;
        return q + 2.0 * p * System.Math.Cos(phi + 2.0 * System.Math.PI / 3.0);
    }
}
