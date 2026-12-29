// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Components;
using Lumora.Core.Math;

namespace Lumora.Core.Assets.Interop.Unity;

// multi-child root holds still. root shared by two chains too, else each takes the other's swing as rest -xlinka
public static partial class UnityAvatarBuilder
{
    private static void ApplyPhysBone(SpringChain chain, UnityDocument doc, float unit, bool rootHolds)
    {
        bool advanced = (doc["integrationType"]?.Int() ?? 0) == 1;
        bool squishy = (doc["version"]?.Int() ?? 0) >= 1;

        chain.RelativeMotion.Value = true;
        chain.InertiaPull.Value = 0f;
        chain.SwingRoot.Value = !rootHolds;

        float pull = Clamp01(doc["pull"]?.Float(0.2f) ?? 0.2f);
        chain.Elasticity.Value = pull * 3600f;
        Profile(chain.ElasticityCurve, doc["pullCurve"], m => m);

        float spring = Clamp01(doc["spring"]?.Float(0.2f) ?? 0.2f);
        float rate = MathF.Max(Decay(spring), 0.01f);
        chain.Damping.Value = rate;
        Profile(chain.DampingCurve, doc["springCurve"], m => Decay(spring * m) / rate);

        chain.Stiffness.Value = advanced ? Clamp01(doc["stiffness"]?.Float(0.2f) ?? 0.2f) : 0f;
        if (advanced)
            Profile(chain.StiffnessCurve, doc["stiffnessCurve"], m => m);

        float gravity = doc["gravity"]?.Float() ?? 0f;
        if (squishy)
        {
            chain.Gravity.Value = float3.Zero;
            chain.Sag.Value = System.Math.Clamp(gravity, -1f, 1f);
            chain.SagFalloff.Value = Clamp01(doc["gravityFalloff"]?.Float() ?? 0f);
        }
        else
        {
            chain.Gravity.Value = new float3(0f, -gravity * 9.81f, 0f);
        }
        Profile(chain.GravityCurve, doc["gravityCurve"], m => m);

        chain.Inertia.Value = Clamp01(doc["immobile"]?.Float() ?? 0f);
        Profile(chain.InertiaCurve, doc["immobileCurve"], m => m);

        chain.BoneRadius.Value = (doc["radius"]?.Float() ?? 0f) / unit;
        Profile(chain.RadiusCurve, doc["radiusCurve"], m => m);

        var end = Vector(doc["endpointPosition"]);
        chain.SimulateTips.Value = end.LengthSquared > 1e-10f;
        chain.EndOffset.Value = Mirror(end) / unit;

        chain.Limit.Value = (doc["limitType"]?.Int() ?? 0) switch
        {
            1 => SpringChainLimit.Cone,
            2 => SpringChainLimit.Hinge,
            3 => SpringChainLimit.Polar,
            _ => SpringChainLimit.None,
        };
        chain.LimitSideCurve.Clear();
        chain.LimitRotationCurve.Clear();
        if (chain.Limit.Value != SpringChainLimit.None)
        {
            chain.LimitAngle.Value = MathF.Max(doc["maxAngleX"]?.Float(45f) ?? 45f, 0f);
            chain.LimitAngleSide.Value = MathF.Max(doc["maxAngleZ"]?.Float(45f) ?? 45f, 0f);
            chain.LimitRotation.Value = LimitTurn(Vector(doc["limitRotation"]));
            Profile(chain.LimitCurve, doc["maxAngleXCurve"], m => m);
            // a polar limit's side angle has a curve of its own, an empty side list would ride the first one
            if (chain.Limit.Value == SpringChainLimit.Polar)
            {
                Profile(chain.LimitSideCurve, doc["maxAngleZCurve"], m => m);
                if (chain.LimitSideCurve.Count == 0 && chain.LimitCurve.Count > 0)
                {
                    chain.LimitSideCurve.Add(new float2(0f, 1f));
                    chain.LimitSideCurve.Add(new float2(1f, 1f));
                }
            }
            TurnProfile(chain.LimitRotationCurve, doc);
        }

        float stretch = doc["maxStretch"]?.Float() ?? 0f;
        chain.MaxStretch.Value = float.IsFinite(stretch) ? System.Math.Clamp(stretch, 0f, MaxStretchShare) : (stretch > 0f ? MaxStretchShare : 0f);
        Profile(chain.StretchCurve, doc["maxStretchCurve"], m => m);
        if (squishy)
        {
            chain.MaxSquish.Value = Clamp01(doc["maxSquish"]?.Float() ?? 0f);
            Profile(chain.SquishCurve, doc["maxSquishCurve"], m => m);
            chain.StretchMotion.Value = Clamp01(doc["stretchMotion"]?.Float() ?? 0f);
            Profile(chain.StretchMotionCurve, doc["stretchMotionCurve"], m => m);
        }
        else
        {
            chain.MaxSquish.Value = 0f;
            chain.SquishCurve.Clear();
            chain.StretchMotion.Value = 0f;
            chain.StretchMotionCurve.Clear();
        }

        chain.FollowAnimation.Value = (doc["isAnimated"]?.Int() ?? 0) != 0;
        chain.AllowGrab.Value = (doc["allowGrabbing"]?.Int(1) ?? 1) != 0;
        chain.GrabFollow.Value = Clamp01(doc["grabMovement"]?.Float(0.5f) ?? 0.5f);
        chain.GrabSnapToHand.Value = (doc["snapToHand"]?.Int() ?? 0) != 0;

        // touchers = 0 none, 1 all, 2 per filter. all covers other users hands and the wearers own, not heads
        int collision = doc["allowCollision"]?.Int(1) ?? 1;
        var filter = doc["collisionFilter"];
        chain.CollideWithPlayers.Value = collision == 1 || collision == 2 && (filter?["allowOthers"]?.Int(1) ?? 1) != 0;
        chain.CollideWithOwnHands.Value = collision == 1 || collision == 2 && (filter?["allowSelf"]?.Int(1) ?? 1) != 0;
        chain.HitsOwnBody.Value = false;

        chain.InertiaTravelOnly.Value = (doc["immobileType"]?.Int() ?? 0) == 1;
        chain.RootFork.Value = (doc["multiChildType"]?.Int() ?? 0) switch
        {
            1 => SpringChainFork.First,
            2 => SpringChainFork.Average,
            _ => SpringChainFork.Hold,
        };
    }

