// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Core.Physics;

// state right before the step, Impulse and Twist are what comes out
public struct GripBody
{
    // false is something that stays put or is moved by something else
    public bool Moves;
    public RigidBodyMotion Motion;
    public float3 Position;
    public floatQ Turn;
    public float3 Fall;
    public float Keeps;
    public float KeepsSpin;

    public float3 Impulse;
    public float3 Twist;

    internal float3 Speed;
    internal float3 Spin;

    // Firm is extra inertia from Steady, the Turn columns are the inverse inertia the solver uses with it added
    internal float Firm;
    internal float3 Turn0, Turn1, Turn2;

    internal readonly float3 Turned(in float3 twist) => Turn0 * twist.x + Turn1 * twist.y + Turn2 * twist.z;
}

// a joint between bodies A and B, B below 0 is the world
// spots are from each bodys origin in its own rotation, Frame is in the rotation of B
public struct GripTie
{
    public int A;
    public int B;
    public float3 SpotA;
    public float3 SpotB;
    public floatQ Frame;

    // one bit an axis of the frame, what it may not move along and turn about
    public byte Moves;
    public byte Turns;

    // metres it can reach before it pulls, 0 is no rope
    public float Rope;

    // Off is a joint the solver cant say anything about, Idle just isnt holding right now
    public bool Off;
    public bool Idle;

    // impulse it took last step, feeds Steady
    internal float Last;

    public readonly int Rows => Off ? 0 : Rope > 0f ? 1 : Bits(Moves) + Bits(Turns);

    private static int Bits(byte axes) => (axes & 1) + (axes >> 1 & 1) + (axes >> 2 & 1);
}

// HELD BY ITS PHYSICS, ON A JOINT. a foot dragging a whole person or a handle with a gate on it cant be pushed by what
// the handle alone weighs, so hands and joints get solved together here for the next step and every body gets its share
// the engine still has the last word on walls, limits and drift - xlinka
public sealed class GripTies
{
    // metres the hand gives way under its full strength
    private const float Give = 0.03f;

    private const float CatchUp = 6f;
    private const float Wrist = 0.0025f;
    private const int MostTries = 6;

    // share of a joints gap taken back each step
    private const float Closes = 0.2f;

    // one constrained direction for the solver, Push is zero on a row that only turns
    private struct Row
    {
        public int A, B;
        public float3 Push;
        public float3 TurnA, TurnB;
        public float3 GiveA, GiveB;
        public double Want;
        public double Loose;

        // a rope row only pulls, it never pushes
        public bool Rope;

        // one based, 0 is a hand
        public int Of;
        public readonly int Tie => Of - 1;
    }

    // three rows that give out together, stored arm then wrist for each hand
    private struct Limit
    {
        public int First;
        public float Most;
        public bool Reached;
        public int Tries;
        public double Loose;
        public double Least;
        public double Over;
        public double Log;
    }

    private Row[] _rows = Array.Empty<Row>();
    private double[] _matrix = Array.Empty<double>();
    private double[] _push = Array.Empty<double>();
    private double[] _work = Array.Empty<double>();
    private bool[] _fixed = Array.Empty<bool>();
    private readonly Limit[] _limits = new Limit[32];
    private readonly float[] _lastPull = new float[16];
    private int _count;
    private int _limitCount;

    // hands hold body 0
    public void Step(Span<GripBody> bodies, Span<GripTie> ties, ReadOnlySpan<GripAim> hands, float step)
    {
        float mass = 0f;
        for (int i = 0; i < bodies.Length; i++)
        {
            ref var body = ref bodies[i];
            body.Impulse = body.Twist = float3.Zero;
            body.Moves &= body.Motion.InverseMass > 0f;
            body.Speed = body.Motion.LinearVelocity;
            body.Spin = body.Motion.AngularVelocity;
            body.Firm = 0f;
            if (!body.Moves)
                continue;
            mass += 1f / body.Motion.InverseMass;
            body.Speed = body.Speed * body.Keeps + body.Fall * step;
            body.Spin *= body.KeepsSpin;
        }
        if (!bodies[0].Moves || hands.Length == 0 || !(step > 0f))
            return;

        Steady(bodies, ties, hands, step);
        Gather(bodies, ties, hands, mass, step);
        Build(bodies);
        // whatever hits its limit gets fixed there and the rest is solved again around it
        _any = false;
        for (int round = 0; round < MostTries + 6; round++)
        {
            if (!Solve())
                return;
            if (!CutBack())
                break;
        }
        Hand(bodies);
        Remember(ties, hands.Length);
    }

