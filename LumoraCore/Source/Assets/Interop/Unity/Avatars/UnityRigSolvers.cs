// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Components;
using Lumora.Core.Components.Rig;
using Lumora.Core.Logging;
using Lumora.Core.Math;

namespace Lumora.Core.Assets.Interop.Unity;

// mirror X for vectors and Y Z for cross-product axes
// negate angles about plain axes and swap hinge limits - xlinka
public static partial class UnityAvatarBuilder
{
    // script ids the package format uses for these, and the script file names when the scripts ship inside it
    private static readonly Dictionary<string, string> RigScripts = new(StringComparer.OrdinalIgnoreCase)
    {
        ["5013856973b27429d937d256dc082f2e"] = "Aim",
        ["98b9a1a9e9a934b23a7db351dd9ec69e"] = "Turn",
        ["52af154b35b9e48af96507346dc649ba"] = "Reach",
        ["6fb82f19cc3ce412892b525300de1141"] = "Hub",
        ["4db3c450680fd4c809d5ad90a2f24e5f"] = "Limb",
        ["bfac4fa329d1f4f23814af71a247c14b"] = "Step",
        ["65ace204533ef4c24ac80f11ef8ee8ea"] = "Ground",
        ["b7bc22c0304fa3d4086a2e8e451894ef"] = "StepGround",
        ["e561d2b0d3d2241fd9bc4929a8f64b7f"] = "Twist",
        ["45281828b4c9247558c7c695124d6877"] = "Swing",
        ["484718f2c4ab849829491782b508958a"] = "Hinge",
        ["36737232c1e1646399fa0c8cbc087280"] = "Order",
    };

