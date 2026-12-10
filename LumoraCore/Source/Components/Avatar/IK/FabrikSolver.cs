// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Avatar.IK;

public static class FabrikSolver
{
    private const float Epsilon = 1e-5f;
    // never fully straighten a two-bone limb, a hair of bend avoids the pop/lock and the unstable bend axis at full extension
    private const float MaxReachFraction = 0.999f;

    public static floatQ ViewRotationDelta(float3 restForward, floatQ viewRotation)
    {
        restForward.y = 0f;
        if (restForward.LengthSquared < 1e-8f)
            restForward = float3.Backward;
        floatQ restView = FromToRotation(float3.Backward, restForward.Normalized, float3.Up);
        return (viewRotation * restView.Inverse).Normalized;
    }

    public static void SolveChain(
        float3[] joints,
        float[] lengths,
        float3 target,
        int iterations = 10,
        float tolerance = 0.001f)
        => SolveChain(joints, lengths, target, 0f, iterations, tolerance);

    // maxBendRadians > 0 = per-joint cone around the previous bones direction, FORWARD pass only
    // the previous bone is final there, in the backward pass it fights the target and stalls the solve short -xlinka
    public static void SolveChain(
        float3[] joints,
        float[] lengths,
        float3 target,
        float maxBendRadians,
        int iterations = 10,
        float tolerance = 0.001f)
    {
        int n = joints.Length;
        if (n < 2 || lengths.Length < n - 1)
            return;

        float3 root = joints[0];

        float totalLength = 0f;
        for (int i = 0; i < n - 1; i++)
            totalLength += lengths[i];

        float rootToTarget = float3.Distance(root, target);

        // unreachable, stretch the chain straight at it
        if (rootToTarget > totalLength)
        {
            for (int i = 0; i < n - 1; i++)
            {
                float r = float3.Distance(joints[i], target);
                if (r < Epsilon) continue;
                float lambda = lengths[i] / r;
                joints[i + 1] = joints[i] * (1f - lambda) + target * lambda;
            }
            return;
        }

        for (int iter = 0; iter < iterations; iter++)
        {
            // backward, end to target, walk toward root
            joints[n - 1] = target;
            for (int i = n - 2; i >= 0; i--)
            {
                float r = float3.Distance(joints[i + 1], joints[i]);
                if (r < Epsilon) continue;
                float lambda = lengths[i] / r;
                joints[i] = joints[i + 1] * (1f - lambda) + joints[i] * lambda;
            }

            // forward, root back to anchor, walk toward end
            joints[0] = root;
            for (int i = 0; i < n - 1; i++)
            {
                float r = float3.Distance(joints[i + 1], joints[i]);
                if (r < Epsilon) continue;
                float lambda = lengths[i] / r;
                joints[i + 1] = joints[i] * (1f - lambda) + joints[i + 1] * lambda;

                if (maxBendRadians > 0f && i > 0)
                {
                    var prev = joints[i] - joints[i - 1];
                    var cur = joints[i + 1] - joints[i];
                    if (prev.LengthSquared > Epsilon && cur.LengthSquared > Epsilon)
                    {
                        joints[i + 1] = joints[i] + ClampToCone(prev.Normalized, cur, maxBendRadians);
                    }
                }
            }

            if (float3.Distance(joints[n - 1], target) < tolerance)
                break;
        }
    }

    public readonly struct JointLimit
    {
        // swing half-angles, radians, from the parent bones direction
        public readonly float Forward;
        public readonly float Back;
        public readonly float Side;

        // twist about the bones own axis, signed radians. equal values disable the limit
        public readonly float TwistMin;
        public readonly float TwistMax;

        public JointLimit(float forward, float back, float side, float twistMin = 0f, float twistMax = 0f)
        {
            Forward = forward;
            Back = back;
            Side = side;
            TwistMin = twistMin;
            TwistMax = twistMax;
        }

        public bool HasSwing => Forward > 0f || Back > 0f || Side > 0f;
        public bool HasTwist => TwistMax > TwistMin;

        // symmetric cone, keeps the uniform case one call
        public static JointLimit Cone(float halfAngle) => new(halfAngle, halfAngle, halfAngle);
    }

    // tan blows the fuck up at 90 degrees and a limit at or past it means unrestricted, so hold just under
    // wider is an inverted region, no humanoid joint needs it
    private const float MaxLimitAngle = 1.5533f;