    // unbounded stretch is capped at 100x the bone length
    private const float MaxStretchShare = 100f;

    // decay rate for a share kept per 60 Hz frame. 0 kept is clamped to 0.02, like a frame of decay
    private static float Decay(float kept) => -MathF.Log(System.Math.Clamp(kept, 0.02f, 1f)) * 60f;

    private static float Clamp01(float value) => System.Math.Clamp(value, 0f, 1f);

    // curve along the chain sampled at even steps through its keys, mapped to our multiplier. flat at 1 leaves the list empty
    private static void Profile(SyncFieldList<float2> into, UnityNode? source, Func<float, float> map)
    {
        into.Clear();
        if (CurveOf(source) is not { } curve)
            return;
        var points = new List<float2>(Steps + 1);
        bool flat = true;
        for (int i = 0; i <= Steps; i++)
        {
            float t = i / (float)Steps;
            float value = map(curve.Sample(t));
            if (!float.IsFinite(value))
                value = 1f;
            flat &= MathF.Abs(value - 1f) < 1e-4f;
            points.Add(new float2(t, value));
        }
        if (flat)
            return;
        foreach (var point in points)
            into.Add(point);
    }

    private const int Steps = 8;

    // keys in time order, null for an empty curve, which counts as flat at 1
    private static UnityAnimationClip.FloatCurve? CurveOf(UnityNode? source)
    {
        if (source?["m_Curve"] is not UnitySeq keys || keys.Items.Count == 0)
            return null;
        var curve = new UnityAnimationClip.FloatCurve();
        foreach (var key in keys.Items)
            curve.Keys.Add(new UnityAnimationClip.Key(key["time"]?.Float() ?? 0f, key["value"]?.Float() ?? 0f,
                key["inSlope"]?.Float() ?? 0f, key["outSlope"]?.Float() ?? 0f));
        curve.Keys.Sort((a, b) => a.Time.CompareTo(b.Time));
        return curve;
    }

    // each axis of the limit's lean has its own curve, ours scales the one whole turn. the share is the scaled turn's
    // angle about the full turn's axis, exact while one axis carries the lean and near enough when two do -xlinka
    private static void TurnProfile(SyncFieldList<float2> into, UnityDocument doc)
    {
        var x = CurveOf(doc["limitRotationXCurve"]);
        var y = CurveOf(doc["limitRotationYCurve"]);
        var z = CurveOf(doc["limitRotationZCurve"]);
        if (x == null && y == null && z == null)
            return;
        var lean = Vector(doc["limitRotation"]);
        var full = LimitTurn(lean);
        var axis = new float3(full.x, full.y, full.z);
        float fullAngle = 2f * MathF.Atan2(axis.Length, full.w);
        if (fullAngle < 1e-4f)
            return;
        axis = axis.Normalized;
        var points = new List<float2>(Steps + 1);
        bool flat = true;
        for (int i = 0; i <= Steps; i++)
        {
            float t = i / (float)Steps;
            var at = LimitTurn(new float3(lean.x * (x?.Sample(t) ?? 1f), lean.y * (y?.Sample(t) ?? 1f), lean.z * (z?.Sample(t) ?? 1f)));
            float share = 2f * MathF.Atan2(float3.Dot(new float3(at.x, at.y, at.z), axis), at.w) / fullAngle;
            if (!float.IsFinite(share))
                share = 1f;
            flat &= MathF.Abs(share - 1f) < 1e-4f;
            points.Add(new float2(t, share));
        }
        if (flat)
            return;
        foreach (var point in points)
            into.Add(point);
    }