    private static readonly Dictionary<string, string> RigScriptFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        ["AimIK"] = "Aim",
        ["CCDIK"] = "Turn",
        ["FABRIK"] = "Reach",
        ["FABRIKRoot"] = "Hub",
        ["LimbIK"] = "Limb",
        ["VRIK"] = "Step",
        ["GrounderIK"] = "Ground",
        ["GrounderVRIK"] = "StepGround",
        ["TwistRelaxer"] = "Twist",
        ["RotationLimitAngle"] = "Swing",
        ["RotationLimitHinge"] = "Hinge",
        ["IKExecutionOrder"] = "Order",
    };

    // the rig part a script document is, by its script id, else by the script file shipped in the package, else
    // by the fields only one of them has
    internal static string? RigPartKind(UnityDocument d, UnityPackageArchive? archive)
    {
        var guid = d["m_Script"]?.Ref.Guid;
        if (guid != null)
        {
            if (RigScripts.TryGetValue(guid, out var known))
                return known;
            if (archive != null && archive.ByGuid.TryGetValue(guid, out var asset) && asset.Extension == ".cs"
                && RigScriptFiles.TryGetValue(asset.Name, out var named))
                return named;
        }
        var solver = d["solver"];
        if (solver != null && solver["poleAxis"] != null && solver["clampWeight"] != null && solver["bones"] != null)
            return "Aim";
        if (solver != null && solver["bone1"] != null && solver["bone3"] != null && solver["bendModifier"] != null)
            return "Limb";
        if (d["parentChildCrossfade"] != null && d["twistAngleOffset"] != null)
            return "Twist";
        if (d["IKComponents"] is UnitySeq)
            return "Order";
        return null;
    }

    private sealed partial class FeatureBuilder
    {
        private readonly Dictionary<long, Component> _rigBuilt = new();
        private int _rigCarried;

        public void RigSolvers()
        {
            if (_candidate.RigParts.Count == 0)
                return;
            foreach (var part in _candidate.RigParts)
            {
                try
                {
                    if (CreateRigPart(part) is { } component)
                        _rigBuilt[part.FileId] = component;
                }
                catch (Exception ex)
                {
                    Skip("broken body solvers");
                    Logger.Warn($"UnityPackage: a body solver on '{part.Node.Name}' could not be built: {ex.Message}");
                }
            }
            foreach (var part in _candidate.RigParts)
            {
                if (!_rigBuilt.TryGetValue(part.FileId, out var component))
                    continue;
                try
                {
                    FillRigPart(part, component);
                    component.Enabled.Value = part.Enabled;
                    Script(_result, component.Slot, component);
                    _rigCarried++;
                }
                catch (Exception ex)
                {
                    Skip("broken body solvers");
                    Logger.Warn($"UnityPackage: a body solver on '{part.Node.Name}' could not be filled: {ex.Message}");
                    component.Destroy();
                }
            }
            _result.BodySolvers += _rigCarried;
        }

        private Component? CreateRigPart(UnityComponentRef part)
        {
            var slot = _nodes.Resolve(part.Node);
            if (slot == null)
                return null;
            return part.Feature switch
            {
                "Aim" => slot.AttachComponent<AimChain>(),
                "Turn" => slot.AttachComponent<TurnChain>(),
                "Reach" => slot.AttachComponent<ReachChain>(),
                "Hub" => slot.AttachComponent<ReachHub>(),
                "Limb" => slot.AttachComponent<LimbReach>(),
                "Step" => slot.AttachComponent<StepRig>(),
                "Ground" => slot.AttachComponent<GroundFit>(),
                "Twist" => slot.AttachComponent<TwistSpread>(),
                "Swing" => slot.AttachComponent<SwingLimit>(),
                "Hinge" => slot.AttachComponent<HingeLimit>(),
                "Order" => slot.AttachComponent<SolveOrder>(),
                _ => Unbuilt(part),
            };
        }

        private Component? Unbuilt(UnityComponentRef part)
        {
            Skip(part.Feature == "StepGround" ? "ground fits for the stepping solver" : "body solvers of other kinds");
            return null;
        }

        private T? RigRef<T>(UnityNode? reference) where T : Component
        {
            long id = reference?.Ref.FileId ?? 0;
            return id != 0 && _rigBuilt.TryGetValue(id, out var built) ? built as T : null;
        }

        private void FillRigPart(UnityComponentRef part, Component component)
        {
            var d = part.Doc;
            var solver = d["solver"];
            if (component is ChainSolver chain)
            {
                chain.RestEachFrame.Value = (d["fixTransforms"]?.Int(1) ?? 1) != 0;
                if (solver != null)
                {
                    chain.Weight.Value = solver["IKPositionWeight"]?.Float(1f) ?? 1f;
                    chain.Target.Target = Transform(solver["target"])!;
                }
            }
            switch (component)
            {
                case AimChain aim:
                    Heuristic(aim, solver!, out _, out _, out _);
                    aim.Iterations.Value = solver!["maxIterations"]?.Int(10) ?? 10;
                    aim.Tolerance.Value = solver["tolerance"]?.Float() ?? 0f;
                    aim.UseLimits.Value = (solver["useRotationLimits"]?.Int() ?? 0) != 0;
                    aim.Aimer.Target = Transform(solver["transform"])!;
                    aim.Axis.Value = Mirror(Vector(solver["axis"]));
                    aim.PoleAxis.Value = Mirror(Vector(solver["poleAxis"]));
                    aim.Pole.Target = Transform(solver["poleTarget"])!;
                    aim.PoleWeight.Value = solver["poleWeight"]?.Float() ?? 0f;
                    aim.ClampWeight.Value = solver["clampWeight"]?.Float() ?? 0f;
                    aim.ClampSmoothing.Value = solver["clampSmoothing"]?.Int() ?? 0;
                    Flat(solver);
                    break;
                case TurnChain turn:
                    Heuristic(turn, solver!, out int ti, out float tt, out bool tl);
                    turn.Iterations.Value = ti;
                    turn.Tolerance.Value = tt;
                    turn.UseLimits.Value = tl;
                    Flat(solver!);
                    break;
                case ReachChain reach:
                    Heuristic(reach, solver!, out int ri, out float rt, out bool rl);
                    reach.Iterations.Value = ri;
                    reach.Tolerance.Value = rt;
                    reach.UseLimits.Value = rl;
                    Flat(solver!);
                    break;
                case ReachHub hub:
                    hub.Iterations.Value = solver?["iterations"]?.Int(4) ?? 4;
                    hub.RootPin.Value = solver?["rootPin"]?.Float() ?? 0f;
                    if (solver?["chains"] is UnitySeq chains)
                        foreach (var item in chains.Items)
                            if (RigRef<ReachChain>(item["ik"]) is { } member)
                                hub.AddChain(member, item["pull"]?.Float(1f) ?? 1f, item["pin"]?.Float(1f) ?? 1f);
                    break;
                case LimbReach limb:
                    Limb(limb, solver!);
                    break;
                case StepRig step:
                    Step(step, d);
                    break;
                case GroundFit ground:
                    Ground(ground, d);
                    break;
                case TwistSpread twist:
                    twist.Solver.Target = RigRef<ChainSolver>(d["ik"])!;
                    twist.ParentBone.Target = Transform(d["parent"])!;
                    twist.ChildBone.Target = Transform(d["child"])!;
                    twist.Weight.Value = d["weight"]?.Float(1f) ?? 1f;
                    twist.Crossfade.Value = d["parentChildCrossfade"]?.Float(0.5f) ?? 0.5f;
                    twist.TwistOffset.Value = -(d["twistAngleOffset"]?.Float() ?? 0f);
                    break;
                case SwingLimit swing:
                    swing.Axis.Value = Mirror(Vector(d["axis"]));
                    swing.Limit.Value = d["limit"]?.Float(45f) ?? 45f;
                    swing.TwistLimit.Value = d["twistLimit"]?.Float(180f) ?? 180f;
                    swing.RestRotation.Value = swing.Slot.LocalRotation.Value;
                    break;
                case HingeLimit hinge:
                    hinge.Axis.Value = Mirror(Vector(d["axis"]));
                    hinge.UseLimits.Value = (d["useLimits"]?.Int(1) ?? 1) != 0;
                    hinge.Min.Value = -(d["max"]?.Float(90f) ?? 90f);
                    hinge.Max.Value = -(d["min"]?.Float(-45f) ?? -45f);
                    hinge.RestRotation.Value = hinge.Slot.LocalRotation.Value;
                    break;
                case SolveOrder order:
                    if (d["IKComponents"] is UnitySeq listed)
                        foreach (var item in listed.Items)
                            if (RigRef<ChainSolver>(item) is { } member)
                                order.Solvers.Add().Target = member;
                    break;
            }
        }

        private void Heuristic(ChainSolver chain, UnityNode solver, out int iterations, out float tolerance, out bool limits)
        {
            if (solver["bones"] is UnitySeq bones)
                foreach (var item in bones.Items)
                    if (Transform(item["transform"]) is { } bone)
                        chain.AddBone(bone, item["weight"]?.Float(1f) ?? 1f);
            iterations = solver["maxIterations"]?.Int(4) ?? 4;
            tolerance = solver["tolerance"]?.Float() ?? 0f;
            limits = (solver["useRotationLimits"]?.Int() ?? 0) != 0;
        }

        private void Flat(UnityNode solver)
        {
            if ((solver["XY"]?.Int() ?? 0) != 0)
                Skip("flat body solvers, solved in full instead");
        }

        private void Limb(LimbReach limb, UnityNode solver)
        {
            foreach (var key in new[] { "bone1", "bone2", "bone3" })
            {
                var entry = solver[key];
                if (Transform(entry?["transform"]) is { } bone)
                    limb.AddBone(bone, entry!["weight"]?.Float(1f) ?? 1f);
            }
            limb.RotationWeight.Value = solver["IKRotationWeight"]?.Float(1f) ?? 1f;
            // stored world side in the projects frame, kept in the upper bones own space so it doesnt care where
            // the avatar stands when the solver starts
            var normal = Vector(solver["bendNormal"]);
            var side = new float3(normal.x, -normal.y, -normal.z);
            if (limb.Bones.Count > 0 && limb.Bones[0].Bone.Target is { } upper && side.LengthSquared > 1e-12f)
                limb.BendNormal.Value = upper.GlobalRotation.Inverse * (_model.GlobalRotation * side);
            limb.Bend.Value = (solver["bendModifier"]?.Int() ?? 0) switch
            {
                1 => LimbBend.Target,
                2 => LimbBend.Parent,
                3 => LimbBend.Arm,
                4 => LimbBend.Goal,
                _ => LimbBend.Current,
            };
            if (limb.Bend.Value == LimbBend.Arm)
                Skip("arm shaped limb bends, kept on their stored plane");
            limb.BendWeight.Value = solver["bendModifierWeight"]?.Float(1f) ?? 1f;
            limb.BendGoal.Target = Transform(solver["bendGoal"])!;
            limb.KeepRotation.Value = solver["maintainRotationWeight"]?.Float() ?? 0f;
        }

        private void Step(StepRig step, UnityDocument d)
        {
            var refs = d["references"];
            var solver = d["solver"];
            if (refs == null || solver == null)
                return;
            step.Root.Target = Transform(refs["root"])!;
            var names = new[]
            {
                "pelvis", "spine", "chest", "neck", "head",
                "leftShoulder", "leftUpperArm", "leftForearm", "leftHand",
                "rightShoulder", "rightUpperArm", "rightForearm", "rightHand",
                "leftThigh", "leftCalf", "leftFoot", "leftToes",
                "rightThigh", "rightCalf", "rightFoot", "rightToes",
            };
            var bones = new Slot?[StepRig.BoneSlots];
            for (int i = 0; i < names.Length && i < bones.Length; i++)
                bones[i] = Transform(refs[names[i]]);
            step.SetBones(bones);
            for (int i = 0; i < step.Bones.Count; i++)
                step.Bones[i].TakeRest();
            step.Weight.Value = solver["IKPositionWeight"]?.Float(1f) ?? 1f;

            var spine = solver["spine"];
            if (spine != null)
            {
                step.HeadTarget.Target = Transform(spine["headTarget"])!;
                step.PelvisTarget.Target = Transform(spine["pelvisTarget"])!;
                step.HeadPositionWeight.Value = spine["positionWeight"]?.Float(1f) ?? 1f;
                step.HeadRotationWeight.Value = spine["rotationWeight"]?.Float(1f) ?? 1f;
                step.PelvisPositionWeight.Value = spine["pelvisPositionWeight"]?.Float() ?? 0f;
                step.PelvisRotationWeight.Value = spine["pelvisRotationWeight"]?.Float() ?? 0f;
                step.MinHeadHeight.Value = (spine["minHeadHeight"]?.Float(0.8f) ?? 0.8f) / _unit;
                step.BodyPositionStiffness.Value = spine["bodyPosStiffness"]?.Float(0.55f) ?? 0.55f;
                step.BodyRotationStiffness.Value = spine["bodyRotStiffness"]?.Float(0.1f) ?? 0.1f;
                step.NeckStiffness.Value = spine["neckStiffness"]?.Float(0.2f) ?? 0.2f;
                step.KeepPelvisPosition.Value = spine["maintainPelvisPosition"]?.Float(0.2f) ?? 0.2f;
                step.MaxRootAngle.Value = spine["maxRootAngle"]?.Float(25f) ?? 25f;
                step.RootHeadingOffset.Value = -(spine["rootHeadingOffset"]?.Float() ?? 0f);
            }
            var limbs = new[] { "leftArm", "rightArm", "leftLeg", "rightLeg" };
            for (int i = 0; i < limbs.Length && i < step.Limbs.Count; i++)
            {
                var source = solver[limbs[i]];
                var limb = step.Limbs[i];
                if (source == null)
                    continue;
                limb.Target.Target = Transform(source["target"])!;
                limb.BendGoal.Target = Transform(source["bendGoal"])!;
                limb.PositionWeight.Value = source["positionWeight"]?.Float() ?? 0f;
                limb.RotationWeight.Value = source["rotationWeight"]?.Float() ?? 0f;
                limb.BendGoalWeight.Value = source["bendGoalWeight"]?.Float() ?? 0f;
                limb.Swivel.Value = -(source["swivelOffset"]?.Float() ?? 0f);
                if (source["bendToTargetWeight"] is { } bendToTarget)
                    limb.BendToTarget.Value = bendToTarget.Float(0.5f);
            }
            var walk = solver["locomotion"];
            if (walk != null)
            {
                step.StepWeight.Value = walk["weight"]?.Float(1f) ?? 1f;
                step.FootDistance.Value = (walk["footDistance"]?.Float(0.3f) ?? 0.3f) / _unit;
                step.StepThreshold.Value = (walk["stepThreshold"]?.Float(0.4f) ?? 0.4f) / _unit;
                step.AngleThreshold.Value = walk["angleThreshold"]?.Float(60f) ?? 60f;
                step.LeanScale.Value = walk["comAngleMlp"]?.Float(0.5f) ?? 0.5f;
                step.MaxVelocity.Value = (walk["maxVelocity"]?.Float(0.4f) ?? 0.4f) / _unit;
                step.VelocityFactor.Value = walk["velocityFactor"]?.Float(0.4f) ?? 0.4f;
                step.MaxLegStretch.Value = walk["maxLegStretch"]?.Float(1f) ?? 1f;
                step.RootSpeed.Value = walk["rootSpeed"]?.Float(20f) ?? 20f;
                step.StepSpeed.Value = walk["stepSpeed"]?.Float(3f) ?? 3f;
                Curve(step.StepHeight, walk["stepHeight"], 1f / _unit);
                Curve(step.HeelHeight, walk["heelHeight"], 1f / _unit);
                step.RelaxTwistMinAngle.Value = walk["relaxLegTwistMinAngle"]?.Float(20f) ?? 20f;
                step.RelaxTwistSpeed.Value = walk["relaxLegTwistSpeed"]?.Float(400f) ?? 400f;
                step.Ease.Value = (StepEase)System.Math.Clamp(walk["stepInterpolation"]?.Int(3) ?? 3, 0, Enum.GetValues<StepEase>().Length - 1);
                step.CenterOffset.Value = Mirror(Vector(walk["offset"])) / _unit;
                if ((walk["blockingEnabled"]?.Int() ?? 0) != 0)
                    Skip("step blocking against walls");
            }
        }

        private static void Curve(SyncList<Sync<float4>> into, UnityNode? curve, float scale)
        {
            if (curve?["m_Curve"] is not UnitySeq keys)
                return;
            foreach (var key in keys.Items)
                into.Add().Value = new float4(key["time"]?.Float() ?? 0f, (key["value"]?.Float() ?? 0f) * scale,
                    (key["inSlope"]?.Float() ?? 0f) * scale, (key["outSlope"]?.Float() ?? 0f) * scale);
        }

        private void Ground(GroundFit ground, UnityDocument d)
        {
            ground.Weight.Value = d["weight"]?.Float(1f) ?? 1f;
            if (d["legs"] is UnitySeq legs)
                foreach (var item in legs.Items)
                    if (RigRef<ChainSolver>(item) is { } leg)
                        ground.Legs.Add().Target = leg;
            ground.Pelvis.Target = Transform(d["pelvis"])!;
            ground.CharacterRoot.Target = Transform(d["characterRoot"])!;
            ground.RootRotationWeight.Value = d["rootRotationWeight"]?.Float() ?? 0f;
            ground.RootRotationSpeed.Value = d["rootRotationSpeed"]?.Float(5f) ?? 5f;
            ground.MaxRootRotationAngle.Value = d["maxRootRotationAngle"]?.Float(45f) ?? 45f;
            var s = d["solver"];
            if (s == null)
                return;
            ground.MaxStep.Value = (s["maxStep"]?.Float(0.5f) ?? 0.5f) / _unit;
            ground.HeightOffset.Value = (s["heightOffset"]?.Float() ?? 0f) / _unit;
            ground.FootSpeed.Value = s["footSpeed"]?.Float(2.5f) ?? 2.5f;
            ground.FootRadius.Value = (s["footRadius"]?.Float(0.15f) ?? 0.15f) / _unit;
            ground.FootCenterOffset.Value = (s["footCenterOffset"]?.Float() ?? 0f) / _unit;
            ground.Prediction.Value = s["prediction"]?.Float(0.05f) ?? 0.05f;
            ground.FootRotationWeight.Value = s["footRotationWeight"]?.Float(1f) ?? 1f;
            ground.FootRotationSpeed.Value = s["footRotationSpeed"]?.Float(7f) ?? 7f;
            ground.MaxFootRotationAngle.Value = s["maxFootRotationAngle"]?.Float(45f) ?? 45f;
            ground.RotateWithRoot.Value = (s["rotateSolver"]?.Int() ?? 0) != 0;
            ground.PelvisSpeed.Value = s["pelvisSpeed"]?.Float(5f) ?? 5f;
            ground.PelvisDamper.Value = s["pelvisDamper"]?.Float() ?? 0f;
            ground.LowerPelvisWeight.Value = s["lowerPelvisWeight"]?.Float(1f) ?? 1f;
            ground.LiftPelvisWeight.Value = s["liftPelvisWeight"]?.Float() ?? 0f;
            ground.RootProbeRadius.Value = (s["rootSphereCastRadius"]?.Float(0.1f) ?? 0.1f) / _unit;
            ground.OverstepFallsDown.Value = (s["overstepFallsDown"]?.Int(1) ?? 1) != 0;
            ground.Quality.Value = (GroundQuality)System.Math.Clamp(s["quality"]?.Int(2) ?? 2, 0, 2);
        }

        // rest poses are taken once the links and folds are done, a folded bone takes over the copys place
        public void RigRests()
        {
            if (_rigBuilt.Count == 0)
                return;
            foreach (var component in _rigBuilt.Values)
            {
                if (component.IsDestroyed)
                    continue;
                switch (component)
                {
                    case ChainSolver chain:
                        for (int i = 0; i < chain.Bones.Count; i++)
                            chain.Bones[i]?.TakeRest();
                        break;
                    case JointLimit limit:
                        limit.RestRotation.Value = limit.Slot.LocalRotation.Value;
                        break;
                }
            }
        }

        // a number on a body solver an animation changes, matched by the script it was on
        internal Sync<float>? RigField(Slot slot, string attribute, string? script)
        {
            if (!_result.Scripts.TryGetValue(slot, out var built))
                return null;
            string? kind = script != null && RigScripts.TryGetValue(script, out var known) ? known : null;
            foreach (var component in built)
            {
                if (component.IsDestroyed)
                    continue;
                if (kind != null && !RigKindMatches(component, kind))
                    continue;
                Sync<float>? field = (component, attribute) switch
                {
                    (GroundFit ground, "weight") => ground.Weight,
                    (TwistSpread twist, "weight") => twist.Weight,
                    (TwistSpread twist, "parentChildCrossfade") => twist.Crossfade,
                    (StepRig step, "solver.locomotion.weight") => step.StepWeight,
                    (StepRig step, "solver.spine.positionWeight") => step.HeadPositionWeight,
                    (StepRig step, "solver.spine.rotationWeight") => step.HeadRotationWeight,
                    (StepRig step, "solver.spine.pelvisPositionWeight") => step.PelvisPositionWeight,
                    (StepRig step, "solver.spine.pelvisRotationWeight") => step.PelvisRotationWeight,
                    (AimChain aim, "solver.poleWeight") => aim.PoleWeight,
                    (AimChain aim, "solver.clampWeight") => aim.ClampWeight,
                    (LimbReach limb, "solver.IKRotationWeight") => limb.RotationWeight,
                    (LimbReach limb, "solver.bendModifierWeight") => limb.BendWeight,
                    (LimbReach limb, "solver.maintainRotationWeight") => limb.KeepRotation,
                    (ReachHub hub, "solver.rootPin") => hub.RootPin,
                    (ChainSolver chain, "solver.IKPositionWeight") => chain.Weight,
                    _ => null,
                };
                if (field != null)
                    return field;
            }
            return null;
        }

        // a switch on one script only reaches what that script became, two body solvers can share a slot
        private static bool RigScriptMatches(Component component, string? script)
        {
            if (script != null && RigScripts.TryGetValue(script, out var kind))
                return RigKindMatches(component, kind);
            return component is not (ChainSolver or GroundFit or TwistSpread or JointLimit or SolveOrder);
        }

        private static bool RigKindMatches(Component component, string kind) => kind switch
        {
            "Aim" => component is AimChain,
            "Turn" => component is TurnChain,
            "Reach" => component is ReachChain,
            "Hub" => component is ReachHub,
            "Limb" => component is LimbReach,
            "Step" => component is StepRig,
            "Ground" => component is GroundFit,
            "Twist" => component is TwistSpread,
            "Swing" => component is SwingLimit,
            "Hinge" => component is HingeLimit,
            "Order" => component is SolveOrder,
            _ => false,
        };

        // slots the solvers pose, a constraint holding one of them to a copy is not idle
        private HashSet<Slot> RigWritten()
        {
            var written = new HashSet<Slot>();
            foreach (var component in _rigBuilt.Values)
            {
                if (component.IsDestroyed)
                    continue;
                if (component is ChainSolver chain)
                {
                    for (int i = 0; i < chain.Bones.Count; i++)
                        if (chain.Bones[i]?.Bone.Target is { } bone)
                            written.Add(bone);
                    if (chain is ReachHub)
                        written.Add(chain.Slot);
                    if (chain is StepRig step && step.Root.Target is { } root)
                        written.Add(root);
                }
                else if (component is TwistSpread or JointLimit)
                {
                    written.Add(component.Slot);
                }
            }
            return written;
        }
    }
}