    public static float3 ClampToJointLimit(float3 axis, float3 reference, float3 dir, in JointLimit limit)
    {
        float length = dir.Length;
        if (length < Epsilon || !limit.HasSwing)
            return dir;

        float3 a = axis.Normalized;
        float3 u = dir / length;

        // cone frame, v forward, uAxis lateral
        float3 v = reference - a * float3.Dot(reference, a);
        if (v.LengthSquared < Epsilon)
        {
            v = float3.Cross(a, float3.Up);
            if (v.LengthSquared < Epsilon)
                v = float3.Cross(a, float3.Right);
            if (v.LengthSquared < Epsilon)
                return dir;
        }
        v = v.Normalized;
        float3 uAxis = float3.Cross(a, v).Normalized;

        float along = float3.Dot(u, a);
        float x = float3.Dot(u, uAxis);
        float y = float3.Dot(u, v);

        // folded past a right angle, outside every humanoid cone and tan cant express it
        // pull back to the widest limit in its current plane so the correction stays in the bend plane
        if (along <= Epsilon)
        {
            float widest = MathF.Min(MaxLimitAngle, MathF.Max(limit.Forward, MathF.Max(limit.Back, limit.Side)));
            return ClampToCone(a, dir, widest);
        }

        float forwardLimit = MathF.Min(y >= 0f ? limit.Forward : limit.Back, MaxLimitAngle);
        float sideLimit = MathF.Min(limit.Side, MaxLimitAngle);
        if (forwardLimit <= 0f || sideLimit <= 0f)
            return ClampToCone(a, dir, MathF.Max(0f, MathF.Min(forwardLimit, sideLimit)));

        // ellipse semi-axes on the plane `along` up the axis
        float semiSide = along * MathF.Tan(sideLimit);
        float semiForward = along * MathF.Tan(forwardLimit);
        if (semiSide < Epsilon || semiForward < Epsilon)
            return dir;

        float nx = x / semiSide;
        float ny = y / semiForward;
        float radial = nx * nx + ny * ny;
        if (radial <= 1f)
            return dir;

        // radial pull back onto the ellipse. not the true nearest point, that needs an iterative solve
        // but stable, cheap, and moves along the existing bend so the correction doesnt show
        float scale = 1f / MathF.Sqrt(radial);
        float3 clamped = (a * along + uAxis * (x * scale) + v * (y * scale)).Normalized;
        return clamped * length;
    }

    // twist about axis = quaternion vector part projected onto the axis, renormalised, swing is whats left
    // for twist limits and redistributing roll along a chain -xlinka
    public static void DecomposeSwingTwist(floatQ rotation, float3 axis, out floatQ swing, out floatQ twist)
    {
        float3 a = axis.Normalized;
        var vec = new float3(rotation.x, rotation.y, rotation.z);
        float3 proj = a * float3.Dot(vec, a);

        var candidate = new floatQ(proj.x, proj.y, proj.z, rotation.w);
        float mag = candidate.x * candidate.x + candidate.y * candidate.y
                  + candidate.z * candidate.z + candidate.w * candidate.w;
        if (mag < Epsilon)
        {
            // half turn perpendicular to the axis, twist is undefined so report none
            twist = floatQ.Identity;
            swing = rotation;
            return;
        }

        twist = candidate.Normalized;
        swing = rotation * twist.Inverse;
    }

    // clamps roll only, swing untouched
    public static floatQ ClampTwist(floatQ rotation, float3 axis, float minRadians, float maxRadians)
    {
        if (maxRadians <= minRadians)
            return rotation;

        float3 a = axis.Normalized;
        DecomposeSwingTwist(rotation, a, out var swing, out var twist);

        // signed roll, the vector part points along +axis for positive roll and against it for negative
        // so the sign comes from that not w alone
        var twistVec = new float3(twist.x, twist.y, twist.z);
        float sinHalf = twistVec.Length;
        float w = MathF.Max(-1f, MathF.Min(1f, twist.w));
        float angle = 2f * MathF.Atan2(sinHalf, MathF.Abs(w));
        if (float3.Dot(twistVec, a) < 0f)
            angle = -angle;
        if (w < 0f)
            angle = -angle;

        float clamped = MathF.Max(minRadians, MathF.Min(maxRadians, angle));
        if (MathF.Abs(clamped - angle) < 1e-6f)
            return rotation;

        return swing * floatQ.AxisAngleRad(a, clamped);
    }