    // a small thing with a lot of weight pulling on both ends swings back and forth quicker than there are steps and every
    // bloody step throws it further, so it gets extra inertia from what pulled on it last step - xlinka
    private void Steady(Span<GripBody> bodies, ReadOnlySpan<GripTie> ties, ReadOnlySpan<GripAim> hands, float step)
    {
        for (int i = 0; i < hands.Length && i < _lastPull.Length; i++)
            bodies[0].Firm += _lastPull[i] * (hands[i].Point - bodies[0].Motion.CenterOfMass).Length * step;
        for (int i = 0; i < ties.Length; i++)
        {
            ref readonly var tie = ref ties[i];
            if (tie.Idle || tie.Off || tie.Last <= 0f)
                continue;
            ref var a = ref bodies[tie.A];
            a.Firm += tie.Last * (a.Position + a.Turn * tie.SpotA - a.Motion.CenterOfMass).Length * step;
            if (tie.B < 0)
                continue;
            ref var b = ref bodies[tie.B];
            b.Firm += tie.Last * (b.Position + b.Turn * tie.SpotB - b.Motion.CenterOfMass).Length * step;
        }
        for (int i = 0; i < bodies.Length; i++)
        {
            ref var body = ref bodies[i];
            body.Turn0 = body.Motion.InverseInertia0;
            body.Turn1 = body.Motion.InverseInertia1;
            body.Turn2 = body.Motion.InverseInertia2;
            if (!body.Moves || !(body.Firm > 0f) || !float.IsFinite(body.Firm))
                continue;
            // inertia plus Firm on every axis
            // it goes in the InverseInertia fields on purpose so ApplyInertia hands back the inverse
            var x = body.Motion.ApplyInertia(float3.Right);
            var y = body.Motion.ApplyInertia(float3.Up);
            var z = body.Motion.ApplyInertia(float3.Forward);
            if (x == float3.Zero || y == float3.Zero || z == float3.Zero)
                continue;
            var firm = new RigidBodyMotion { InverseInertia0 = x + float3.Right * body.Firm, InverseInertia1 = y + float3.Up * body.Firm, InverseInertia2 = z + float3.Forward * body.Firm };
            body.Turn0 = firm.ApplyInertia(float3.Right);
            body.Turn1 = firm.ApplyInertia(float3.Up);
            body.Turn2 = firm.ApplyInertia(float3.Forward);
        }
    }

    private void Remember(Span<GripTie> ties, int hands)
    {
        for (int i = 0; i < hands && i < _lastPull.Length; i++)
            _lastPull[i] = (float)Length(_limits[i * 2].First);
        for (int i = 0; i < ties.Length; i++)
            ties[i].Last = 0f;
        for (int i = 0; i < _count; i++)
        {
            ref var row = ref _rows[i];
            if (row.Tie >= 0 && row.Push != float3.Zero)
                ties[row.Tie].Last += (float)System.Math.Abs(_push[i]);
        }
    }

