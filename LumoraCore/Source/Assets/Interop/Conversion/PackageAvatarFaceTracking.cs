// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using Lumora.Core.Components;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Logging;
using Lumora.Core.Math;
using Lumora.Core.Persistence;

namespace Lumora.Core.Assets.Interop;

public static partial class PackageObjectImporter
{
    // package expressions we compute, by package name
    private static readonly Dictionary<string, FaceExpression> PackageExpressions = new(StringComparer.Ordinal)
    {
        ["Smile"] = FaceExpression.Smile,
        ["SmileLeft"] = FaceExpression.SmileLeft,
        ["SmileRight"] = FaceExpression.SmileRight,
        ["SmileClosed"] = FaceExpression.SmileClosed,
        ["SmileClosedLeft"] = FaceExpression.SmileClosedLeft,
        ["SmileClosedRight"] = FaceExpression.SmileClosedRight,
        ["Grin"] = FaceExpression.Grin,
        ["GrinLeft"] = FaceExpression.GrinLeft,
        ["GrinRight"] = FaceExpression.GrinRight,
        ["SmirkLeft"] = FaceExpression.SmirkLeft,
        ["SmirkRight"] = FaceExpression.SmirkRight,
        ["Frown"] = FaceExpression.Frown,
        ["FrownLeft"] = FaceExpression.FrownLeft,
        ["FrownRight"] = FaceExpression.FrownRight,
        ["JawOpen"] = FaceExpression.JawOpen,
        ["JawLeft"] = FaceExpression.JawLeft,
        ["JawRight"] = FaceExpression.JawRight,
        ["JawHorizontal"] = FaceExpression.JawSideways,
        ["JawForward"] = FaceExpression.JawForward,
        // pout, cheek suck, lip tuck/roll, the tracker measures each as one action of both sides so either side maps
        // to the same reading
        ["Pout"] = FaceExpression.Pout,
        ["PoutLeft"] = FaceExpression.Pout,
        ["PoutRight"] = FaceExpression.Pout,
        ["CheekPuff"] = FaceExpression.CheekPuff,
        ["CheekPuffLeft"] = FaceExpression.CheekPuffLeft,
        ["CheekPuffRight"] = FaceExpression.CheekPuffRight,
        ["CheekSuck"] = FaceExpression.CheekSuck,
        ["CheekSuckLeft"] = FaceExpression.CheekSuck,
        ["CheekSuckRight"] = FaceExpression.CheekSuck,
        ["LipRaiseUpper"] = FaceExpression.UpperLipRaise,
        ["LipRaiseUpperLeft"] = FaceExpression.UpperLipRaiseLeft,
        ["LipRaiseUpperRight"] = FaceExpression.UpperLipRaiseRight,
        ["LipRaiseLower"] = FaceExpression.LowerLipDown,
        ["LipRaiseLowerLeft"] = FaceExpression.LowerLipDownLeft,
        ["LipRaiseLowerRight"] = FaceExpression.LowerLipDownRight,
        ["LipMoveLeftUpper"] = FaceExpression.UpperLipLeft,
        ["LipMoveRightUpper"] = FaceExpression.UpperLipRight,
        ["LipMoveHorizontalUpper"] = FaceExpression.UpperLipSideways,
        ["LipMoveLeftLower"] = FaceExpression.LowerLipLeft,
        ["LipMoveRightLower"] = FaceExpression.LowerLipRight,
        ["LipMoveHorizontalLower"] = FaceExpression.LowerLipSideways,
        ["LipTopOverturn"] = FaceExpression.UpperLipOverturn,
        ["LipTopLeftOverturn"] = FaceExpression.UpperLipOverturn,
        ["LipTopRightOverturn"] = FaceExpression.UpperLipOverturn,
        ["LipBottomOverturn"] = FaceExpression.LowerLipOverturn,
        ["LipBottomLeftOverturn"] = FaceExpression.LowerLipOverturn,
        ["LipBottomRightOverturn"] = FaceExpression.LowerLipOverturn,
        ["LipUnderlayUpper"] = FaceExpression.UpperLipTuck,
        ["LipUnderlayUpperLeft"] = FaceExpression.UpperLipTuck,
        ["LipUnderlayUpperRight"] = FaceExpression.UpperLipTuck,
        ["LipUnderlayLower"] = FaceExpression.LowerLipTuck,
        ["LipUnderlayLowerLeft"] = FaceExpression.LowerLipTuck,
        ["LipUnderlayLowerRight"] = FaceExpression.LowerLipTuck,
        ["LipOverlayLower"] = FaceExpression.LowerLipOverlay,
        ["LipOverlayLowerLeft"] = FaceExpression.LowerLipOverlay,
        ["LipOverlayLowerRight"] = FaceExpression.LowerLipOverlay,
        ["TongueOut"] = FaceExpression.TongueOut,
        ["TongueRaise"] = FaceExpression.TongueRaise,
        ["TongueExtend"] = FaceExpression.TongueExtend,
        ["TongueUp"] = FaceExpression.TongueUp,
        ["TongueDown"] = FaceExpression.TongueDown,
        ["TongueLeft"] = FaceExpression.TongueLeft,
        ["TongueRight"] = FaceExpression.TongueRight,
        ["TongueVertical"] = FaceExpression.TongueVertical,
        ["TongueHorizontal"] = FaceExpression.TongueSideways,
        ["TongueRoll"] = FaceExpression.TongueRoll,
        ["TongueUpLeft"] = FaceExpression.TongueUpLeft,
        ["TongueUpRight"] = FaceExpression.TongueUpRight,
        ["TongueDownLeft"] = FaceExpression.TongueDownLeft,
        ["TongueDownRight"] = FaceExpression.TongueDownRight,
    };