    // limits[i] applies to the bone leaving joint i, entry 0 unused. reference, the body forward, orients every cone
    // FORWARD pass only, same as the uniform version -xlinka
    public static void SolveChain(
        float3[] joints,
        float[] lengths,
        float3 target,
        JointLimit[] limits,
        float3 reference,
        int iterations = 10,
        float tolerance = 0.001f)
    {
        int n = joints.Length;
        if (n < 2 || lengths.Length < n - 1)
            return;
        if (limits == null || limits.Length < n - 1)
        {
            SolveChain(joints, lengths, target, 0f, iterations, tolerance);
            return;
        }

        float3 root = joints[0];

        float totalLength = 0f;
        for (int i = 0; i < n - 1; i++)
            totalLength += lengths[i];

        if (float3.Distance(root, target) > totalLength)
        {
            for (int i = 0; i < n - 1; i++)
            {
                float r = float3.Distance(joints[i], target);
                if (r < Epsilon) continue;
                float lambda = lengths[i] / r;
                joints[i + 1] = joints[i] * (1f - lambda) + target * lambda;
            }
            return;
        }

        for (int iter = 0; iter < iterations; iter++)
        {
            joints[n - 1] = target;
            for (int i = n - 2; i >= 0; i--)
            {
                float r = float3.Distance(joints[i + 1], joints[i]);
                if (r < Epsilon) continue;
                float lambda = lengths[i] / r;
                joints[i] = joints[i + 1] * (1f - lambda) + joints[i] * lambda;
            }

            joints[0] = root;
            for (int i = 0; i < n - 1; i++)
            {
                float r = float3.Distance(joints[i + 1], joints[i]);
                if (r < Epsilon) continue;
                float lambda = lengths[i] / r;
                joints[i + 1] = joints[i] * (1f - lambda) + joints[i + 1] * lambda;

                if (i > 0)
                {
                    var prev = joints[i] - joints[i - 1];
                    var cur = joints[i + 1] - joints[i];
                    if (prev.LengthSquared > Epsilon && cur.LengthSquared > Epsilon)
                    {
                        joints[i + 1] = joints[i]
                            + ClampToJointLimit(prev.Normalized, reference, cur, limits[i]);
                    }
                }
            }

            if (float3.Distance(joints[n - 1], target) < tolerance)
                break;
        }
    }

    // keeps the length of dir, rotates about the axis perpendicular to both
    // so a clamped bone stays in its bend plane and the chain doesnt twist sideways to obey the limit -xlinka
    private static float3 ClampToCone(float3 axis, float3 dir, float maxAngle)
    {
        float length = dir.Length;
        if (length < Epsilon)
            return dir;

        float3 unit = dir / length;
        float cos = float3.Dot(axis, unit);
        cos = MathF.Max(-1f, MathF.Min(1f, cos));
        float angle = MathF.Acos(cos);
        if (angle <= maxAngle)
            return dir;

        float3 perp = float3.Cross(axis, unit);
        if (perp.LengthSquared < Epsilon)
        {
            // exactly opposed, any perpendicular works, the bone is folded straight back anyway
            perp = float3.Cross(axis, float3.Up);
            if (perp.LengthSquared < Epsilon)
                perp = float3.Cross(axis, float3.Right);
            if (perp.LengthSquared < Epsilon)
                return dir;
        }

        return floatQ.AxisAngle(perp.Normalized, maxAngle) * axis * length;
    }

    public static void ReconcilePinnedEnds(
        float3[] joints,
        float[] lengths,
        float3 root,
        float3 end,
        int iterations = 2)
    {
        int n = joints.Length;
        if (n < 3 || lengths.Length < n - 1)
            return;

        for (int iter = 0; iter < iterations; iter++)
        {
            joints[n - 1] = end;
            for (int i = n - 2; i >= 1; i--)
            {
                float r = float3.Distance(joints[i + 1], joints[i]);
                if (r < Epsilon) continue;
                float lambda = lengths[i] / r;
                joints[i] = joints[i + 1] * (1f - lambda) + joints[i] * lambda;
            }

            joints[0] = root;
            for (int i = 0; i < n - 1; i++)
            {
                float r = float3.Distance(joints[i + 1], joints[i]);
                if (r < Epsilon) continue;
                float lambda = lengths[i] / r;
                joints[i + 1] = joints[i] * (1f - lambda) + joints[i + 1] * lambda;
            }
        }

        joints[n - 1] = end;
    }

    // hinge plane in both passes but only clamp angles root-to-end or the bloody chain can lock up
    // keep the best error cos constrained FABRIK can get worse on the next iteration
    // nudge stalled hinges toward flex without widening limits and leave end-pin error in the root segment - xlinka
    public struct HingeLimit
    {
        // all radians, signed about the chains plane normal by the right-hand rule, from the parent bone direction to this bones
        public float Rest;
        public float Min;
        public float Max;
        // +1 or -1, the side the joint folds toward
        // Rest has the same sign unless the joint is authored nearly straight, then the caller picks
        public float FlexSign;
        public bool Active;

        public float FlexLimit => FlexSign >= 0f ? Max : Min;
        public float ExtendLimit => FlexSign >= 0f ? Min : Max;