    private void Gather(Span<GripBody> bodies, ReadOnlySpan<GripTie> ties, ReadOnlySpan<GripAim> hands, float mass, float step)
    {
        int most = hands.Length * 6;
        for (int i = 0; i < ties.Length; i++)
            most += ties[i].Idle ? 0 : ties[i].Rows;
        if (_rows.Length < most)
        {
            _rows = new Row[most];
            _matrix = new double[most * most];
            _push = new double[most];
            _work = new double[most * most];
            _fixed = new bool[most];
        }
        _count = 0;
        _limitCount = 0;

        for (int i = 0; i < hands.Length && _limitCount + 2 <= _limits.Length; i++)
        {
            var hand = hands[i];
            ref var body = ref bodies[0];
            float strength = float.IsFinite(hand.Strength) ? MathF.Max(0f, hand.Strength) : 0f;
            var arm = hand.Point - body.Motion.CenterOfMass;
            // stiff enough to reach full strength at Give metres, damped for the mass of the whole group
            // and solved for the end of the step
            float stiff = MathF.Max(strength, 1f) / Give;
            float both = 2f * MathF.Sqrt(stiff * mass) + step * stiff;
            var gap = hand.Point - hand.Target + hand.Speed * step;
            var byItself = hand.Speed - hand.Ride;
            var want = hand.Ride + Cut(byItself + Cut(gap * (-stiff / both), CatchUp),
                GripSolve.Fastest(gap.Length, byItself.LengthSquared, GripSolve.Brake * strength / mass, GripSolve.HandStops));
            _limits[_limitCount++] = new Limit { First = _count, Most = strength * step, Loose = 1.0 / (step * both), Least = 1.0 / (step * both) };
            for (int axis = 0; axis < 3; axis++)
            {
                var n = Axis(axis);
                Add(bodies, new Row { A = 0, B = -1, Push = n, TurnA = float3.Cross(arm, n), Want = float3.Dot(want, n), Loose = 1f / (step * both) });
            }
            float omega = MathF.PI * 2f * GripSolve.Frequency;
            var behind = hand.Spin * step - GripSolve.Between(hand.Turn, hand.Wanted);
            var spin = hand.Spin - behind * (omega / (2f + omega * step));
            _limits[_limitCount++] = new Limit { First = _count, Most = strength * Wrist * step };
            for (int axis = 0; axis < 3; axis++)
            {
                var n = Axis(axis);
                Add(bodies, new Row { A = 0, B = -1, TurnA = n, Want = float3.Dot(spin, n) });
            }
        }

        for (int i = 0; i < ties.Length; i++)
        {
            ref readonly var tie = ref ties[i];
            if (tie.Idle || tie.Off)
                continue;
            ref var a = ref bodies[tie.A];
            var spotA = a.Position + a.Turn * tie.SpotA;
            var armA = spotA - a.Motion.CenterOfMass;
            var spotB = tie.SpotB;
            var armB = float3.Zero;
            var frame = tie.Frame;
            if (tie.B >= 0)
            {
                ref var b = ref bodies[tie.B];
                spotB = b.Position + b.Turn * tie.SpotB;
                armB = spotB - b.Motion.CenterOfMass;
                frame = b.Turn * tie.Frame;
            }
            if (tie.Rope > 0f)
            {
                var line = spotB - spotA;
                float length = line.Length;
                if (length < 1e-5f)
                    continue;
                // Want lets the rope run out by the slack thats left this step
                line /= -length;
                Add(bodies, new Row { A = tie.A, B = tie.B, Push = line, TurnA = float3.Cross(armA, line), TurnB = float3.Cross(armB, line), Want = -MathF.Max(0f, tie.Rope - length) / step, Rope = true, Of = i + 1 });
                continue;
            }
            for (int axis = 0; axis < 3; axis++)
            {
                if ((tie.Moves & (1 << axis)) == 0)
                    continue;
                // with all three axes locked the frame doesnt matter. back closes a joint thats drifted open a bit each step
                var n = tie.Moves == 7 ? Axis(axis) : frame * Axis(axis);
                float back = System.Math.Clamp(float3.Dot(spotB - spotA, n) * (Closes / step), -1f, 1f);
                Add(bodies, new Row { A = tie.A, B = tie.B, Push = n, TurnA = float3.Cross(armA, n), TurnB = float3.Cross(armB, n), Want = back, Of = i + 1 });
            }
            for (int axis = 0; axis < 3; axis++)
            {
                if ((tie.Turns & (1 << axis)) == 0)
                    continue;
                var n = tie.Turns == 7 ? Axis(axis) : frame * Axis(axis);
                Add(bodies, new Row { A = tie.A, B = tie.B, TurnA = n, TurnB = n, Of = i + 1 });
            }
        }
    }