    // readings of several channels together, the package only shows those when it may estimate
    private static bool Reading(FaceExpression expression) => expression is FaceExpression.SmileClosed or FaceExpression.SmileClosedLeft
        or FaceExpression.SmileClosedRight or FaceExpression.Grin or FaceExpression.GrinLeft or FaceExpression.GrinRight
        or FaceExpression.SmirkLeft or FaceExpression.SmirkRight;

    private static void FinishExpressions(BuildContext context)
    {
        if (context.Expressions.Count == 0)
            return;
        var named = NamedShapeEntries(context);
        var copies = WeightCopies(context);
        foreach (var (driver, data) in context.Expressions)
        {
            if (driver.IsDestroyed)
                continue;

            int stored = 0;
            var byMesh = new List<(SkinnedMeshRenderer Mesh, List<(string Shape, FaceExpression Expression, float2 Range)> Entries)>();
            var untracked = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var entry in StoredEntries(data, "ExpressionDrivers"))
            {
                stored++;
                var name = FaceStored(entry, "Expression") as string ?? "?";
                if (!PackageExpressions.TryGetValue(name, out var expression) || (Reading(expression) && FaceStored(entry, "EstimateIfNotTracked") is false))
                {
                    untracked.Add(name);
                    continue;
                }
                if (ReadId(entry, "Target") is not { } id)
                    continue;
                var range = new float2(ReadNumber(entry, "Min") ?? 0f, ReadNumber(entry, "Max") ?? 1f);
                foreach (var (renderer, shape) in Landing(context, named, copies, id))
                {
                    int at = byMesh.FindIndex(m => ReferenceEquals(m.Mesh, renderer));
                    if (at < 0)
                    {
                        byMesh.Add((renderer, new List<(string, FaceExpression, float2)>()));
                        at = byMesh.Count - 1;
                    }
                    byMesh[at].Entries.Add((shape, expression, range));
                }
            }

            // a driver that names no shapes drives nothing. one whose shapes couldn't be followed keeps guessing by
            // name, not going still
            if (byMesh.Count == 0)
                driver.ExactShapes.Value = stored == 0;
            for (int m = 0; m < byMesh.Count; m++)
            {
                var (mesh, entries) = byMesh[m];
                var target = driver;
                if (m > 0)
                {
                    target = driver.Slot.AttachComponent<MouthExpressionDriver>();
                    target.StrengthMultiplier.Value = driver.StrengthMultiplier.Value;
                }
                target.ShapeMesh.Target = mesh;
                target.ShapeNames.Clear();
                target.ShapeExpressions.Clear();
                target.ShapeRanges.Clear();
                foreach (var (shape, expression, range) in entries)
                {
                    target.ShapeNames.Add(shape);
                    target.ShapeExpressions.Add(expression);
                    target.ShapeRanges.Add(range);
                }
                target.ExactShapes.Value = true;
                Logger.Log($"Package import: face tracking on '{mesh.Slot?.SlotName.Value}' named from the package, {entries.Count} shape(s)");
            }
            if (untracked.Count > 0)
                Logger.Log($"Package import: face tracking on '{driver.Slot?.SlotName.Value}' left out, nothing tracked here measures: {string.Join(", ", untracked)}");
        }
    }

    // face drivers must sit on the avatar slot where equip looks for them
    // only renderer blend weights can be bound here - xlinka
    private static void FinishEyes(Slot root, BuildContext context)
    {
        if (context.EyeParts.Count == 0)
            return;
        var avatar = root.GetComponentInChildren<AvatarForm>()?.Slot;
        if (avatar == null || avatar.IsDestroyed)
            return;
        var named = NamedShapeEntries(context);
        var copies = WeightCopies(context);
        BlinkDriver? blink = null;
        EyeExpressionDriver? eyes = null;
        var unfollowed = new SortedSet<string>(StringComparer.Ordinal);

        foreach (var (type, data) in context.EyeParts)
        {
            if (type == "EyeManager")
            {
                blink ??= avatar.GetComponent<BlinkDriver>() ?? avatar.AttachComponent<BlinkDriver>();
                ApplyEyeManager(avatar, blink, data, context);
                continue;
            }
            if (type == "EyeRotationDriver")
            {
                ApplyEyePivots(avatar, data, context, unfollowed);
                continue;
            }

            foreach (var entry in StoredEntries(data, "Eyes"))
            {
                int side = (FaceStored(entry, "Side") as string) switch { "Left" => 0, "Right" => 1, _ => -1 };
                if (ReadId(entry, "OpenCloseTarget") is { } lid)
                {
                    var hits = Landing(context, named, copies, lid);
                    if (hits.Count == 0)
                        unfollowed.Add("lid");
                    var state = new float2(ReadNumber(entry, "OpenState") ?? 0f, ReadNumber(entry, "ClosedState") ?? 1f);
                    foreach (var (renderer, shape) in hits)
                    {
                        blink ??= avatar.GetComponent<BlinkDriver>() ?? avatar.AttachComponent<BlinkDriver>();
                        blink.LidShapeMeshes.Add(renderer);
                        blink.LidShapeNames.Add(shape);
                        blink.LidShapeSides.Add(side);
                        blink.LidShapeStates.Add(state);
                    }
                }

                // package pupils are in millimetres, 2 to 8. ours are 0 to 1 over the same span
                AddEyeShape("PupilSizeTarget", 0, "PupilSize", 1f / 6f, -2f / 6f);
                AddEyeShape("WidenTarget", 1, "Widen", 1f, 0f);
                AddEyeShape("SqueezeTarget", 2, "Squeeze", 1f, 0f);
                AddEyeShape("FrownTarget", 3, "Frown", 1f, 0f);

                foreach (var other in new[] { "InnerBrowRaiseTarget", "InnerBrowLowerTarget", "OuterBrowRaiseTarget", "OuterBrowLowerTarget",
                    "LookLeft", "LookUp", "LookRight", "LookDown", "PositionOffset", "ProjectionPlanePoint" })
                {
                    if (ReadId(entry, other) != null)
                        unfollowed.Add(other);
                }

                void AddEyeShape(string member, int channel, string range, float scale, float offset)
                {
                    if (ReadId(entry, member) is not { } id)
                        return;
                    var hits = Landing(context, named, copies, id);
                    if (hits.Count == 0)
                    {
                        unfollowed.Add(member);
                        return;
                    }
                    var remap = new float4(
                        (ReadNumber(entry, "MinInput" + range) ?? 0f) * scale + offset,
                        (ReadNumber(entry, "MaxInput" + range) ?? 1f) * scale + offset,
                        ReadNumber(entry, "MinOutput" + range) ?? 0f,
                        ReadNumber(entry, "MaxOutput" + range) ?? 1f);
                    foreach (var (renderer, shape) in hits)
                    {
                        eyes ??= avatar.GetComponent<EyeExpressionDriver>() ?? avatar.AttachComponent<EyeExpressionDriver>();
                        eyes.ShapeMeshes.Add(renderer);
                        eyes.ShapeNames.Add(shape);
                        eyes.ShapeRoles.Add((EyeShapeRole)channel);
                        eyes.ShapeEyes.Add(side == 0 ? FaceSide.Left : side == 1 ? FaceSide.Right : FaceSide.Both);
                        eyes.ShapeRemaps.Add(remap);
                    }
                }
            }
        }

        if (blink != null && blink.LidShapeNames.Count > 0)
            blink.ExactLids.Value = true;
        if (eyes != null && eyes.ShapeNames.Count > 0)
            eyes.ExactShapes.Value = true;
        Logger.Log($"Package import: eyes named from the package, {blink?.LidShapeNames.Count ?? 0} lid shape(s), {eyes?.ShapeNames.Count ?? 0} eye shape(s)"
                 + (unfollowed.Count > 0 ? $"; not followed: {string.Join(", ", unfollowed)}" : ""));
    }

    // package glance direction has left as -X, ours is angles toward the avatars left and up
    private static void ApplyEyeManager(Slot avatar, BlinkDriver blink, DataTreeDictionary data, BuildContext context)
    {
        if (ReadNumber(data, "MinBlinkInterval") is { } shortest && ReadNumber(data, "MaxBlinkInterval") is { } longest && longest >= shortest)
        {
            blink.MinInterval.Value = shortest;
            blink.MaxInterval.Value = longest;
        }
        // speed in shuts per second, opens at the same so a blink lasts two
        if (ReadNumber(data, "BlinkMinSpeed") is { } slow && ReadNumber(data, "BlinkMaxSpeed") is { } fast && slow + fast > 0f)
            blink.BlinkDuration.Value = 2f / ((slow + fast) * 0.5f);

        var gaze = avatar.GetComponent<EyeGazeDriver>() ?? avatar.AttachComponent<EyeGazeDriver>();
        CopyGazeNumber("SaccadeSpeed", gaze.Speed);
        CopyGazeNumber("MinRandomSaccadeInterval", gaze.SaccadeMinInterval);
        CopyGazeNumber("MaxRandomSaccadeInterval", gaze.SaccadeMaxInterval);
        CopyGazeNumber("MinTargetSaccadeInterval", gaze.TargetMinInterval);
        CopyGazeNumber("MaxTargetSaccadeInterval", gaze.TargetMaxInterval);
        CopyGazeNumber("MaxRandomSaccadeOffset", gaze.SaccadeOffset);
        CopyGazeNumber("UserHeadWeight", gaze.HeadWeight);
        CopyGazeNumber("UserHandWeight", gaze.HandWeight);
        if (ReadId(data, "EyeReference") is { } referenceId && context.ById.TryGetValue(referenceId, out var reference)
            && reference is Slot { IsDestroyed: false } referenceSlot)
        {
            gaze.GazeReference.Target = referenceSlot;
            gaze.FrameTurn.Value = MirroredFront;
        }

        void CopyGazeNumber(string name, Sync<float> target)
        {
            if (ReadNumber(data, name) is { } value && float.IsFinite(value))
                target.Value = MathF.Max(value, 0f);
        }

        var glances = StoredEntries(data, "MiniExpressions").ToList();
        gaze.GlanceAngles.Clear();
        gaze.GlanceWeights.Clear();
        gaze.GlanceDurations.Clear();
        foreach (var glance in glances)
        {
            var d = PackageMemberMapper.ReadNumberArray(glance, "Direction");
            if (d == null || d.Length < 3)
                continue;
            float toLeft = MathF.Atan2(-d[0], MathF.Max(MathF.Abs(d[2]), 1e-4f)) * 180f / MathF.PI;
            float up = MathF.Atan2(d[1], MathF.Sqrt(d[0] * d[0] + d[2] * d[2])) * 180f / MathF.PI;
            gaze.GlanceAngles.Add(new float2(toLeft, up));
            gaze.GlanceWeights.Add(ReadNumber(glance, "Weight") ?? 1f);
            gaze.GlanceDurations.Add(new float2(ReadNumber(glance, "MinDuration") ?? 0.5f, ReadNumber(glance, "MaxDuration") ?? 2f));
        }
        gaze.GlanceChance.Value = ReadNumber(data, "MiniExpressionProbability") ?? 0f;
        gaze.GlanceInterval.Value = ReadNumber(data, "MiniExpressionInterval") ?? 0f;
    }

    // the package's own +Z front after the mirror, its pivots and eye reference look along this in their own frames
    private static floatQ MirroredFront => EyeGazeDriver.Facing(PackageHandedness.Point(float3.Forward), PackageHandedness.Point(float3.Up));

    private static floatQ EyePivotRest(DataTreeDictionary entry, Slot pivot)
    {
        var saved = pivot.LocalRotation.Value;
        bool hasPose = float.IsFinite(saved.LengthSquared) && saved.LengthSquared > 0.25f;
        saved = hasPose ? saved.Normalized : floatQ.Identity;
        var direction = ReadFloat3(entry, "ForwardDirection") ?? ReadFloat3(entry, "Forward");
        var up = ReadFloat3(entry, "Up") ?? float3.Up;
        if (direction is not { } forward || !(float3.Cross(forward, up).LengthSquared > 1e-10f))
            return saved;

        // The slot is already mirrored. Only the raw parent-space axes need converting.
        var rest = PackageHandedness.Rotation(EyeGazeDriver.Facing(forward, up));
        if (!float.IsFinite(rest.LengthSquared))
            return saved;
        // A saved glance can differ from neutral, but it can't be a half turn away.
        if (hasPose && float3.Dot(saved * float3.Forward, rest * float3.Forward) < -0.5f)
            return saved;
        return rest;
    }

    private static void ApplyEyePivots(Slot avatar, DataTreeDictionary data, BuildContext context, SortedSet<string> unfollowed)
    {
        var rig = avatar.GetComponentInChildren<HumanoidRig>() ?? avatar.GetComponent<HumanoidRig>();
        var leftBone = rig?.TryGetBone(Input.BodyNode.LeftEye);
        var rightBone = rig?.TryGetBone(Input.BodyNode.RightEye);
        var unsided = new List<(Slot Pivot, floatQ Straight)>();
        var found = new (Slot Pivot, floatQ Straight)?[2];
        var front = MirroredFront;
        foreach (var entry in StoredEntries(data, "Eyes"))
        {
            if (ReadId(entry, "Root") is not { } id || !context.ById.TryGetValue(id, out var element) || element is not Slot { IsDestroyed: false } pivot)
            {
                unfollowed.Add("eye pivot");
                continue;
            }
            var rest = EyePivotRest(entry, pivot);
            int side = (FaceStored(entry, "Side") as string) switch
            {
                "Left" => 0,
                "Right" => 1,
                _ => HoldsBone(pivot, leftBone) ? 0 : HoldsBone(pivot, rightBone) ? 1 : -1,
            };
            if (side < 0)
                unsided.Add((pivot, rest));
            else
                found[side] ??= (pivot, rest);
        }
        // two holding no rig eye get told apart in the first one's look frame, +X is the avatar's left there
        if (unsided.Count == 2 && found[0] == null && found[1] == null)
        {
            var apart = unsided[0].Pivot.GlobalPosition - unsided[1].Pivot.GlobalPosition;
            var parent = unsided[0].Pivot.Parent?.GlobalRotation ?? floatQ.Identity;
            bool firstIsLeft = ((parent * unsided[0].Straight * front).Inverse * apart).x >= 0f;
            found[0] = unsided[firstIsLeft ? 0 : 1];
            found[1] = unsided[firstIsLeft ? 1 : 0];
        }
        else if (unsided.Count > 0)
        {
            // separate Combined eye drivers still need a side from the head and eye positions - xlinka
            var centre = avatar.GetComponent<EyeGazeDriver>()?.GazeReference.Target
                ?? rig?.TryGetBone(Input.BodyNode.Head) ?? avatar;
            foreach (var eye in unsided)
            {
                var frame = (eye.Pivot.Parent?.GlobalRotation ?? floatQ.Identity) * eye.Straight * front;
                float side = (frame.Inverse * (eye.Pivot.GlobalPosition - centre.GlobalPosition)).x;
                if (MathF.Abs(side) > 1e-5f)
                    found[side > 0f ? 0 : 1] ??= eye;
                else
                    unfollowed.Add("eye turner with no side");
            }
        }
        if (found[0] == null && found[1] == null)
            return;

        var gaze = avatar.GetComponent<EyeGazeDriver>() ?? avatar.AttachComponent<EyeGazeDriver>();
        bool first = !gaze.EyePivots.Value;
        float swing = Setting("MaxSwing", 15f);
        float scale = Setting("EyeMotionScale", 1f);
        float exponent = Setting("EyeMotionExp", 1f);
        gaze.EyePivots.Value = true;
        gaze.ExactEyes.Value = true;
        gaze.FrameTurn.Value = front;
        if (first) gaze.MaxYawDegrees.Value = gaze.MaxPitchDegrees.Value = 0f;
        if (found[0] is var (leftPivot, leftRest))
        {
            if (!first && gaze.LeftEye.Target != null) unfollowed.Add("duplicate left eye turner");
            else
            {
                gaze.LeftEye.Target = leftPivot;
                gaze.LeftEyeRest.Value = leftRest;
                gaze.LeftEyeLimits.Value = new float4(swing, swing, swing, swing);
                gaze.LeftEyeMaxSwing.Value = swing;
                gaze.LeftEyeMotionScale.Value = scale;
                gaze.LeftEyeMotionExponent.Value = exponent;
                leftPivot.LocalRotation.Value = leftRest;
                SetReach();
            }
        }
        if (found[1] is var (rightPivot, rightRest))
        {
            if (!first && gaze.RightEye.Target != null) unfollowed.Add("duplicate right eye turner");
            else
            {
                gaze.RightEye.Target = rightPivot;
                gaze.RightEyeRest.Value = rightRest;
                gaze.RightEyeLimits.Value = new float4(swing, swing, swing, swing);
                gaze.RightEyeMaxSwing.Value = swing;
                gaze.RightEyeMotionScale.Value = scale;
                gaze.RightEyeMotionExponent.Value = exponent;
                rightPivot.LocalRotation.Value = rightRest;
                SetReach();
            }
        }

        float Setting(string name, float fallback)
        {
            var value = ReadNumber(data, name);
            return value.HasValue && float.IsFinite(value.Value) ? MathF.Max(value.Value, 0f) : fallback;
        }
        void SetReach()
        {
            gaze.MaxYawDegrees.Value = MathF.Max(gaze.MaxYawDegrees.Value, swing);
            gaze.MaxPitchDegrees.Value = MathF.Max(gaze.MaxPitchDegrees.Value, swing);
        }
        Logger.Log($"Package import: eyes turn on the pivots '{found[0]?.Pivot.SlotName.Value}' and '{found[1]?.Pivot.SlotName.Value}', "
                 + $"swing {ReadNumber(data, "MaxSwing")?.ToString("0.##") ?? "-"} degrees");
    }

    private static bool HoldsBone(Slot pivot, Slot? bone)
    {
        for (var at = bone; at != null; at = at.Parent)
        {
            if (ReferenceEquals(at, pivot))
                return true;
        }
        return false;
    }

    // every shape a drive at this id reaches, its own plus any a value copy forwards it to, so a second mesh copying
    // the faces lid weights blinks with it
    private static List<(SkinnedMeshRenderer Renderer, string Shape)> Landing(BuildContext context,
        Dictionary<string, (string Renderer, string Shape)> named,
        Dictionary<(SkinnedMeshRenderer, int), List<(SkinnedMeshRenderer, int)>> copies, string id)
    {
        var hits = new List<(SkinnedMeshRenderer, string)>();
        if (ShapeOf(context, named, id) is not var (renderer, shape))
            return hits;
        hits.Add((renderer, shape));
        var seen = new HashSet<(SkinnedMeshRenderer, int)>();
        var queue = new Queue<(SkinnedMeshRenderer, int)>();
        int index = renderer.GetBlendShapeIndex(shape);
        if (index >= 0)
            queue.Enqueue((renderer, index));
        while (queue.Count > 0)
        {
            var at = queue.Dequeue();
            if (!seen.Add(at) || !copies.TryGetValue(at, out var onward))
                continue;
            foreach (var (next, nextIndex) in onward)
            {
                var nextShape = next.BlendShapeName(nextIndex);
                if (!string.IsNullOrEmpty(nextShape) && !seen.Contains((next, nextIndex)))
                {
                    hits.Add((next, nextShape));
                    queue.Enqueue((next, nextIndex));
                }
            }
        }
        return hits;
    }

    private static Dictionary<(SkinnedMeshRenderer, int), List<(SkinnedMeshRenderer, int)>> WeightCopies(BuildContext context)
    {
        var copies = new Dictionary<(SkinnedMeshRenderer, int), List<(SkinnedMeshRenderer, int)>>();
        foreach (var element in context.ById.Values.Distinct())
        {
            if (element is not Components.Utility.CopyValue<float> copy || copy.IsDestroyed
                || WeightOf(copy.Source.Target) is not { } from || WeightOf(copy.Target.Field) is not { } to)
                continue;
            if (!copies.TryGetValue(from, out var list))
                copies[from] = list = new List<(SkinnedMeshRenderer, int)>();
            list.Add(to);
        }
        return copies;
    }

    private static (SkinnedMeshRenderer, int)? WeightOf(IWorldElement? field)
    {
        if (field is not Sync<float> weight || (weight.Parent as Networking.Sync.SyncElement)?.Parent is not SkinnedMeshRenderer renderer
            || renderer.IsDestroyed)
            return null;
        int index = renderer.BlendShapeWeights.IndexOfElement(weight);
        return index >= 0 ? (renderer, index) : null;
    }

    private static IEnumerable<DataTreeDictionary> StoredEntries(DataTreeDictionary data, string member)
    {
        if ((data.TryGetNode(member) as DataTreeDictionary)?.TryGetNode("Data") is not DataTreeList list)
            yield break;
        foreach (var node in list)
        {
            if (node is DataTreeDictionary entry)
                yield return entry;
        }
    }

    private static object? FaceStored(DataTreeDictionary data, string member)
        => ((data.TryGetNode(member) as DataTreeDictionary)?.TryGetNode("Data") as DataTreeValue)?.Value;
}