        // extensionLimit and flexLimit are FOLD-SIDE, positive = more fold so extension is the smaller number
        // converted to the signed frame here so callers treat every joint the same whichever way its zigzag points
        public static HingeLimit Create(float rest, float flexSign, float extensionLimit, float flexLimit)
        {
            var h = new HingeLimit { Rest = rest, FlexSign = flexSign >= 0f ? 1f : -1f, Active = true };
            float lo = MathF.Min(extensionLimit, flexLimit);
            float hi = MathF.Max(extensionLimit, flexLimit);
            if (h.FlexSign > 0f)
            {
                h.Min = lo;
                h.Max = hi;
            }
            else
            {
                h.Min = -hi;
                h.Max = -lo;
            }
            return h;
        }
    }

    public struct HingeSolveStats
    {
        public int Iterations;
        public int BestIteration;
        public int Nudges;
        public bool Stalled;
        public bool Converged;
        public bool EndPinned;
        // end error of the best iterate BEFORE the end-pin pass, the honest convergence number
        public float EndError;
    }

    // both in the plane perpendicular to `axis`
    // rotating `from` by the result about `axis`, right-hand rule same as floatQ.AxisAngle, lands on `to`
    public static float SignedAngle(float3 from, float3 to, float3 axis)
        => MathF.Atan2(float3.Dot(float3.Cross(from, to), axis), float3.Dot(from, to));

    // Rodrigues with the axis term dropped, exact only for a unit vector already in the plane perpendicular to `normal`
    public static float3 RotateInPlane(float3 unitInPlane, float3 normal, float angle)
        => unitInPlane * MathF.Cos(angle) + float3.Cross(normal, unitInPlane) * MathF.Sin(angle);

    public static float ClampAngleWrapped(float angle, float min, float max)
    {
        if (angle >= min && angle <= max)
            return angle;
        float toMin = MathF.Abs(WrapPi(angle - min));
        float toMax = MathF.Abs(WrapPi(angle - max));
        return toMin <= toMax ? min : max;
    }

    private static float WrapPi(float angle)
    {
        while (angle > MathF.PI) angle -= MathF.PI * 2f;
        while (angle < -MathF.PI) angle += MathF.PI * 2f;
        return angle;
    }