    private void Add(Span<GripBody> bodies, Row row)
    {
        ref var a = ref bodies[row.A];
        double speed = 0;
        if (a.Moves)
            row.GiveA = a.Turned(row.TurnA);
        speed += float3.Dot(a.Speed, row.Push) + (double)float3.Dot(a.Spin, row.TurnA);
        if (row.B >= 0)
        {
            ref var b = ref bodies[row.B];
            if (b.Moves)
                row.GiveB = b.Turned(row.TurnB);
            speed -= float3.Dot(b.Speed, row.Push) + (double)float3.Dot(b.Spin, row.TurnB);
        }
        row.Want -= speed;
        _fixed[_count] = false;
        _rows[_count++] = row;
    }

    private void Build(Span<GripBody> bodies)
    {
        int n = _count;
        for (int i = 0; i < n; i++)
        {
            ref var r = ref _rows[i];
            for (int j = 0; j <= i; j++)
            {
                ref var c = ref _rows[j];
                double sum = 0;
                if (r.A == c.A)
                    sum += Couple(bodies[r.A], r.Push, r.GiveA, c.Push, c.TurnA);
                else if (r.A == c.B)
                    sum -= Couple(bodies[r.A], r.Push, r.GiveA, c.Push, c.TurnB);
                if (r.B >= 0)
                {
                    if (r.B == c.B)
                        sum += Couple(bodies[r.B], r.Push, r.GiveB, c.Push, c.TurnB);
                    else if (r.B == c.A)
                        sum -= Couple(bodies[r.B], r.Push, r.GiveB, c.Push, c.TurnA);
                }
                // joints in a loop repeat the same constraint and the matrix goes to shit, a hair of give keeps it solvable - xlinka
                if (i == j)
                    sum += r.Loose + sum * 1e-6 + 1e-12;
                _matrix[i * n + j] = sum;
            }
        }
    }

    private static double Couple(in GripBody body, in float3 push, in float3 give, in float3 otherPush, in float3 otherTurn)
        => body.Moves ? (double)body.Motion.InverseMass * float3.Dot(push, otherPush) + float3.Dot(give, otherTurn) : 0.0;

    // false when the numbers are no good, the hands then do nothing that step
    private bool Solve()
    {
        int n = _count;
        var l = _work;
        for (int i = 0; i < n; i++)
        {
            double right = _rows[i].Want;
            if (_fixed[i])
            {
                for (int j = 0; j < i; j++)
                    l[i * n + j] = 0;
                l[i * n + i] = 1;
                continue;
            }
            for (int j = 0; j < n; j++)
            {
                if (_fixed[j])
                    right -= (j <= i ? _matrix[i * n + j] : _matrix[j * n + i]) * _push[j];
            }
            for (int j = 0; j < i; j++)
            {
                if (_fixed[j])
                {
                    l[i * n + j] = 0;
                    continue;
                }
                double sum = _matrix[i * n + j];
                for (int k = 0; k < j; k++)
                    sum -= l[i * n + k] * l[j * n + k];
                l[i * n + j] = sum / l[j * n + j];
            }
            double own = _matrix[i * n + i];
            for (int k = 0; k < i; k++)
                own -= l[i * n + k] * l[i * n + k];
            if (!(own > 0) || !double.IsFinite(own))
                return false;
            l[i * n + i] = System.Math.Sqrt(own);
            for (int k = 0; k < i; k++)
            {
                if (!_fixed[k])
                    right -= l[i * n + k] * _push[k];
            }
            _push[i] = right / l[i * n + i];
        }
        for (int i = n - 1; i >= 0; i--)
        {
            if (_fixed[i])
                continue;
            double sum = _push[i];
            for (int k = i + 1; k < n; k++)
            {
                if (!_fixed[k])
                    sum -= l[k * n + i] * _push[k];
            }
            _push[i] = sum / l[i * n + i];
            if (!double.IsFinite(_push[i]))
                return false;
        }
        return true;
    }