    // pitch, yaw, roll in degrees, applied Z then X then Y, then mirrored into ours
    private static floatQ LimitTurn(float3 degrees)
    {
        var e = degrees * (MathF.PI / 180f);
        var q = floatQ.AxisAngle(new float3(0f, 1f, 0f), e.y)
            * floatQ.AxisAngle(new float3(1f, 0f, 0f), e.x)
            * floatQ.AxisAngle(new float3(0f, 0f, 1f), e.z);
        return MirrorRotation(q);
    }

    // chain roots that hold still, ones with more than one child counted before ignores or our colliders are added,
    // and ones shared by more than one chain
    private static HashSet<Slot> HeldRoots(UnityImportCandidate candidate, NodeIndex nodes)
    {
        var uses = new Dictionary<Slot, int>();
        var held = new HashSet<Slot>();
        foreach (var part in candidate.Chains)
        {
            var root = ChainRoot(candidate, part, nodes);
            if (root == null)
                continue;
            uses[root] = uses.TryGetValue(root, out var count) ? count + 1 : 1;
            // only multiChildType 0, ignore, holds the root, the others turn it toward one child or all of them
            if (part.Type == UnityComponentRef.Kind.PhysBone && root.ChildCount > 1 && (part.Doc["multiChildType"]?.Int() ?? 0) == 0)
                held.Add(root);
        }
        foreach (var (root, count) in uses)
            if (count > 1)
                held.Add(root);
        return held;
    }

    // inside collider = the sphere or capsule turned inside out. a plane has no inside so its skipped
    private static ISpringCollider? BuildInside(UnityImportCandidate candidate, UnityComponentRef part, NodeIndex nodes, float unit)
    {
        var doc = part.Doc;
        int shape = doc["shapeType"]?.Int() ?? 0;
        if (shape == 2)
            return null;
        long rootId = doc["rootTransform"]?.Ref.FileId ?? 0;
        var at = rootId != 0 ? candidate.ResolveTransform(rootId) : part.Node;
        var host = at != null ? nodes.Resolve(at) : null;
        float radius = doc["radius"]?.Float() ?? 0f;
        if (host == null || radius <= 0f)
            return null;
        float height = shape == 1 ? doc["height"]?.Float() ?? 0f : 0f;
        var offset = Mirror(Vector(doc["position"])) / unit;
        var rotation = doc["rotation"] is { } r
            ? MirrorRotation(new floatQ(r["x"]?.Float() ?? 0f, r["y"]?.Float() ?? 0f, r["z"]?.Float() ?? 0f, r["w"]?.Float(1f) ?? 1f))
            : floatQ.Identity;
        if (height > radius * 2f)
        {
            var target = host;
            if (!IsIdentity(rotation))
            {
                target = host.AddSlot("Collider");
                target.LocalPosition.Value = offset;
                target.LocalRotation.Value = rotation;
                offset = float3.Zero;
            }
            var capsule = target.AttachComponent<SpringCapsuleCollider>();
            capsule.Radius.Value = radius / unit;
            capsule.Height.Value = height / unit;
            capsule.Offset.Value = offset;
            capsule.Inside.Value = true;
            return capsule;
        }
        var sphere = host.AttachComponent<SpringSphereCollider>();
        sphere.Radius.Value = radius / unit;
        sphere.Offset.Value = offset;
        sphere.Inside.Value = true;
        return sphere;
    }

    // bone chain colliders hit each bone along its length unless bonesAsSpheres is set
    private static void CollideSegments(ISpringCollider? collider, UnityComponentRef? source)
    {
        if (source?.Type != UnityComponentRef.Kind.PhysBoneCollider || (source.Doc["bonesAsSpheres"]?.Int() ?? 0) != 0)
            return;
        switch (collider)
        {
            case SpringSphereCollider sphere when !sphere.Inside.Value:
                sphere.Segments.Value = true;
                break;
            case SpringCapsuleCollider capsule when !capsule.Inside.Value:
                capsule.Segments.Value = true;
                break;
        }
    }

    private static Slot? ChainRoot(UnityImportCandidate candidate, UnityComponentRef part, NodeIndex nodes)
    {
        var doc = part.Doc;
        long rootId = (part.Type == UnityComponentRef.Kind.PhysBone ? doc["rootTransform"] : doc["m_Root"])?.Ref.FileId ?? 0;
        var rootRef = rootId != 0 ? candidate.ResolveTransform(rootId) : part.Node;
        return rootRef != null ? nodes.Resolve(rootRef) : null;
    }
}