    // limits[i] applies to the bone LEAVING joint i, measured against the bone arriving at it
    // entry 0 is only measured with hasRootReference, against rootReference which is the girdle bone carrying the
    // chain root
    // best is caller-owned scratch, at least joints.Length, so no per-call allocs. returns the best end error seen
    public static float SolveHingeChain(
        float3[] joints,
        float[] lengths,
        float3 target,
        float3 planeNormal,
        HingeLimit[] limits,
        bool hasRootReference,
        float3 rootReference,
        float3[] best,
        out HingeSolveStats stats,
        int iterations = 10,
        float tolerance = 0.0005f,
        float stallNudgeRadians = 0.05f,
        int maxNudges = 2,
        float endPinMaxError = -1f)
    {
        stats = default;
        int n = joints.Length;
        if (n < 2 || lengths.Length < n - 1 || best == null || best.Length < n || limits == null || limits.Length < n - 1)
            return float.MaxValue;

        float3 root = joints[0];
        bool planar = planeNormal.LengthSquared > Epsilon;
        float3 normal = planar ? planeNormal.Normalized : float3.Zero;

        // callers pass an in-plane target, project it anyway
        // one dot product and an off-plane bend hint cant make the solve chase an unreachable point
        if (planar)
        {
            float3 offset = target - root;
            target = root + (offset - normal * float3.Dot(offset, normal));
        }

        float3 rootRef = float3.Zero;
        bool useRootRef = hasRootReference && limits[0].Active;
        if (useRootRef)
        {
            rootRef = rootReference;
            if (planar)
                rootRef -= normal * float3.Dot(rootRef, normal);
            if (rootRef.LengthSquared < Epsilon)
                useRootRef = false;
            else
                rootRef = rootRef.Normalized;
        }

        float stallEpsilon = tolerance * 0.1f;
        float bestErr = float.MaxValue;
        float prevErr = float.MaxValue;
        int iter = 0;
        for (; iter < iterations; iter++)
        {
            // backward, end to target, walk toward root. plane only, no angular clamp here
            joints[n - 1] = target;
            for (int i = n - 2; i >= 0; i--)
            {
                float3 d = joints[i] - joints[i + 1];
                if (planar)
                    d -= normal * float3.Dot(d, normal);
                float r = d.Length;
                if (r < Epsilon)
                    continue;
                joints[i] = joints[i + 1] + d * (lengths[i] / r);
            }

            // forward, root fixed, walk toward end. plane AND signed hinge range
            joints[0] = root;
            ForwardHingePass(joints, lengths, limits, normal, planar, useRootRef, rootRef);

            float err = float3.Distance(joints[n - 1], target);
            if (err < bestErr)
            {
                bestErr = err;
                stats.BestIteration = iter;
                Array.Copy(joints, best, n);
            }

            if (err < tolerance)
            {
                stats.Converged = true;
                iter++;
                break;
            }

            // stalled = no improvement worth an iteration, absolute OR relative
            // a chain creeping at a limit it cant pass gains a hair per pass forever, thats a stall
            if (prevErr - err < MathF.Max(stallEpsilon, err * 0.02f))
            {
                if (stats.Nudges < maxNudges && stallNudgeRadians > 0f)
                {
                    NudgeTowardFlex(joints, lengths, limits, normal, planar, useRootRef, rootRef, stallNudgeRadians);
                    stats.Nudges++;
                    prevErr = float.MaxValue;
                    continue;
                }
                stats.Stalled = true;
                iter++;
                break;
            }
            prevErr = err;
        }
        stats.Iterations = iter;
        stats.EndError = bestErr;

        if (bestErr < float.MaxValue)
            Array.Copy(best, joints, n);

        // unequal links can need one hinge to unfold while another folds, a uniform flex nudge cant escape that
        // refine each hinge independently within its range
        if (planar && bestErr > tolerance && bestErr < float.MaxValue)
        {
            if (stats.Stalled)
            {
                for (int joint = n - 2; joint >= 1; joint--)
                {
                    if (!limits[joint].Active)
                        continue;
                    for (int sample = 0; sample <= 8; sample++)
                    {
                        Array.Copy(best, joints, n);
                        float3 pivot = joints[joint];
                        float3 incoming = pivot - joints[joint - 1];
                        float3 outgoing = joints[joint + 1] - pivot;
                        if (incoming.LengthSquared < 1e-12f || outgoing.LengthSquared < 1e-12f)
                            continue;
                        float current = SignedAngle(incoming.Normalized, outgoing.Normalized, normal);
                        float candidate = limits[joint].Min + (limits[joint].Max - limits[joint].Min) * (sample / 8f);
                        floatQ rotation = floatQ.AxisAngleRad(normal, candidate - current);
                        for (int child = joint + 1; child < n; child++)
                            joints[child] = pivot + rotation * (joints[child] - pivot);

                        float3 end = joints[n - 1] - root;
                        float3 goal = target - root;
                        if (end.LengthSquared < 1e-12f || goal.LengthSquared < 1e-12f)
                            continue;
                        float aim = SignedAngle(end.Normalized, goal.Normalized, normal);
                        if (useRootRef)
                        {
                            float rootAngle = SignedAngle(rootRef, (joints[1] - root).Normalized, normal);
                            aim = System.Math.Clamp(rootAngle + aim, limits[0].Min, limits[0].Max) - rootAngle;
                        }
                        rotation = floatQ.AxisAngleRad(normal, aim);
                        for (int child = 1; child < n; child++)
                            joints[child] = root + rotation * (joints[child] - root);
                        float error = float3.Distance(joints[n - 1], target);
                        if (error < bestErr)
                        {
                            bestErr = error;
                            Array.Copy(joints, best, n);
                        }
                    }
                }
                Array.Copy(best, joints, n);
            }
            for (int pass = 0; pass < 24; pass++)
            {
                float previous = bestErr;
                for (int joint = n - 2; joint >= 0; joint--)
                {
                    float3 pivot = joints[joint];
                    float3 end = joints[n - 1] - pivot;
                    float3 goal = target - pivot;
                    if (end.LengthSquared < 1e-12f || goal.LengthSquared < 1e-12f)
                        continue;
                    float angle = SignedAngle(end.Normalized, goal.Normalized, normal);
                    if (limits[joint].Active && (joint > 0 || useRootRef))
                    {
                        float3 incoming = joint > 0 ? joints[joint] - joints[joint - 1] : rootRef;
                        float3 outgoing = joints[joint + 1] - pivot;
                        if (incoming.LengthSquared < 1e-12f || outgoing.LengthSquared < 1e-12f)
                            continue;
                        float current = SignedAngle(incoming.Normalized, outgoing.Normalized, normal);
                        angle = System.Math.Clamp(current + angle, limits[joint].Min, limits[joint].Max) - current;
                    }
                    if (MathF.Abs(angle) < 1e-7f)
                        continue;
                    floatQ rotation = floatQ.AxisAngleRad(normal, angle);
                    for (int child = joint + 1; child < n; child++)
                        joints[child] = pivot + rotation * (joints[child] - pivot);
                }

                float error = float3.Distance(joints[n - 1], target);
                stats.Iterations++;
                if (error < bestErr)
                {
                    bestErr = error;
                    Array.Copy(joints, best, n);
                }
                if (bestErr <= tolerance || previous - bestErr <= tolerance * 0.01f)
                    break;
            }
            Array.Copy(best, joints, n);
            stats.EndError = bestErr;
            stats.Converged = bestErr <= tolerance;
            stats.Stalled = !stats.Converged;
        }

        // end-pin, root NOT moved, whatever rotation cant absorb sits in the root segments length
        // gated on a small residual, no angular clamp here so a stalled solve would fold a hock straight through itself -xlinka
        if (endPinMaxError < 0f)
        {
            float total = 0f;
            for (int i = 0; i < n - 1; i++)
                total += lengths[i];
            endPinMaxError = total * 0.02f;
        }
        if (bestErr <= endPinMaxError)
        {
            joints[n - 1] = target;
            for (int i = n - 2; i >= 1; i--)
            {
                float3 d = joints[i] - joints[i + 1];
                if (planar)
                    d -= normal * float3.Dot(d, normal);
                float r = d.Length;
                if (r < Epsilon)
                    continue;
                joints[i] = joints[i + 1] + d * (lengths[i] / r);
            }
            joints[0] = root;
            stats.EndPinned = true;
        }

        return bestErr;
    }