    // true when something hit its limit and the rest needs solving again
    // wrists go first, an arm only looks overpowered while it fights a wrist that doesnt give
    private bool CutBack()
    {
        for (int i = 1; i < _limitCount; i += 2)
        {
            ref var wrist = ref _limits[i];
            if (!wrist.Reached && Length(wrist.First) > wrist.Most)
                Hold(ref wrist);
        }
        if (_any)
            return Again();
        for (int i = 0; i < _limitCount; i += 2)
            Soften(ref _limits[i]);
        for (int i = 0; i < _count; i++)
        {
            if (!_rows[i].Rope || _fixed[i] || _push[i] >= 0)
                continue;
            _push[i] = 0;
            _fixed[i] = _any = true;
        }
        return Again();
    }

    private bool _any;

    private bool Again()
    {
        bool any = _any;
        _any = false;
        return any;
    }

    private double Length(int at) => System.Math.Sqrt(_push[at] * _push[at] + _push[at + 1] * _push[at + 1] + _push[at + 2] * _push[at + 2]);

    private void Hold(ref Limit limit)
    {
        double over = limit.Most / Length(limit.First);
        for (int k = 0; k < 3; k++)
        {
            _push[limit.First + k] *= over;
            _fixed[limit.First + k] = true;
        }
        limit.Reached = _any = true;
    }

    // a hand over its limit gets a softer spring and not just a clipped push, clipping also loses the little it needs to
    // steer a lever. finding how soft takes a few tries - xlinka
    private void Soften(ref Limit limit)
    {
        if (limit.Reached)
            return;
        double over = limit.Most > 0 ? System.Math.Log(Length(limit.First) / limit.Most) : 1;
        if (!(over > 0.01) && (limit.Tries == 0 || over > -0.1))
            return;
        if (++limit.Tries > MostTries || !(limit.Most > 0))
        {
            if (over > 0)
                Hold(ref limit);
            return;
        }
        double slope = limit.Tries > 1 && System.Math.Abs(limit.Log) > 1e-6 ? System.Math.Clamp((over - limit.Over) / limit.Log, -1.0, -0.05) : -1.0;
        limit.Over = over;
        limit.Log = -over / slope;
        double was = limit.Loose;
        limit.Loose = System.Math.Max(limit.Least, was * System.Math.Exp(limit.Log));
        limit.Log = System.Math.Log(limit.Loose / was);
        for (int k = 0; k < 3; k++)
            _matrix[(limit.First + k) * _count + limit.First + k] += limit.Loose - was;
        _any = true;
    }

    private void Hand(Span<GripBody> bodies)
    {
        for (int i = 0; i < _count; i++)
        {
            ref var row = ref _rows[i];
            float push = (float)_push[i];
            if (bodies[row.A].Moves)
            {
                bodies[row.A].Impulse += row.Push * push;
                bodies[row.A].Twist += row.TurnA * push;
            }
            if (row.B >= 0 && bodies[row.B].Moves)
            {
                bodies[row.B].Impulse -= row.Push * push;
                bodies[row.B].Twist -= row.TurnB * push;
            }
        }
        for (int i = 0; i < bodies.Length; i++)
        {
            ref var body = ref bodies[i];
            if (body.Moves && body.Firm > 0f)
                body.Twist = body.Motion.ApplyInertia(body.Turned(body.Twist));
            body.Impulse /= System.Math.Clamp(body.Keeps, 0.05f, 1f);
            body.Twist /= System.Math.Clamp(body.KeepsSpin, 0.05f, 1f);
        }
    }

    private static float3 Axis(int axis) => axis == 0 ? float3.Right : axis == 1 ? float3.Up : float3.Forward;

    private static float3 Cut(in float3 value, float most)
    {
        float length = value.Length;
        return length > most && length > 0f ? value * (most / length) : value;
    }
}