    // seed the span first, constrained FABRIK fucking deadlocks on a crouch from the rest span -xlinka
    public static float SeedPlanarFold(
        float3[] joints,
        float[] lengths,
        HingeLimit[] limits,
        float3 root,
        float3 target,
        float3 planeNormal,
        bool hasRootReference,
        float3 rootReference,
        int bisections = 12)
    {
        int n = joints.Length;
        if (n < 3 || lengths.Length < n - 1 || limits == null || limits.Length < n - 1)
            return 0f;
        if (planeNormal.LengthSquared < Epsilon)
            return 0f;
        float3 normal = planeNormal.Normalized;

        float3 toGoal = target - root;
        toGoal -= normal * float3.Dot(toGoal, normal);
        float dist = toGoal.Length;
        if (dist < Epsilon)
            return 0f;

        float3 d0 = joints[1] - joints[0];
        d0 -= normal * float3.Dot(d0, normal);
        d0 = d0.LengthSquared > Epsilon ? d0.Normalized : toGoal / dist;

        float3 rootRef = float3.Zero;
        if (hasRootReference && limits[0].Active)
        {
            rootRef = rootReference - normal * float3.Dot(rootReference, normal);
            rootRef = rootRef.LengthSquared > Epsilon ? rootRef.Normalized : float3.Zero;
        }

        float span0 = BuildFolded(joints, lengths, limits, root, d0, normal, rootRef, 0f);
        float delta = 0f;
        if (MathF.Abs(span0 - dist) > 1e-4f)
        {
            float lo, hi;
            if (dist < span0)
            {
                lo = 0f;
                hi = MathF.PI;
            }
            else
            {
                lo = -MathF.PI;
                hi = 0f;
            }
            float fLo = BuildFolded(joints, lengths, limits, root, d0, normal, rootRef, lo) - dist;
            float fHi = BuildFolded(joints, lengths, limits, root, d0, normal, rootRef, hi) - dist;
            if (fLo * fHi > 0f)
            {
                // no crossing inside the ranges, the chain cant reach that span
                // take the nearest end and let the solve report the residual
                delta = MathF.Abs(fLo) <= MathF.Abs(fHi) ? lo : hi;
            }
            else
            {
                for (int k = 0; k < bisections; k++)
                {
                    float mid = (lo + hi) * 0.5f;
                    float fMid = BuildFolded(joints, lengths, limits, root, d0, normal, rootRef, mid) - dist;
                    if (fMid * fLo > 0f)
                    {
                        lo = mid;
                        fLo = fMid;
                    }
                    else
                    {
                        hi = mid;
                        fHi = fMid;
                    }
                }
                delta = (lo + hi) * 0.5f;
            }
        }

        BuildFolded(joints, lengths, limits, root, d0, normal, rootRef, delta);

        float3 end = joints[n - 1] - root;
        if (end.LengthSquared > Epsilon)
        {
            floatQ aim = FromToRotation(end, toGoal, normal);
            for (int i = 1; i < n; i++)
                joints[i] = root + aim * (joints[i] - root);
        }
        return delta;
    }

    private static float BuildFolded(
        float3[] joints, float[] lengths, HingeLimit[] limits,
        float3 root, float3 d0, float3 normal, float3 rootRef, float extraFold)
    {
        int n = joints.Length;
        joints[0] = root;
        float3 dir = d0;
        if (limits[0].Active && rootRef.LengthSquared > 0.5f)
        {
            float a0 = MathF.Max(limits[0].Min, MathF.Min(limits[0].Max, limits[0].Rest + limits[0].FlexSign * extraFold));
            dir = RotateInPlane(rootRef, normal, a0);
        }
        joints[1] = root + dir * lengths[0];
        for (int i = 1; i < n - 1; i++)
        {
            if (limits[i].Active)
            {
                float a = MathF.Max(limits[i].Min, MathF.Min(limits[i].Max, limits[i].Rest + limits[i].FlexSign * extraFold));
                dir = RotateInPlane(dir, normal, a);
            }
            joints[i + 1] = joints[i] + dir * lengths[i];
        }
        return float3.Distance(joints[n - 1], root);
    }

    private static void ForwardHingePass(
        float3[] joints, float[] lengths, HingeLimit[] limits,
        float3 normal, bool planar, bool useRootRef, float3 rootRef)
    {
        int n = joints.Length;
        for (int i = 0; i < n - 1; i++)
        {
            float3 d = joints[i + 1] - joints[i];
            if (planar)
                d -= normal * float3.Dot(d, normal);
            float r = d.Length;
            if (r < Epsilon)
                continue;
            float3 u = d / r;

            if (planar && limits[i].Active)
            {
                float3 p;
                if (i > 0)
                {
                    p = joints[i] - joints[i - 1];
                    p -= normal * float3.Dot(p, normal);
                    if (p.LengthSquared < Epsilon)
                        p = float3.Zero;
                    else
                        p = p.Normalized;
                }
                else
                {
                    p = useRootRef ? rootRef : float3.Zero;
                }

                if (p.LengthSquared > 0.5f)
                {
                    float angle = SignedAngle(p, u, normal);
                    float clamped = ClampAngleWrapped(angle, limits[i].Min, limits[i].Max);
                    if (clamped != angle)
                        u = RotateInPlane(p, normal, clamped);
                }
            }

            joints[i + 1] = joints[i] + u * lengths[i];
        }
    }

    private static void NudgeTowardFlex(
        float3[] joints, float[] lengths, HingeLimit[] limits,
        float3 normal, bool planar, bool useRootRef, float3 rootRef, float nudge)
    {
        if (!planar)
            return;

        int n = joints.Length;
        float3 prevOldPos = joints[0];
        float3 prevDir = useRootRef ? rootRef : float3.Zero;
        for (int i = 0; i < n - 1; i++)
        {
            float3 d = joints[i + 1] - prevOldPos;
            d -= normal * float3.Dot(d, normal);
            float r = d.Length;
            float3 u = r > Epsilon ? d / r : prevDir;
            if (u.LengthSquared < Epsilon)
            {
                prevOldPos = joints[i + 1];
                continue;
            }

            if (limits[i].Active && prevDir.LengthSquared > 0.5f)
            {
                float angle = SignedAngle(prevDir, u, normal);
                float target = ClampAngleWrapped(angle + limits[i].FlexSign * nudge, limits[i].Min, limits[i].Max);
                if (MathF.Abs(target - angle) > 1e-6f)
                    u = RotateInPlane(prevDir, normal, target);
            }

            prevOldPos = joints[i + 1];
            joints[i + 1] = joints[i] + u * lengths[i];
            prevDir = u;
        }
    }

    // analytic 3-joint solve. root fixed, end to target clamped to reach, mid ie elbow/knee bends toward pole
    public static void SolveTwoBone(
        float3 root,
        float3 pole,
        float3 target,
        float upperLength,
        float lowerLength,
        out float3 mid,
        out float3 end)
    {
        float3 toTarget = target - root;
        float reach = upperLength + lowerLength;
        float maxReach = reach * MaxReachFraction;
        float dist = toTarget.Length;

        // clamp keeps the law of cosines valid and a slight bend in the limb so it doesnt lock
        float clampedDist = MathF.Max(Epsilon, MathF.Min(dist, maxReach));
        float3 dir = dist > Epsilon ? toTarget / dist : float3.Backward;

        // angle at the root between the upper bone and root->target
        float cosRoot = (upperLength * upperLength + clampedDist * clampedDist - lowerLength * lowerLength)
                        / (2f * upperLength * clampedDist);
        cosRoot = MathF.Max(-1f, MathF.Min(1f, cosRoot));
        float angleRoot = MathF.Acos(cosRoot);

        // bend axis is perpendicular to dir, in the plane containing the pole
        float3 poleDir = pole - root;
        float3 bendAxis = float3.Cross(dir, poleDir);
        if (bendAxis.LengthSquared < Epsilon)
        {
            // pole degenerate or colinear, pick a stable perpendicular
            bendAxis = float3.Cross(dir, float3.Up);
            if (bendAxis.LengthSquared < Epsilon)
                bendAxis = float3.Cross(dir, float3.Right);
        }
        bendAxis = bendAxis.Normalized;

        float3 upperDir = floatQ.AxisAngle(bendAxis, angleRoot) * dir;
        mid = root + upperDir * upperLength;

        // end at clamped reach along root->target so the limb never over-extends, keeps a hair of bend
        end = root + dir * MathF.Min(dist, maxReach);

        // re-anchor the lower bone, keep mid, end at lowerLength from mid along (target - mid)
        float3 midToEnd = end - mid;
        float midEndLen = midToEnd.Length;
        if (midEndLen > Epsilon)
            end = mid + midToEnd / midEndLen * lowerLength;
    }

    public static void SolveTwoBoneBend(
        float3 root,
        float3 target,
        float upperLength,
        float lowerLength,
        float3 bend,
        bool bendIsPoint,
        float3 fallbackBend,
        out float3 mid,
        out float3 end)
    {
        float3 toTarget = target - root;
        float dist = toTarget.Length;
        float3 axis = dist > Epsilon ? toTarget / dist : float3.Down;

        float denom = 2f * dist * upperLength;
        float cosRoot = denom > Epsilon
            ? (dist * dist + upperLength * upperLength - lowerLength * lowerLength) / denom
            : 2f;

        float3 midRel;
        float3 endRel;
        if (!(MathF.Abs(cosRoot) < 1f))
        {
            float difference = MathF.Abs(lowerLength - upperLength);
            midRel = dist < difference && upperLength <= lowerLength
                ? -axis * upperLength
                : axis * upperLength;
            float3 midToTarget = toTarget - midRel;
            float3 midDir = midToTarget.LengthSquared > Epsilon ? midToTarget.Normalized : axis;
            endRel = midRel + midDir * lowerLength;
        }
        else
        {
            float along = upperLength * cosRoot;
            float across = upperLength * MathF.Sqrt(MathF.Max(0f, 1f - cosRoot * cosRoot));
            float3 foot = axis * along;
            float3 bendDir = bendIsPoint ? (bend - root) - foot : bend;
            float3 perp = bendDir - axis * float3.Dot(bendDir, axis);
            if (perp.LengthSquared < Epsilon)
            {
                perp = fallbackBend - axis * float3.Dot(fallbackBend, axis);
                if (perp.LengthSquared < Epsilon)
                {
                    perp = float3.Cross(axis, float3.Up);
                    if (perp.LengthSquared < Epsilon)
                        perp = float3.Cross(axis, float3.Right);
                }
            }
            midRel = foot + perp.Normalized * across;
            endRel = toTarget;
        }

        mid = root + midRel;
        end = root + endRel;
    }

    // the turn half way between the two directions, exact down to the smallest angle. an acos of a dot this close to
    // one with a cut off a hair under one takes every turn under a quarter of a degree as none, then a spine aimed a
    // hair at a time steps a millimetre every few frames - xlinka
    private static floatQ HalfWay(float3 f, float3 t, float d)
    {
        float3 c = float3.Cross(f, t);
        var q = new floatQ(c.x, c.y, c.z, 1f + d);
        float length = q.Length;
        return length > 1e-12f ? new floatQ(q.x / length, q.y / length, q.z / length, q.w / length) : floatQ.Identity;
    }

    // both non-zero, normalized internally -xlinka
    public static floatQ FromToRotation(float3 from, float3 to)
    {
        float3 f = from.Normalized;
        float3 t = to.Normalized;
        float d = float3.Dot(f, t);

        if (d <= -1f + Epsilon)
        {
            // opposite, 180 about any perpendicular axis
            float3 axis = float3.Cross(float3.Up, f);
            if (axis.LengthSquared < Epsilon)
                axis = float3.Cross(float3.Right, f);
            return floatQ.AxisAngle(axis.Normalized, MathF.PI);
        }

        return HalfWay(f, t, d);
    }

    public static floatQ FromToRotation(float3 from, float3 to, float3 fallbackAxis)
    {
        float3 f = from.Normalized;
        float3 t = to.Normalized;
        float d = float3.Dot(f, t);

        if (d <= -1f + Epsilon)
        {
            float3 axis = fallbackAxis;
            if (axis.LengthSquared < Epsilon)
            {
                axis = float3.Cross(float3.Up, f);
                if (axis.LengthSquared < Epsilon)
                    axis = float3.Cross(float3.Right, f);
            }
            return floatQ.AxisAngle(axis.Normalized, MathF.PI);
        }

        return HalfWay(f, t, d);
    }
}
