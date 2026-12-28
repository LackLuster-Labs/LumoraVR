// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Avatar.IK;

// SolveLeg is no use here, its BodyNode-keyed state gives extra legs the right legs bend plane
// in LumoraCore because Sync<T>.SetValueSilently is internal and every bone write goes through it -xlinka
public sealed class QuadrupedIKSolver
{
    internal struct LimbChain
    {
        public QuadLimbId Id;
        public Slot[] Bones;            // root..paw
        public Slot? Toe;
        public float[] Lengths;         // Bones.Length - 1, re-measured every frame at the live scale
        public float TotalLength;
        // TotalLength at rest, a stretch grows TotalLength till the next frame begins
        public float RestLength;
        public bool RestValid;
        public float3 RestRootToEnd;
        public float3 RestPlaneNormal;
        public float3[] RestOffsets;    // every joint's rest offset from the limb root, not just the mid
        public float MaxBendRadians;    // widest total fold any hinge on this limb may reach, diagnostics only
        public floatQ ToeRel;
        public float GroundClearance;

        // FABRIK chain is Bones[ChainStart..]. a front limb with a scapula starts at the upper leg and the scapula
        // gets
        // its own small clamped swing like the biped clavicle
        // everything below is sized for that chain
        public int ChainStart;
        public float ChainLength;
        public float3 ChainRestRootToEnd;
        public float3[] Joints;         // pooled solve buffer, chain-sized
        public float3[] BestJoints;     // pooled best-iterate buffer for the solver
        public float[] ChainLengths;    // Lengths[ChainStart..], refreshed per solve after Stretch
        public FabrikSolver.HingeLimit[] Hinges;
        public float[] FoldAngles;
        public float[] PlanLengths;
        public FabrikSolver.HingeLimit[] PlanLimits;
        public float PlanFold;
        public bool HasFoldPlan;
        // shortest root-to-paw span the hinges really allow toward each of SpanAngles off the rest reach, the
        // girdle hinge included, and the chain length they were measured at. empty = not measured
        public float[] MinSpans;
        public float MinSpanLength;
        public float[] MinSpanShape;
        public FabrikSolver.HingeLimit[] MinSpanLimits;

        // last-solve diagnostics for DescribeLimbConstraints
        public FabrikSolver.HingeSolveStats LastStats;
        public bool LastReachClamped;
        public float LastScapulaSwing;
        public float LastFoldSeed;
        public float LastRadialShortfall;
        public float LastRenderedError;
    }

    public struct LimbTarget
    {
        public bool Valid;
        public float3 Position;
        public floatQ Rotation;
        public float PositionWeight;
        public float RotationWeight;
        public bool HasBendGoal;
        public float3 BendGoal;
        public bool GroundAlign;
        public float3 GroundNormal;
        public float3 GroundForward;
        public bool HasGroundRotation;
        public floatQ GroundRotation;
        public float StepLift;
        public bool HasSupportPosition;
        public float3 SupportPosition;
    }

    public struct HeadTarget
    {
        public bool Valid;
        public float3 Position;
        public floatQ Rotation;
        public float PositionWeight;
        public float RotationWeight;
    }

    public struct ChassisTarget
    {
        public bool Valid;
        public float3 PelvisPosition;
        public float3 ChestPosition;
        public float FrontRoll;
        public float RearRoll;
    }

    // TUNABLES, pushed every frame by the component
    public float MaxStretch = 1.06f;
    public float BendGoalWeight = 1f;

    // min root-to-paw span against the authored stance
    public float MinLimbFoldScale = 0.35f;

    // metres at the live scale, positive = pad below bone, zero keeps the bone plane -xlinka
    public float SoleOffset;

    public float HingeMinDeflectionRadians = 0.1745f;   // 10 degrees
    public float HingeExtendRadians = MathF.PI;         // cap from rest, PI = no cap
    public float StallNudgeRadians = 0.05f;             // ~3 degrees, the deadlock escape step
    public int LimbIterations = 10;
    public float LimbTolerance = 0.0005f;

    // scapula takes a clamped fraction of the limbs swing. a shoulder blade glides over a small arc, it doesnt reach
    public float ScapulaWeight = 0.35f;
    public float MaxScapulaSwing = 0.35f;        // ~20 degrees either way

    public float SpineStiffness = 0.6f;
    public float MaxSpineBendPerJoint = 0.45f;
    public float NeckStiffness = 0.5f;
    // radians the neck may swing aside or back off its rest line at zero stiffness, half that at the default -xlinka
    public float MaxNeckBendPerJoint = 1.4f;
    public float MaxHeadYaw = 1.4f;
    public float MaxBodyRoll = 0.35f;
    public float3 BodyForward = float3.Backward;
    public float? GroundY;
    public float3? RootAnchor;
    public float3 LocomotionOffset;
    public float TimeSeconds;

    // OUTPUTS
    public float3 RestBodyForward => _restBodyForward;
    public float[] PawGroundClearance { get; } = new float[QuadLimb.Count];
    public float RestChestHeight { get; private set; }
    public float RestPelvisHeight { get; private set; }
    public float RestBodyLength { get; private set; }

    public float RestNeckReach { get; private set; }
    public float RestNeckLift { get; private set; }

    // capture before equip transforms settle, nose-to-tail under a third of a leg means folded or still in bind
    // every bloody rest value is then wrong and the spine beam holds that shape, not a transient -xlinka
    public bool RestLooksCollapsed
    {
        get
        {
            if (!_captured)
                return true;

            float longestLimb = 0f;
            for (int i = 0; i < QuadLimb.Count; i++)
            {
                var lengths = _limbs[i].Lengths;
                if (lengths == null)
                    continue;
                float total = 0f;
                for (int j = 0; j < lengths.Length; j++)
                    total += lengths[j];
                longestLimb = MathF.Max(longestLimb, total);
            }

            return longestLimb > 0.05f && RestBodyLength < longestLimb * 0.35f;
        }
    }
    public float3 RestPelvisPosition { get; private set; }
    public float3 RestChestPosition { get; private set; }
    // lowest paw or toe BONE at rest, diagnostics only. anything that meets the floor reads EffectiveSoleY, this
    // minus
    // the mesh below it
    public float RestSoleY => _restSoleY;
    public float EffectiveSoleY
    {
        get
        {
            float lowest = float.MaxValue;
            for (int i = 0; i < QuadLimb.Count; i++)
                if (_hasPawSole[i])
                    lowest = MathF.Min(lowest, _restPawSoleY[i] - PawPad(i));
            return lowest == float.MaxValue ? _restSoleY - SoleOffset : lowest;
        }
    }

    // each hoof or paw's own pad under its bone, measured off the skin, 0 = take SoleOffset -xlinka
    public float[] PawSoleOffset { get; } = new float[QuadLimb.Count];
    private float PawPad(int limb) => PawSoleOffset[limb] > 1e-5f ? PawSoleOffset[limb] : SoleOffset;
    private readonly float[] _restPawSoleY = new float[QuadLimb.Count];
    private readonly bool[] _hasPawSole = new bool[QuadLimb.Count];

    public float RestPelvisStandHeight => RestPelvisHeight - EffectiveSoleY;
    public float RestChestStandHeight => RestChestHeight - EffectiveSoleY;

    public int SpineCount => _spine.Count;
    public int NeckCount => _neck.Count;
    public bool IsReady => _captured && _rig != null && !_rig.IsDestroyed;

    // every bone the solve writes, FixTransforms puts back these and only these -xlinka
    public IReadOnlyList<Slot> DrivenBones => _bones;
    // the common ancestor the solve moves the whole body by
    public Slot? BodyRoot => _bodyRoot ?? (_spine.Count > 0 ? _spine[_spineRootIndex] : null);

    private QuadrupedRig? _rig;
    private bool _captured;
    private bool _frameBegun;

    private readonly List<Slot> _bones = new();
    private readonly Dictionary<Slot, float3> _bindLocalPos = new();
    private readonly Dictionary<Slot, floatQ> _bindLocalRot = new();
    private readonly Dictionary<Slot, float3> _restDir = new();
    private readonly Dictionary<Slot, floatQ> _restRot = new();

    private LimbChain[] _limbs = new LimbChain[QuadLimb.Count];
    private readonly List<Slot> _spine = new();

    // which end of _spine is the hierarchy ancestor, 0 when the pelvis carries the chest as usual, Count-1 when the
    // rig is built arse backwards
    private int _spineRootIndex;
    private Slot? _bodyRoot;
    // the bone the pelvis targets are for. _spine[0] except on hips hung off a body bone beside the chest
    private Slot? _pelvisEnd;
    private readonly List<Slot> _neck = new();
    private float3[] _spineJoints = Array.Empty<float3>();
    private float[] _spineLengths = Array.Empty<float>();
    private float[] _spineChain = Array.Empty<float>();
    private FabrikSolver.JointLimit[] _spineChainLimits = Array.Empty<FabrikSolver.JointLimit>();
    private FabrikSolver.JointLimit[] _spineLimits = Array.Empty<FabrikSolver.JointLimit>();
    private float[] _neckLengths = Array.Empty<float>();

    private float3 _restBodyForward = float3.Backward;
    private float3 _restBodyUp = float3.Up;
    private float3 _curBodyForward = float3.Backward;
    private float _restSoleY;

    // degrees, converted at the one use. floatQ.AxisAngle takes RADIANS, fed raw 28 is four and a half turns and
    // the toe spins through fucking everything as the lift ramps -xlinka
    private const float ToeCurlAngle = 28f;
    private const float ToeCurlRadians = ToeCurlAngle * (MathF.PI / 180f);

    // SETUP

    public void Initialize(QuadrupedRig rig)
    {
        _rig = rig;
        _captured = false;
        _hasLeft = false;
        if (rig == null || rig.IsDestroyed)
            return;

        _bones.Clear();
        _spine.Clear();
        _neck.Clear();

        // every Slot ref is cached ONCE here. the rigs map is a synced list so a lookup is a linear scan, fine at
        // setup, never in a per-frame path
        var pelvis = rig.TryGetBone(QuadNode.Pelvis);
        var chest = rig.TryGetBone(QuadNode.Chest);
        Slot? hipsOffSpine = null;
        if (IsAncestorOf(pelvis, chest))
            AddHierarchyPath(pelvis!, chest!, _spine);
        else if (IsAncestorOf(chest, pelvis))
        {
            AddHierarchyPath(chest!, pelvis!, _spine);
            _spine.Reverse();
        }
        // hips and chest side by side off one body bone. the spine runs body bone to chest and the hips ride on the
        // body bone, still aimed by the pelvis targets. no chain = no spine = the avatar refuses to go on -xlinka
        else if (SharedBodyBone(rig, pelvis, chest) is { } body)
        {
            AddHierarchyPath(body, chest!, _spine);
            hipsOffSpine = pelvis;
        }
        _pelvisEnd = hipsOffSpine ?? (_spine.Count > 0 ? _spine[0] : null);

        var spineRoot = _spine.Count > 0 ? (IsAncestorOf(_spine[0], _spine[^1]) ? _spine[0] : _spine[^1]) : null;
        var head = rig.TryGetBone(QuadNode.Head);
        _bodyRoot = spineRoot;
        if (spineRoot != null && head != null && !head.IsDestroyed)
        {
            var common = spineRoot;
            while (common != null && common != rig.Slot && common != head && !IsAncestorOf(common, head))
                common = common.Parent;
            if (common != null && (common == head || IsAncestorOf(common, head)))
            {
                if (common != rig.Slot)
                    _bodyRoot = common;
                AddHierarchyPath(common, head, _neck);
                _neck.RemoveAt(0);
                while (_neck.Count > 0 && _spine.Contains(_neck[0]))
                    _neck.RemoveAt(0);
                _bones.Remove(rig.Slot);
            }
        }
        if (_bodyRoot != null && spineRoot != null && _bodyRoot != spineRoot)
            AddHierarchyPath(_bodyRoot, spineRoot, new List<Slot>());

        for (int i = 0; i < QuadLimb.Count; i++)
            _limbs[i] = BuildLimb(rig, (QuadLimbId)i);

        // tail is deliberately NOT in _bones. SpringChain owns it and simulates after this solver, claiming it
        // here = two systems writing the same bones every frame
        _spineJoints = new float3[System.Math.Max(_spine.Count, 2)];
        _spineLengths = new float[System.Math.Max(_spine.Count - 1, 1)];
        _spineLimits = new FabrikSolver.JointLimit[_spineLengths.Length];
        _spineRestLink = new float3[_spineLengths.Length];
        _spineLink = new int[System.Math.Max(_spine.Count, 2)];
        _neckLengths = new float[System.Math.Max(_neck.Count - 1, 1)];
        _neckRest = new float3[_neckLengths.Length];
        _neckBent = new floatQ[_neckLengths.Length];
        _neckBow = new float[_neckLengths.Length];
        _neckHoldsLimb = new bool[_neckLengths.Length];
        _neckWith = new int[_neckLengths.Length];
        for (int i = 0; i < _neck.Count - 1; i++)
        {
            for (int l = 0; l < QuadLimb.Count; l++)
                _neckHoldsLimb[i] |= _limbs[l].Bones is { Length: > 0 } limb && IsAncestorOf(_neck[i], limb[0]);
        }

        if (_spine.Count < 2)
        {
            Lumora.Core.Logging.Logger.Warn("QuadrupedIKSolver: rig has no usable spine (need pelvis + chest)");
            return;
        }

        _spineRootIndex = IsAncestorOf(_spine[0], _spine[^1]) ? 0 : _spine.Count - 1;
        if (_spineRootIndex != 0)
        {
            Lumora.Core.Logging.Logger.Debug(
                $"QuadrupedIKSolver: spine hierarchy runs chest-first ('{_spine[^1].SlotName.Value}' carries "
                + $"'{_spine[0].SlotName.Value}'), so the body is placed from the chest end");
        }

        StoreDefaultLocalState();
        _captured = true;
        ReadPose();
    }

    private void AddHierarchyPath(Slot root, Slot end, List<Slot> chain)
    {
        int start = chain.Count;
        for (var bone = end; bone != null; bone = bone.Parent)
        {
            if (bone == root && start > 0 && chain[start - 1] == root)
                break;
            // bones tagged <NOIK> stay out of the chain and just follow their parent
            if (bone != root && bone != end && _rig?.LeavesOut(bone) == true)
                continue;
            chain.Add(bone);
            if (!_bones.Contains(bone))
                _bones.Add(bone);
            if (bone == root)
                break;
        }
        chain.Reverse(start, chain.Count - start);
    }

    // no reading <NOIK> off names in here. on some animals the tagged bones are the anatomy, QuadrupedRig.LeavesOut is
    // the one that knows which way round it is
    // TryGetLimbBone/TryGetBone only see mapped bones, rig populate already rejects twist, helper, roll, ik bones -xlinka
    private LimbChain BuildLimb(QuadrupedRig rig, QuadLimbId id)
    {
        var chain = new LimbChain { Id = id, MaxBendRadians = 0f };

        var bones = new List<Slot>();
        bool firstIsScapula = false;
        for (int s = QuadLimb.SegScapula; s <= QuadLimb.SegPaw; s++)
        {
            var bone = rig.TryGetLimbBone(id, s);
            if (bone == null || bone.IsDestroyed)
                continue;
            if (bones.Count == 0 && s == QuadLimb.SegScapula)
                firstIsScapula = true;
            if (bones.Count == 0)
                bones.Add(bone);
            else if (bone != bones[^1] && IsAncestorOf(bones[^1], bone))
                AddHierarchyPath(bones[^1], bone, bones);
        }

        if (bones.Count < 3)
        {
            chain.Bones = Array.Empty<Slot>();
            chain.Lengths = Array.Empty<float>();
            chain.RestOffsets = Array.Empty<float3>();
            chain.Joints = Array.Empty<float3>();
            chain.BestJoints = Array.Empty<float3>();
            chain.ChainLengths = Array.Empty<float>();
            chain.Hinges = Array.Empty<FabrikSolver.HingeLimit>();
            chain.FoldAngles = Array.Empty<float>();
            chain.PlanLengths = Array.Empty<float>();
            chain.PlanLimits = Array.Empty<FabrikSolver.HingeLimit>();
            return chain;
        }

        chain.Bones = bones.ToArray();
        chain.Lengths = new float[bones.Count - 1];
        chain.RestOffsets = new float3[bones.Count];

        // scapula splits off only with a real chain of 3+ bones below it. scapula + upper + paw has no elbow to fold
        // and needs every bone
        int upperIndex = bones.IndexOf(rig.TryGetLimbBone(id, QuadLimb.SegUpper));
        chain.ChainStart = firstIsScapula && upperIndex > 0 && bones.Count - upperIndex >= 3 ? upperIndex : 0;
        int chainCount = bones.Count - chain.ChainStart;
        chain.Joints = new float3[chainCount];
        chain.BestJoints = new float3[chainCount];
        chain.ChainLengths = new float[chainCount - 1];
        chain.Hinges = new FabrikSolver.HingeLimit[chainCount - 1];
        chain.FoldAngles = new float[chainCount - 1];
        chain.PlanLengths = new float[chainCount - 1];
        chain.PlanLimits = new FabrikSolver.HingeLimit[chainCount - 1];

        var toe = rig.TryGetLimbBone(id, QuadLimb.SegToe);
        if (toe != null && !toe.IsDestroyed)
            chain.Toe = toe;

        for (int i = 0; i < chain.Bones.Length; i++)
        {
            if (!_bones.Contains(chain.Bones[i]))
                _bones.Add(chain.Bones[i]);
        }
        if (chain.Toe != null && !_bones.Contains(chain.Toe))
            _bones.Add(chain.Toe);

        return chain;
    }

    // the nearest bone under the avatar root that carries both, null when they only meet at the root or above it
    private static Slot? SharedBodyBone(QuadrupedRig rig, Slot? pelvis, Slot? chest)
    {
        if (pelvis == null || chest == null || pelvis == chest || pelvis.IsDestroyed || chest.IsDestroyed
            || !IsAncestorOf(rig.Slot, pelvis))
            return null;
        for (var at = pelvis.Parent; at != null && at != rig.Slot; at = at.Parent)
        {
            if (!rig.LeavesOut(at) && IsAncestorOf(at, chest))
                return at;
        }
        return null;
    }

    // false = the hips and chest share no chain the spine can be solved along, the setup refuses the rig
    public static bool HasSpine(QuadrupedRig? rig)
    {
        var pelvis = rig?.TryGetBone(QuadNode.Pelvis);
        var chest = rig?.TryGetBone(QuadNode.Chest);
        return rig != null && pelvis != null && chest != null
               && (IsAncestorOf(pelvis, chest) || IsAncestorOf(chest, pelvis) || SharedBodyBone(rig, pelvis, chest) != null);
    }

    private static bool IsAncestorOf(Slot? ancestor, Slot? descendant)
    {
        if (ancestor == null || descendant == null)
            return false;
        for (var s = descendant.Parent; s != null; s = s.Parent)
        {
            if (ReferenceEquals(s, ancestor))
                return true;
        }
        return false;
    }

    private void StoreDefaultLocalState()
    {
        _bindLocalPos.Clear();
        _bindLocalRot.Clear();
        for (int i = 0; i < _bones.Count; i++)
        {
            var b = _bones[i];
            if (b == null || b.IsDestroyed)
                continue;
            _bindLocalPos[b] = b.LocalPosition.Value;
            _bindLocalRot[b] = b.LocalRotation.Value;
        }
    }

    public void ResetToDefaultPose() => FixTransforms();

    // last solve's write on every bone, to spot writes from elsewhere
    private float3[] _leftPos = Array.Empty<float3>();
    private floatQ[] _leftRot = Array.Empty<floatQ>();
    private bool _hasLeft;

    private void RecordLeft()
    {
        if (_leftPos.Length != _bones.Count)
        {
            _leftPos = new float3[_bones.Count];
            _leftRot = new floatQ[_bones.Count];
        }
        for (int i = 0; i < _bones.Count; i++)
        {
            var b = _bones[i];
            if (b == null || b.IsDestroyed)
                continue;
            _leftPos[i] = b.LocalPosition.Value;
            _leftRot[i] = b.LocalRotation.Value;
        }
        _hasLeft = true;
    }

    // bones still holding the last solves write go back to rest. a bone written since keeps that write so a
    // re-capture takes it as the new rest
    public void ReturnUntouchedToRest()
    {
        if (!_hasLeft || _leftPos.Length != _bones.Count)
        {
            FixTransforms();
            return;
        }
        for (int i = 0; i < _bones.Count; i++)
        {
            var b = _bones[i];
            if (b == null || b.IsDestroyed)
                continue;
            if (b.LocalPosition.Value == _leftPos[i] && _bindLocalPos.TryGetValue(b, out var p))
                b.LocalPosition.SetValueSilently(p, change: true);
            if (b.LocalRotation.Value == _leftRot[i] && _bindLocalRot.TryGetValue(b, out var r))
                b.LocalRotation.SetValueSilently(r, change: true);
        }
        _hasLeft = false;
    }

    // PER-FRAME

    private void FixTransforms()
    {
        for (int i = 0; i < _bones.Count; i++)
        {
            var b = _bones[i];
            if (b == null || b.IsDestroyed)
                continue;
            if (_bindLocalPos.TryGetValue(b, out var p))
                b.LocalPosition.SetValueSilently(p, change: true);
            if (_bindLocalRot.TryGetValue(b, out var r))
                b.LocalRotation.SetValueSilently(r, change: true);
        }
    }

    // must follow FixTransforms, bones carry the live avatar scale, no stored capture scale to drift
    private void ReadPose()
    {
        _restDir.Clear();
        _restRot.Clear();

        for (int i = 0; i < _bones.Count; i++)
        {
            var bone = _bones[i];
            if (bone == null || bone.IsDestroyed)
                continue;
            _restRot[bone] = bone.GlobalRotation;
        }

        int step = _spineRootIndex == 0 ? 1 : -1;
        for (int i = _spineRootIndex; i >= 0 && i < _spine.Count; i += step)
        {
            int next = i + step;
            float3 dir = next >= 0 && next < _spine.Count
                ? _spine[next].GlobalPosition - _spine[i].GlobalPosition
                : _spine[i].GlobalPosition - _spine[i - step].GlobalPosition;
            if (dir.LengthSquared > 1e-8f)
                _restDir[_spine[i]] = dir.Normalized;
        }
        CaptureChainDirections(_neck);

        // body forward is geometric. never off a bone rotation, the authored hips rotation is what gives a
        // backward-facing body on rigs with cursed conventions
        var rig = _rig;
        if (rig != null && !rig.IsDestroyed)
        {
            _restBodyForward = rig.BodyForward;
            if (_restBodyForward.LengthSquared < 1e-8f)
                _restBodyForward = float3.Backward;
        }
        _curBodyForward = BodyForward.LengthSquared > 1e-8f ? BodyForward.Normalized : _restBodyForward;

        if (_spine.Count >= 2)
        {
            RestPelvisPosition = (_pelvisEnd ?? _spine[0]).GlobalPosition;
            RestChestPosition = _spine[^1].GlobalPosition;
            RestPelvisHeight = RestPelvisPosition.y;
            RestChestHeight = RestChestPosition.y;
            RestBodyLength = MeasureGirdleSeparation();
            if (RestBodyLength < 0.05f)
                RestBodyLength = float3.Distance(RestPelvisPosition, RestChestPosition);
            LinkSpine();
            for (int i = 0; i < _spineLinks; i++)
            {
                float bend = MathF.Max(MaxSpineBendPerJoint * (1f - System.Math.Clamp(SpineStiffness, 0f, 1f) * 0.5f), 0.01f);
                // bend allowance starts at the authored curve, not a straightened spine
                if (i > 0)
                    bend += MathF.Acos(System.Math.Clamp(float3.Dot(_spineRestLink[i - 1], _spineRestLink[i]), -1f, 1f));
                _spineLimits[i] = FabrikSolver.JointLimit.Cone(bend);
            }
        }
        for (int i = 0; i < _neck.Count - 1; i++)
            _neckLengths[i] = float3.Distance(_neck[i].GlobalPosition, _neck[i + 1].GlobalPosition);
        float neckReach = 0f;
        for (int i = 0; i < _neck.Count - 1; i++)
            neckReach += _neckLengths[i];
        RestNeckReach = neckReach;
        CaptureNeckBow();
        // how much higher the head gets with the neck swung upright and partly straightened. a body sinking under a fixed
        // view cant ask the neck for more than that
        RestNeckLift = 0f;
        if (_neck.Count >= 2)
        {
            float3 neck = _neck[^1].GlobalPosition - _neck[0].GlobalPosition;
            RestNeckLift = MathF.Max(neck.Length - MathF.Max(neck.y, 0f) + (neckReach - neck.Length) * NeckStraighten, 0f);
        }

        // lowest over all four paws and toes, the lower of a pair lifts the other pair off the floor for good
        _restSoleY = float.MaxValue;
        for (int i = 0; i < QuadLimb.Count; i++)
        {
            ref var limb = ref _limbs[i];
            _hasPawSole[i] = false;
            if (limb.Bones == null || limb.Bones.Length == 0)
                continue;
            float y = limb.Bones[^1].GlobalPosition.y;
            if (limb.Toe != null && !limb.Toe.IsDestroyed)
                y = MathF.Min(y, limb.Toe.GlobalPosition.y);
            _restSoleY = MathF.Min(_restSoleY, y);
            _restPawSoleY[i] = y;
            _hasPawSole[i] = true;
        }
        if (_restSoleY == float.MaxValue)
            _restSoleY = 0f;

        // each paw measures its own pad height, a saved mid-stride pose mustnt raise its target
        for (int i = 0; i < QuadLimb.Count; i++)
        {
            CaptureLimbRest(ref _limbs[i]);
            ref var limb = ref _limbs[i];
            PawGroundClearance[i] = 0f;
            if (limb.Bones != null && limb.Bones.Length > 0)
            {
                float pawY = limb.Bones[^1].GlobalPosition.y;
                float soleY = limb.Toe is { IsDestroyed: false } ? MathF.Min(pawY, limb.Toe.GlobalPosition.y) : pawY;
                PawGroundClearance[i] = pawY - soleY + PawPad(i);
            }
        }
    }

    private void CaptureChainDirections(List<Slot> chain)
    {
        for (int i = 0; i < chain.Count - 1; i++)
        {
            var bone = chain[i];
            float3 dir = chain[i + 1].GlobalPosition - bone.GlobalPosition;
            if (dir.LengthSquared > 1e-8f)
                _restDir[bone] = dir.Normalized;
        }
    }

    // through the rig not each chains first bone, front chains start at the scapula and rear at the thigh -xlinka
    private float MeasureGirdleSeparation()
    {
        if (_rig == null || _rig.IsDestroyed)
            return 0f;
        if (!_rig.TryGetGirdle(front: true, out float3 front, out _, out _, out _))
            return 0f;
        if (!_rig.TryGetGirdle(front: false, out float3 rear, out _, out _, out _))
            return 0f;

        float3 span = front - rear;
        span.y = 0f;
        return span.Length;
    }

    private void CaptureLimbRest(ref LimbChain limb)
    {
        limb.RestValid = false;
        if (limb.Bones == null || limb.Bones.Length < 3)
            return;

        for (int i = 0; i < limb.Bones.Length; i++)
        {
            if (limb.Bones[i] == null || limb.Bones[i].IsDestroyed)
                return;
        }

        float3 root = limb.Bones[0].GlobalPosition;
        float3 end = limb.Bones[^1].GlobalPosition;
        float3 rootToEnd = end - root;
        if (rootToEnd.LengthSquared < 1e-8f)
            return;

        limb.TotalLength = 0f;
        for (int i = 0; i < limb.Bones.Length - 1; i++)
        {
            limb.Lengths[i] = float3.Distance(limb.Bones[i].GlobalPosition, limb.Bones[i + 1].GlobalPosition);
            limb.TotalLength += limb.Lengths[i];
        }
        if (limb.TotalLength < 1e-6f)
            return;
        limb.RestLength = limb.TotalLength;

        for (int i = 0; i < limb.Bones.Length; i++)
            limb.RestOffsets[i] = limb.Bones[i].GlobalPosition - root;

        // ApplySwing returns without writing for a bone with no entry here so every leg segment has to be in this table -xlinka
        for (int i = 0; i < limb.Bones.Length - 1; i++)
        {
            float3 dir = limb.Bones[i + 1].GlobalPosition - limb.Bones[i].GlobalPosition;
            if (dir.LengthSquared > 1e-8f)
                _restDir[limb.Bones[i]] = dir.Normalized;
        }

        // bend plane from the joint furthest off the root->end line. on a multi-bend leg the middle one by index can
        // be near colinear and give a normal made of fucking rounding error
        float3 chainOrigin = limb.RestOffsets[limb.ChainStart];
        float3 chainReach = rootToEnd - chainOrigin;
        float3 limbDir = chainReach.Normalized;
        float3 bestBend = float3.Zero;
        float bestDist = 0f;
        for (int i = limb.ChainStart + 1; i < limb.Bones.Length - 1; i++)
        {
            float3 offset = limb.RestOffsets[i] - chainOrigin;
            float3 perpendicular = offset - limbDir * float3.Dot(offset, limbDir);
            float d = perpendicular.Length;
            if (d > bestDist)
            {
                bestDist = d;
                bestBend = offset;
            }
        }

        float3 normal = float3.Cross(chainReach, bestBend);
        if (normal.LengthSquared < 1e-10f)
            normal = float3.Cross(chainReach, float3.Up);
        if (normal.LengthSquared < 1e-10f)
            normal = float3.Cross(chainReach, float3.Right);
        if (normal.LengthSquared < 1e-10f)
            return;

        limb.RestRootToEnd = rootToEnd;
        limb.RestPlaneNormal = normal.Normalized;

        int start = limb.ChainStart;
        limb.ChainRestRootToEnd = limb.RestOffsets[^1] - limb.RestOffsets[start];
        limb.ChainLength = 0f;
        for (int i = start; i < limb.Lengths.Length; i++)
            limb.ChainLength += limb.Lengths[i];
        if (limb.ChainLength < 1e-6f || limb.ChainRestRootToEnd.LengthSquared < 1e-10f)
            return;

        CaptureHinges(ref limb);

        if (limb.Toe != null && !limb.Toe.IsDestroyed)
            limb.ToeRel = limb.Bones[^1].GlobalRotation.Inverse * limb.Toe.GlobalRotation;

        limb.RestValid = true;
    }

    // one signed hinge per joint on its fold side, a symmetric cone sized for a crouch lets a hock hyperextend
    // fold side = sign of the authored bend. nearly straight joint = opposite of its nearest signed neighbour
    // joint 0 with no girdle bone stays free, nothing to measure against -xlinka
    private void CaptureHinges(ref LimbChain limb)
    {
        int start = limb.ChainStart;
        int m = limb.Bones.Length - start;
        var hinges = limb.Hinges;
        float3 nrm = limb.RestPlaneNormal;

        float restReachRatio = limb.ChainRestRootToEnd.Length / MathF.Max(limb.ChainLength, 1e-6f);
        float fold = System.Math.Clamp(MinLimbFoldScale * restReachRatio, 0.05f, 1f);
        float minDeflection = MathF.Max(0f, HingeMinDeflectionRadians);
        float extendCap = MathF.Max(0f, HingeExtendRadians);
        const float MaxTotalFold = 2.8f;     // ~160 degrees, a joint cant fold onto itself
        const float MinFlex = 0.15f;         // ~9 degrees, never tighter than a margin past rest
        const float StraightBand = 0.052f;   // 3 degrees, below this the sign comes from the neighbour

        for (int j = 0; j < m - 1; j++)
            hinges[j] = default;

        // rest deflection is against the previous segment, segment zero only uses the scapula when there is one - xlinka
        for (int j = 0; j < m - 1; j++)
        {
            int boneIndex = start + j;
            float3 cur = limb.Bones[boneIndex + 1].GlobalPosition - limb.Bones[boneIndex].GlobalPosition;
            float3 prev;
            if (j > 0)
                prev = limb.Bones[boneIndex].GlobalPosition - limb.Bones[boneIndex - 1].GlobalPosition;
            else if (start > 0)
                prev = limb.Bones[start].GlobalPosition - limb.Bones[start - 1].GlobalPosition;
            else
                continue;

            prev -= nrm * float3.Dot(prev, nrm);
            cur -= nrm * float3.Dot(cur, nrm);
            if (prev.LengthSquared < 1e-10f || cur.LengthSquared < 1e-10f)
                continue;

            float rest = FabrikSolver.SignedAngle(prev.Normalized, cur.Normalized, nrm);
            hinges[j].Rest = rest;
            hinges[j].Active = true;
            hinges[j].FlexSign = rest > StraightBand ? 1f : rest < -StraightBand ? -1f : 0f;
        }

        // fill the ambiguous signs from the zigzag, previous neighbour first
        for (int j = 0; j < m - 1; j++)
        {
            if (!hinges[j].Active || hinges[j].FlexSign != 0f)
                continue;
            float sign = 0f;
            for (int k = j - 1; k >= 0 && sign == 0f; k--)
                if (hinges[k].Active && hinges[k].FlexSign != 0f)
                    sign = -hinges[k].FlexSign;
            for (int k = j + 1; k < m - 1 && sign == 0f; k++)
                if (hinges[k].Active && hinges[k].FlexSign != 0f)
                    sign = -hinges[k].FlexSign;
            hinges[j].FlexSign = sign != 0f ? sign : 1f;
        }

        // s = rest deflection on the joints fold side, NEGATIVE for a joint authored past straight
        // flex limit bisected on real lengths, 2*acos(f) assumes equal links and leaves the crouch floor unreachable -xlinka
        for (int j = 0; j < m - 1; j++)
        {
            if (!hinges[j].Active)
                continue;
            float s = hinges[j].FlexSign * hinges[j].Rest;
            float extensionLimit = MathF.Min(s, MathF.Max(s - extendCap, minDeflection));
            hinges[j] = FabrikSolver.HingeLimit.Create(hinges[j].Rest, hinges[j].FlexSign, extensionLimit, MaxTotalFold);
        }

        float foldNeed = 0f;
        var scratch = limb.BestJoints;
        if (scratch.Length >= 3 && scratch.Length == m)
        {
            float3 seg0 = limb.Bones[start + 1].GlobalPosition - limb.Bones[start].GlobalPosition;
            seg0 -= nrm * float3.Dot(seg0, nrm);
            float3 reach = limb.ChainRestRootToEnd - nrm * float3.Dot(limb.ChainRestRootToEnd, nrm);
            if (seg0.LengthSquared > 1e-10f && reach.LengthSquared > 1e-10f)
            {
                for (int i = 0; i < m - 1; i++)
                    limb.ChainLengths[i] = limb.Lengths[start + i];
                scratch[0] = float3.Zero;
                scratch[1] = seg0.Normalized;
                float3 rootRef = float3.Zero;
                if (start > 0)
                    rootRef = limb.Bones[start].GlobalPosition - limb.Bones[start - 1].GlobalPosition;
                foldNeed = FabrikSolver.SeedPlanarFold(
                    scratch, limb.ChainLengths, hinges, float3.Zero,
                    reach.Normalized * (fold * limb.ChainLength), nrm,
                    start > 0, rootRef);
            }
        }

        float widest = 0f;
        for (int j = 0; j < m - 1; j++)
        {
            if (!hinges[j].Active)
                continue;
            float s = hinges[j].FlexSign * hinges[j].Rest;
            float flexLimit = MathF.Min(MathF.Max(s + foldNeed, s) + MinFlex, MaxTotalFold);
            flexLimit = MathF.Max(flexLimit, s);
            float extensionLimit = hinges[j].FlexSign * hinges[j].ExtendLimit;
            hinges[j] = FabrikSolver.HingeLimit.Create(hinges[j].Rest, hinges[j].FlexSign, extensionLimit, flexLimit);
            widest = MathF.Max(widest, flexLimit);
        }
        limb.MaxBendRadians = widest;
    }

    // SOLVE

    // cache one legal deep fold and lerp its angles from rest. folding every hinge by the same amount traps
    // alternating knee/hock bends in a local minimum and fucking snaps
    private void EnsureFoldPlan(ref LimbChain limb)
    {
        int count = limb.ChainLengths.Length;
        bool changed = !limb.HasFoldPlan || MathF.Abs(limb.PlanFold - MinLimbFoldScale) > 1e-5f;
        for (int i = 0; i < count && !changed; i++)
        {
            var current = limb.Hinges[i];
            var previous = limb.PlanLimits[i];
            changed = MathF.Abs(limb.ChainLengths[i] / limb.ChainLength - limb.PlanLengths[i]) > 1e-4f
                      || MathF.Abs(current.Rest - previous.Rest) > 1e-4f
                      || MathF.Abs(current.Min - previous.Min) > 1e-4f
                      || MathF.Abs(current.Max - previous.Max) > 1e-4f;
        }
        if (!changed)
            return;

        var normal = limb.RestPlaneNormal;
        var joints = limb.Joints;
        var origin = limb.RestOffsets[limb.ChainStart];
        for (int i = 0; i < joints.Length; i++)
        {
            float3 offset = limb.RestOffsets[limb.ChainStart + i] - origin;
            joints[i] = offset - normal * float3.Dot(offset, normal);
        }
        float3 goal = limb.ChainRestRootToEnd * System.Math.Clamp(MinLimbFoldScale, 0.05f, 1f);
        var shoulder = limb.Hinges[0];
        limb.Hinges[0] = default;
        FabrikSolver.SeedPlanarFold(joints, limb.ChainLengths, limb.Hinges, float3.Zero, goal, normal, false, float3.Zero);
        FabrikSolver.SolveHingeChain(joints, limb.ChainLengths, goal, normal, limb.Hinges,
            false, float3.Zero, limb.BestJoints, out _, endPinMaxError: 0f);
        limb.Hinges[0] = shoulder;
        for (int i = 0; i < count; i++)
        {
            limb.FoldAngles[i] = i == 0 ? 0f : FabrikSolver.SignedAngle(
                (joints[i] - joints[i - 1]).Normalized, (joints[i + 1] - joints[i]).Normalized, normal);
            limb.PlanLengths[i] = limb.ChainLengths[i] / limb.ChainLength;
            limb.PlanLimits[i] = limb.Hinges[i];
        }
        limb.PlanFold = MinLimbFoldScale;
        limb.HasFoldPlan = true;
        if (!MinSpansStale(ref limb))
            return;
        limb.MinSpanLength = PlanLength(ref limb);
        var angles = SpanAngles(ref limb);
        if (limb.MinSpans == null || limb.MinSpans.Length != angles.Length)
            limb.MinSpans = new float[angles.Length];
        for (int k = 0; k < angles.Length; k++)
            limb.MinSpans[k] = limb.MinSpanLength > 1e-5f ? MeasureMinSpan(ref limb, angles[k]) : 0f;
        limb.MinSpanShape ??= new float[count];
        limb.MinSpanLimits ??= new FabrikSolver.HingeLimit[count];
        float sum = MathF.Max(limb.MinSpanLength, 1e-6f);
        for (int i = 0; i < count; i++)
        {
            limb.MinSpanShape[i] = limb.ChainLengths[i] / sum;
            limb.MinSpanLimits[i] = limb.Hinges[i];
        }
    }

    // a leg standing near straight stretches a hair every frame and the plan comes round again with it, the min span
    // only cares about the shape so a uniform stretch keeps it, a few dozen solves a leg a frame otherwise -xlinka
    private static bool MinSpansStale(ref LimbChain limb)
    {
        int count = limb.ChainLengths.Length;
        if (limb.MinSpans == null || limb.MinSpanShape == null || limb.MinSpanLimits == null
            || limb.MinSpanShape.Length != count || limb.MinSpanLimits.Length != count)
            return true;
        float sum = PlanLength(ref limb);
        if (sum <= 1e-5f)
            return false;
        for (int i = 0; i < count; i++)
        {
            var now = limb.Hinges[i];
            var then = limb.MinSpanLimits[i];
            if (MathF.Abs(limb.ChainLengths[i] / sum - limb.MinSpanShape[i]) > 1e-4f
                || MathF.Abs(now.Rest - then.Rest) > 1e-4f || MathF.Abs(now.Min - then.Min) > 1e-4f
                || MathF.Abs(now.Max - then.Max) > 1e-4f)
                return true;
        }
        return false;
    }

    // radians off the rest reach, in the leg's plane, a paw planted behind folds differently from one under the root
    private static readonly float[] MinSpanAngles = { -0.8f, -0.4f, 0f, 0.4f, 0.8f };

    // a leg with no blade folds the same every way and five angles cover it. a blade limits the shoulder hinge and
    // the shortest span bends between those five, so legs on a blade get the finer table -xlinka
    private static readonly float[] BladeSpanAngles =
    {
        -0.8f, -0.7f, -0.6f, -0.5f, -0.4f, -0.3f, -0.2f, -0.1f, 0f, 0.1f, 0.2f, 0.3f, 0.4f, 0.5f, 0.6f, 0.7f, 0.8f,
    };

    private static float[] SpanAngles(ref LimbChain limb) => limb.ChainStart > 0 ? BladeSpanAngles : MinSpanAngles;

    // the min span toward a paw offset from the root, read off the table, at the live chain length
    private float MinSpanToward(ref LimbChain limb, float3 rootToPaw)
    {
        var spans = limb.MinSpans;
        if (spans == null || spans.Length == 0 || limb.MinSpanLength <= 1e-5f)
            return 0f;
        float3 normal = limb.RestPlaneNormal;
        float3 rest = limb.ChainRestRootToEnd - normal * float3.Dot(limb.ChainRestRootToEnd, normal);
        float3 toward = rootToPaw - normal * float3.Dot(rootToPaw, normal);
        float angle = rest.LengthSquared > 1e-10f && toward.LengthSquared > 1e-10f
            ? FabrikSolver.SignedAngle(rest.Normalized, toward.Normalized, normal)
            : 0f;
        var angles = SpanAngles(ref limb);
        if (spans.Length != angles.Length)
            return 0f;
        float span;
        if (angle <= angles[0])
            span = spans[0];
        else if (angle >= angles[^1])
            span = spans[^1];
        else
        {
            int k = 0;
            while (k < angles.Length - 2 && angle > angles[k + 1])
                k++;
            float t = (angle - angles[k]) / (angles[k + 1] - angles[k]);
            span = spans[k] + (spans[k + 1] - spans[k]) * t;
        }
        return span * limb.ChainLength / limb.MinSpanLength;
    }

    // the plan folds with the girdle hinge let go, so its span is a floor the leg cant reach when a short upper bone
    // would have to point up past the shoulder to get there. a deer's forelegs are all shin and crouched they drove
    // the hooves 2 cm into the floor. this solves the real chain once at rest for the shortest span it holds -xlinka
    private float MeasureMinSpan(ref LimbChain limb, float angle)
    {
        int start = limb.ChainStart;
        var joints = limb.Joints;
        int n = joints.Length;
        if (n < 3 || limb.ChainLength < 1e-5f || limb.ChainRestRootToEnd.LengthSquared < 1e-10f)
            return 0f;
        float3 root = limb.RestOffsets[start];
        float3 normal = limb.RestPlaneNormal;
        float3 inPlane = limb.ChainRestRootToEnd - normal * float3.Dot(limb.ChainRestRootToEnd, normal);
        if (inPlane.LengthSquared < 1e-10f)
            return 0f;
        float3 direction = FabrikSolver.RotateInPlane(inPlane.Normalized, normal, angle);
        bool hasReference = start > 0;
        float3 reference = hasReference ? limb.RestOffsets[start] - limb.RestOffsets[start - 1] : float3.Zero;
        float tolerance = MathF.Max(limb.ChainLength * 0.004f, 1e-4f);
        float lo = 0f, hi = limb.ChainLength * 0.99f;
        for (int iter = 0; iter < 12; iter++)
        {
            float mid = (lo + hi) * 0.5f;
            float3 goal = root + direction * mid;
            SeedLimbPose(ref limb, root, goal, normal);
            FabrikSolver.SolveHingeChain(joints, limb.ChainLengths, goal, normal, limb.Hinges,
                hasReference, reference, limb.BestJoints, out _,
                iterations: System.Math.Max(LimbIterations, 1), tolerance: MathF.Max(LimbTolerance, 1e-6f),
                stallNudgeRadians: StallNudgeRadians);
            if (float3.Distance(WalkedEnd(joints, limb.ChainLengths, root), goal) <= tolerance)
                hi = mid;
            else
                lo = mid;
        }
        return hi;
    }

    // where the paw lands with every segment at its real length along the solved joint directions
    private static float3 WalkedEnd(float3[] joints, float[] lengths, float3 root)
    {
        float3 at = root;
        for (int i = 0; i < joints.Length - 1; i++)
        {
            float3 d = joints[i + 1] - joints[i];
            float len = d.Length;
            if (len > 1e-8f)
                at += d / len * lengths[i];
        }
        return at;
    }

    private float3[] _heldFold = Array.Empty<float3>();

    // only runs on a stalled leg left longer than its goal, so a few extra solves on a crouch edge and none otherwise
    private void HoldNearestFold(ref LimbChain limb, float3 root, float3 goal, float3 normal, bool hasReference,
        float3 reference)
    {
        var joints = limb.Joints;
        int n = joints.Length;
        float3 reach = goal - root;
        float dist = reach.Length;
        float tolerance = MathF.Max(limb.ChainLength * 0.004f, 1e-4f);
        float span = float3.Distance(WalkedEnd(joints, limb.ChainLengths, root), root);
        if (dist < 1e-6f || span <= dist + tolerance)
            return;
        if (_heldFold.Length < n)
            _heldFold = new float3[n];
        Array.Copy(joints, _heldFold, n);
        float3 direction = reach / dist;
        float lo = dist, hi = span;
        for (int iter = 0; iter < 6; iter++)
        {
            float mid = (lo + hi) * 0.5f;
            float3 at = root + direction * mid;
            SeedLimbPose(ref limb, root, at, normal);
            FabrikSolver.SolveHingeChain(joints, limb.ChainLengths, at, normal, limb.Hinges,
                hasReference, reference, limb.BestJoints, out _,
                iterations: System.Math.Max(LimbIterations, 1), tolerance: MathF.Max(LimbTolerance, 1e-6f),
                stallNudgeRadians: StallNudgeRadians);
            if (float3.Distance(WalkedEnd(joints, limb.ChainLengths, root), at) <= tolerance)
            {
                hi = mid;
                Array.Copy(joints, _heldFold, n);
            }
            else
                lo = mid;
        }
        Array.Copy(_heldFold, joints, n);
    }

    private static float PlanLength(ref LimbChain limb)
    {
        float total = 0f;
        for (int i = 0; i < limb.ChainLengths.Length; i++)
            total += limb.ChainLengths[i];
        return total;
    }

    private void SeedLimbPose(ref LimbChain limb, float3 root, float3 goal, float3 normal)
    {
        EnsureFoldPlan(ref limb);
        float3 reach = goal - root;
        float distance = reach.Length;
        float3 direction = reach.Normalized;
        float restSpan = BuildLimbPose(ref limb, root, direction, normal, 0f, true);
        bool folding = distance < restSpan;
        float lo = 0f, hi = 1f;
        for (int i = 0; i < 16; i++)
        {
            float mid = (lo + hi) * 0.5f;
            float span = BuildLimbPose(ref limb, root, direction, normal, mid, folding);
            if (folding ? span > distance : span < distance)
                lo = mid;
            else
                hi = mid;
        }
        float blend = (lo + hi) * 0.5f;
        BuildLimbPose(ref limb, root, direction, normal, blend, folding);
        var joints = limb.Joints;
        floatQ aim = FabrikSolver.FromToRotation(joints[^1] - root, reach, normal);
        for (int i = 1; i < joints.Length; i++)
            joints[i] = root + aim * (joints[i] - root);
        limb.LastFoldSeed = 0f;
        for (int i = 1; i < limb.Hinges.Length; i++)
            limb.LastFoldSeed = MathF.Max(limb.LastFoldSeed,
                MathF.Abs(limb.Hinges[i].Rest - (folding ? limb.FoldAngles[i] : limb.Hinges[i].ExtendLimit)) * blend);
    }

    private static float BuildLimbPose(ref LimbChain limb, float3 root, float3 direction, float3 normal, float blend, bool folding)
    {
        var joints = limb.Joints;
        joints[0] = root;
        for (int i = 0; i < limb.ChainLengths.Length; i++)
        {
            if (i > 0)
            {
                var hinge = limb.Hinges[i];
                float endAngle = folding ? limb.FoldAngles[i] : hinge.ExtendLimit;
                float angle = hinge.Rest + (endAngle - hinge.Rest) * blend;
                direction = FabrikSolver.RotateInPlane(direction, normal, angle);
            }
            joints[i + 1] = joints[i] + direction * limb.ChainLengths[i];
        }
        return float3.Distance(root, joints[^1]);
    }

    // reset to bind pose and re-measure. split from Solve so targets build from this frames rest, stand heights
    // sole plane girdle positions, not last frames solved pose. Solve calls this if needed
    public void BeginFrame()
    {
        if (!IsReady)
            return;
        FixTransforms();
        ReadPose();
        _frameBegun = true;
    }

    public void Solve(LimbTarget[] paws, in HeadTarget head, in ChassisTarget chassis)
    {
        if (!IsReady || paws == null || paws.Length < QuadLimb.Count)
            return;

        if (!_frameBegun)
            BeginFrame();
        _frameBegun = false;

        float3 pelvisTarget = (_pelvisEnd ?? _spine[0]).GlobalPosition + LocomotionOffset;
        float3 chestTarget = _spine[^1].GlobalPosition + LocomotionOffset;
        float3 spineStart;
        if (chassis.Valid)
        {
            pelvisTarget = chassis.PelvisPosition + LocomotionOffset;
            chestTarget = chassis.ChestPosition + LocomotionOffset;
            float3 crouchedChest = chestTarget;
            pelvisTarget = LimitCrouchHeight(pelvisTarget, false, paws, chestTarget);
            chestTarget = LimitCrouchHeight(crouchedChest, true, paws, pelvisTarget);
            // forelegs folded all the way hold the chest up. the rear comes up by as much or the back tips up at the
            // front, the forelegs fold less on a tipped back and the chest has to go higher still
            float held = chestTarget.y - crouchedChest.y;
            if (held > 1e-4f && pelvisTarget.y < chassis.PelvisPosition.y + LocomotionOffset.y + held)
            {
                pelvisTarget.y = chassis.PelvisPosition.y + LocomotionOffset.y + held;
                chestTarget = LimitCrouchHeight(crouchedChest, true, paws, pelvisTarget);
            }

            spineStart = SpineStart(pelvisTarget, chestTarget);
            // move the common body ancestor so separate head and spine branches stay together
            bool pelvisIsRoot = _spineRootIndex == 0;
            var bodyRoot = _bodyRoot ?? _spine[_spineRootIndex];
            float3 shift = (pelvisIsRoot ? spineStart : chestTarget) - _spine[_spineRootIndex].GlobalPosition;
            WriteGlobalPosition(bodyRoot, bodyRoot.GlobalPosition + shift);
        }
        else
            spineStart = SpineStart(pelvisTarget, chestTarget);

        SolveSpineBeam(spineStart, chestTarget, chassis);

        if (head.Valid && _neck.Count > 0)
        {
            SolveNeck(head.Position, head.PositionWeight, NeckYaw(head.Rotation) * System.Math.Clamp(head.RotationWeight, 0f, 1f));
            WriteHeadFacing(_neck[^1], head.Rotation, head.RotationWeight);
        }

        for (int i = 0; i < QuadLimb.Count; i++)
            SolveLimb(ref _limbs[i], paws[i]);
        RecordLeft();
    }

    // unequal segment lengths leave a min reach even at full flex. keep the body above it from planted supports so a
    // paw lift doesnt lift or tilt the body
    private float3 LimitCrouchHeight(float3 anchor, bool front, LimbTarget[] paws, float3 otherEnd)
    {
        var pelvisEnd = _pelvisEnd ?? _spine[0];
        var bodyBone = front ? _spine[^1] : pelvisEnd;
        // bones are still at rest in here
        float3 restBack = _spine[^1].GlobalPosition - pelvisEnd.GlobalPosition;
        for (int i = 0; i < QuadLimb.Count; i++)
        {
            ref var limb = ref _limbs[i];
            ref var target = ref paws[i];
            if (QuadLimb.IsFront((QuadLimbId)i) != front || !limb.RestValid
                || !target.Valid || !target.GroundAlign || target.PositionWeight <= 1e-4f)
                continue;
            EnsureFoldPlan(ref limb);
            float3 direction = limb.ChainRestRootToEnd.Normalized;
            float planned = BuildLimbPose(ref limb, float3.Zero, direction, limb.RestPlaneNormal, 1f, true);
            float3 restOffset = limb.Bones[limb.ChainStart].GlobalPosition - bodyBone.GlobalPosition;
            float3 offset = restOffset;
            float3 support = target.HasSupportPosition ? target.SupportPosition : target.Position;
            float lifted = 1f - System.Math.Clamp(target.StepLift, 0f, 1f);
            floatQ tilt = floatQ.Identity;
            float height = 0f;
            int start = limb.ChainStart;
            float3 blade = start > 0 ? limb.RestOffsets[start] - limb.RestOffsets[start - 1] : float3.Zero;
            float3 bladeShift = float3.Zero;
            // the shortest span leans with where the paw is and with the back, the hinges tilt with it. a chest held over
            // a sunk pelvis folds the forelegs less than a level back does, read level a crouched deer put its front
            // hooves 2 cm into the floor. a few goes settle the height and the tilt that gives -xlinka
            for (int k = 0; k < 4; k++)
            {
                float3 horizontal = anchor + offset - support;
                horizontal.y = 0f;
                // a swing passes under the root, so a paw planted far back cant let the body down further than the leg
                // folds when it comes through
                float3 swing = anchor + offset - target.Position;
                swing.y = 0f;
                if (swing.LengthSquared < horizontal.LengthSquared)
                    horizontal = swing;
                horizontal *= lifted;
                if (k == 0)
                    height = MathF.Sqrt(MathF.Max(planned * planned - horizontal.LengthSquared, 0f));
                float minimum;
                floatQ bladeTurn = floatQ.Identity;
                if (start > 0)
                {
                    // the blade swings toward the paw before the leg folds and takes the shoulder hinge and the
                    // leg root with it, read off the blade at rest the fold comes out short and the hoof sinks -xlinka
                    float3 toPaw = horizontal * -1f - float3.Up * height;
                    float3 bladeToPaw = toPaw + tilt * blade + bladeShift;
                    bladeTurn = floatQ.AxisAngleRad(limb.RestPlaneNormal, BladeSwing(ref limb, bladeToPaw));
                    minimum = MathF.Max(planned, MinSpanToward(ref limb, tilt.Inverse * (bladeTurn.Inverse * toPaw)));
                }
                else
                    minimum = MathF.Max(planned,
                        MinSpanToward(ref limb, tilt.Inverse * (horizontal * -1f - float3.Up * height)));
                height = MathF.Sqrt(MathF.Max(minimum * minimum - horizontal.LengthSquared, 0f));
                float3 at = anchor;
                at.y = MathF.Max(anchor.y, support.y + height - offset.y);
                tilt = FabrikSolver.FromToRotation(restBack, front ? at - otherEnd : otherEnd - at);
                offset = tilt * restOffset;
                if (start > 0)
                {
                    float3 tiltedBlade = tilt * blade;
                    bladeShift = bladeTurn * tiltedBlade - tiltedBlade;
                    offset += bladeShift;
                }
            }
            anchor.y = MathF.Max(anchor.y, support.y + height - offset.y);
        }
        return anchor;
    }

    // hips riding on a body bone ahead of them seesaw up as the back pitches nose down, so the body bone goes where
    // the whole back turned as one puts the hips on the pelvis target. aim the body bone at it and the rear stands
    // 2 cm tall and the hind paws skate on every bloody walk -xlinka
    private float3 SpineStart(float3 pelvisTarget, float3 chestTarget)
    {
        var hips = _pelvisEnd;
        if (hips == null || hips == _spine[0])
            return pelvisTarget;
        floatQ turn = FabrikSolver.FromToRotation(_spine[^1].GlobalPosition - hips.GlobalPosition, chestTarget - pelvisTarget, float3.Up);
        return pelvisTarget + turn * (_spine[0].GlobalPosition - hips.GlobalPosition);
    }

    private int SpineIndex(int index) => _spineRootIndex == 0 ? index : _spine.Count - 1 - index;

    // spine links used by the solve, root to end. two bones almost on the same spot count as one joint. a
    // chest 2 mm off the spine bone under it takes its turn from that tiny link and any lean of the body
    // throws the whole neck forward - xlinka
    private int[] _spineLink = Array.Empty<int>();
    private float3[] _spineRestLink = Array.Empty<float3>();
    private int _spineLinks;
    private const float ShortLink = 0.05f;

    private void LinkSpine()
    {
        int n = _spine.Count;
        float least = 0f;
        for (int i = 0; i < n - 1; i++)
            least += float3.Distance(_spine[SpineIndex(i)].GlobalPosition, _spine[SpineIndex(i + 1)].GlobalPosition);
        least *= ShortLink;
        float3 end = _spine[SpineIndex(n - 1)].GlobalPosition;
        float3 from = _spine[SpineIndex(0)].GlobalPosition;
        _spineLinks = 0;
        for (int i = 0; i < n - 1; i++)
        {
            _spineLink[i] = _spineLinks;
            float3 next = _spine[SpineIndex(i + 1)].GlobalPosition;
            if (i + 1 < n - 1 && (float3.Distance(from, next) < least || float3.Distance(next, end) < least))
                continue;
            float3 link = next - from;
            float length = link.Length;
            _spineLengths[_spineLinks] = length;
            _spineRestLink[_spineLinks] = length > 1e-6f ? link / length : _restBodyForward;
            _spineLinks++;
            from = next;
        }
        _spineLink[n - 1] = System.Math.Max(_spineLinks - 1, 0);
    }

    private void SolveSpineBeam(float3 pelvisTarget, float3 chestTarget, in ChassisTarget chassis)
    {
        int n = _spine.Count;
        if (n < 2)
            return;

        float3 rootTarget = _spineRootIndex == 0 ? pelvisTarget : chestTarget;
        float3 endTarget = _spineRootIndex == 0 ? chestTarget : pelvisTarget;
        float3 root = _spine[SpineIndex(0)].GlobalPosition;
        float3 restSpan = _spine[SpineIndex(n - 1)].GlobalPosition - root;
        float3 targetSpan = endTarget - rootTarget;
        floatQ turn = FabrikSolver.FromToRotation(restSpan, targetSpan, float3.Up);
        if (_spineChain.Length != _spineLinks || _spineJoints.Length != _spineLinks + 1)
        {
            _spineJoints = new float3[_spineLinks + 1];
            _spineChain = new float[_spineLinks];
            _spineChainLimits = new FabrikSolver.JointLimit[_spineLinks];
        }
        _spineJoints[0] = rootTarget;
        for (int i = 0; i < _spineLinks; i++)
        {
            _spineChain[i] = _spineLengths[i];
            _spineChainLimits[i] = _spineLimits[i];
            _spineJoints[i + 1] = _spineJoints[i] + turn * (_spineRestLink[i] * _spineLengths[i]);
        }

        // seed from the authored curve in the target frame, keep every segment length. root-to-leaf is also the order
        // rotations must reach the skeleton
        FabrikSolver.SolveChain(_spineJoints, _spineChain, endTarget, _spineChainLimits, _curBodyForward, iterations: 10,
            tolerance: MathF.Max(RestBodyLength * 0.0001f, 0.00001f));

        float rearRoll = chassis.Valid ? System.Math.Clamp(chassis.RearRoll, -MaxBodyRoll, MaxBodyRoll) : 0f;
        float frontRoll = chassis.Valid ? System.Math.Clamp(chassis.FrontRoll, -MaxBodyRoll, MaxBodyRoll) : 0f;
        float3 beamForward = chestTarget - pelvisTarget;
        if (beamForward.LengthSquared < 1e-8f)
            beamForward = _curBodyForward;
        beamForward = beamForward.Normalized;

        for (int i = 0; i < n; i++)
        {
            int index = SpineIndex(i);
            int link = _spineLink[i];
            float3 dir = _spineJoints[link + 1] - _spineJoints[link];
            float t = (float)index / (n - 1);
            float roll = rearRoll + (frontRoll - rearRoll) * t;
            float3 up = floatQ.AxisAngleRad(beamForward, roll) * float3.Up;
            ApplySpineSwing(_spine[index], _spineRestLink[link], dir, up);
        }
    }
    // the neck swings as a whole towards the head and keeps its curve, leftover distance bends it in the bodys front
    // to back plane. joint by joint an upright neck with the head a few cm low has no set way to fold and rounding
    // flips it between two, absolute pain - xlinka
    private void SolveNeck(float3 headPos, float positionWeight, float headYaw)
    {
        int links = _neck.Count - 1;
        if (links < 1)
            return;

        positionWeight = System.Math.Clamp(positionWeight, 0f, 1f);
        if (positionWeight <= 1e-4f)
            return;

        var basis = _neck[0].Parent;
        floatQ basisRest = floatQ.Identity;
        while (basis != null && !_restRot.TryGetValue(basis, out basisRest))
            basis = basis.Parent;
        floatQ carried = basis != null ? (basis.GlobalRotation * basisRest.Inverse).Normalized : floatQ.Identity;

        float3 root = _neck[0].GlobalPosition;
        float total = 0f;
        float3 rest = float3.Zero;
        for (int i = 0; i < links; i++)
        {
            _neckRest[i] = carried * (_restDir.TryGetValue(_neck[i], out var dir) ? dir : float3.Up);
            rest += _neckRest[i] * _neckLengths[i];
            total += _neckLengths[i];
        }
        float restLength = rest.Length;
        if (total < 1e-5f || restLength < total * 0.05f)
            return;

        float3 line = rest / restLength;
        float3 to = float3.Lerp(rest, headPos - root, positionWeight);
        float along = float3.Dot(to, line);
        float3 across = to - line * along;

        float loose = System.Math.Clamp(1f - NeckStiffness, 0.05f, 1f);
        float lean = loose * MaxNeckBendPerJoint;
        float side = across.Length;
        if (side > 1e-6f)
        {
            float ahead = MathF.Max(float3.Dot(across, carried * _neckAhead) / side, 0f);
            float most = restLength * MathF.Sin(MathF.Min(lean + (MathF.Max(MaxNeckStoop, lean) - lean) * ahead, 1.4f));
            if (side > most)
            {
                across *= most / side;
                side = most;
            }
        }
        // head lower than the neck can reach by leaning. the neck only shortens a little, the body does the rest
        float swung = MathF.Sqrt(MathF.Max(restLength * restLength - side * side, 0f));
        if (along < swung)
        {
            float give = restLength * NeckGive * loose;
            along = swung - give * MathF.Tanh((swung - along) * NeckFollow / give);
        }

        float3 chord = line * along + across;
        float length = chord.Length;
        // the last centimetre before straight takes out most of the bend, so ease into it and never go fully straight
        float room = (total - restLength) * NeckStraighten;
        if (length > restLength)
            length = room > 1e-6f ? restLength + room * MathF.Tanh((length - restLength) * NeckFollow / room) : restLength;
        BendNeckTo(length, carried * _neckHinge, line, restLength, total);

        float3 bent = float3.Zero;
        for (int i = 0; i < links; i++)
            bent += _neckBent[i] * _neckRest[i] * _neckLengths[i];
        floatQ swing = FabrikSolver.FromToRotation(bent, chord);

        // an upright neck turns with the head, the head bone taking the whole turn wrings the skin at one joint. a level
        // neck swings sideways instead, so each link turns by how upright it stands
        float passed = 0f;
        for (int i = 0; i < links; i++)
        {
            var bone = _neck[i];
            passed += _neckLengths[i];
            if (!_restRot.TryGetValue(bone, out var restRot))
                continue;
            float3 dir = (swing * _neckBent[i] * _neckRest[i]).Normalized;
            float share = _neckHoldsLimb[i] ? 0f : headYaw * NeckTurnShare * (passed / total) * MathF.Max(dir.y, 0f);
            WriteGlobalRotation(bone, (floatQ.AxisAngle(dir, share) * swing * _neckBent[i] * carried * restRot).Normalized);
        }
    }

    // how far the body steps back when the head is too low. the neck leans forward by that much instead of folding,
    // and the head still ends up under the view
    public float StoopReach(float3 headPos)
    {
        if (_neck.Count < 2)
            return 0f;
        float3 rest = float3.Zero;
        for (int i = 0; i < _neck.Count - 1; i++)
            rest += (_restDir.TryGetValue(_neck[i], out var dir) ? dir : float3.Up) * _neckLengths[i];
        float length = rest.Length;
        if (length < 1e-5f)
            return 0f;
        float ahead = float3.Dot(rest, _neckAhead);
        float level = MathF.Asin(System.Math.Clamp(ahead / length, -1f, 1f));
        float wanted = MathF.Acos(System.Math.Clamp((headPos.y - _neck[0].GlobalPosition.y) / length, 0f, 1f));
        wanted = MathF.Min(wanted, MathF.Max(level, 0f) + MaxNeckStoop);
        // near zero for small leans, so a head bobbing by a centimetre doesnt push the body back and forth
        float lean = MathF.Max(MathF.Sin(wanted) - MathF.Max(ahead / length, 0f), 0f);
        return length * lean * lean / (lean + 0.2f);
    }

    private void BendNeckTo(float length, float3 hinge, float3 line, float restLength, float total)
    {
        int links = _neck.Count - 1;
        bool straighten = length > restLength;
        float reach = 1f;
        if (links < 2 || MathF.Abs(length - restLength) < total * 1e-5f)
            reach = 0f;
        else if (!straighten || length < total * 0.99999f)
        {
            float low = 0f, high = 1f;
            for (int step = 0; step < 16; step++)
            {
                reach = (low + high) * 0.5f;
                float span = NeckSpan(reach, straighten, hinge, line);
                if (span < length == straighten)
                    low = reach;
                else
                    high = reach;
            }
        }
        NeckSpan(reach, straighten, hinge, line);
    }

    private float NeckSpan(float amount, bool straighten, float3 hinge, float3 line)
    {
        float3 end = float3.Zero;
        for (int i = 0; i < _neck.Count - 1; i++)
        {
            _neckBent[i] = straighten
                ? floatQ.Slerp(floatQ.Identity, FabrikSolver.FromToRotation(_neckRest[i], line), amount)
                : floatQ.AxisAngle(hinge, amount * MaxNeckBow * _neckBow[i]);
        }
        for (int i = 0; i < _neck.Count - 1; i++)
        {
            _neckBent[i] = _neckBent[_neckWith[i]];
            end += _neckBent[i] * _neckRest[i] * _neckLengths[i];
        }
        return end.Length;
    }

    // share of its rest length the neck may shorten at zero stiffness, past that the head stays above the view
    private const float NeckGive = 0.2f;
    private const float MaxNeckBow = 1.3f;
    // share of a small head bob the neck follows. at 1 a centimetre bends an upright neck 12
    // degrees at the joint and it wobbles
    private const float NeckFollow = 0.6f;
    // radians the neck may lower forward when the legs cant fold far enough for a low head
    private const float MaxNeckStoop = 0.95f;
    // 0 = rest curve, 1 = fully straight, how far the neck stretches for a head held too high
    private const float NeckStraighten = 0.5f;
    // share of the heads yaw that the top of the neck takes
    private const float NeckTurnShare = 0.7f;

    private float3[] _neckRest = Array.Empty<float3>();
    private floatQ[] _neckBent = Array.Empty<floatQ>();
    // lean per neck link when the neck bows, the sign follows the curve it already
    // has. a straight neck bows base forward
    private float[] _neckBow = Array.Empty<float>();
    private bool[] _neckHoldsLimb = Array.Empty<bool>();
    // index of the link this one bends with, its own unless the link is too short
    private int[] _neckWith = Array.Empty<int>();
    private float3 _neckHinge = float3.Right;
    private float3 _neckAhead = float3.Backward;

    private void CaptureNeckBow()
    {
        int links = _neck.Count - 1;
        if (links < 1)
            return;
        float3 forward = _restBodyForward;
        forward.y = 0f;
        _neckAhead = forward.LengthSquared > 1e-8f ? forward.Normalized : float3.Backward;
        _neckHinge = float3.Cross(float3.Up, _neckAhead).Normalized;

        float total = 0f, curve = 0f, widest = 0f, passed = 0f;
        for (int i = 0; i < links; i++)
        {
            total += _neckLengths[i];
            if (i > 0 && _restDir.TryGetValue(_neck[i - 1], out var below) && _restDir.TryGetValue(_neck[i], out var above))
                curve += MathF.Asin(System.Math.Clamp(float3.Dot(float3.Cross(below, above), _neckHinge), -1f, 1f));
        }
        float way = curve > 0.05f ? -1f : 1f;
        for (int i = 0; i < links; i++)
        {
            _neckBow[i] = total > 1e-6f ? 1f - (2f * passed + _neckLengths[i]) / total : 0f;
            widest = MathF.Max(widest, MathF.Abs(_neckBow[i]));
            passed += _neckLengths[i];
        }
        int whole = -1;
        for (int i = 0; i < links; i++)
        {
            _neckBow[i] = widest > 1e-6f ? way * _neckBow[i] / widest : 0f;
            if (_neckLengths[i] >= total * ShortLink)
                whole = i;
            _neckWith[i] = System.Math.Max(whole, 0);
        }
        for (int i = links - 2; i >= 0; i--)
        {
            if (_neckLengths[_neckWith[i]] < total * ShortLink)
                _neckWith[i] = _neckWith[i + 1];
        }
    }

    // THE DIGITIGRADE LIMB SOLVE -xlinka
    private void SolveLimb(ref LimbChain limb, in LimbTarget target)
    {
        if (!limb.RestValid || limb.Bones == null || limb.Bones.Length < 3 || !target.Valid)
        {
            return;
        }

        var paw = limb.Bones[^1];
        int start = limb.ChainStart;
        float3 limbRoot = limb.Bones[0].GlobalPosition;
        float weight = System.Math.Clamp(target.PositionWeight, 0f, 1f);
        if (weight <= 1e-4f)
        {
            ApplyPawTarget(ref limb, target);
            return;
        }

        // rest paw rides the LIVE root not ReadPose, the pelvis write above moved every limb root after rest was
        // measured
        // a stale rest end blends the partial weight toward where the paw was before the body stood up
        float3 restEnd = paw.GlobalPosition;
        float3 goal = float3.Lerp(restEnd, target.Position, weight);

        // girdle bone first, chain root second. the scapula takes a small clamped share of the swing, the chain roots
        // wherever that leaves the humerus
        limb.LastScapulaSwing = 0f;
        float3 root = limbRoot;
        float3 rootReference = float3.Zero;
        bool hasRootReference = false;
        if (start > 0)
        {
            root = SolveScapula(ref limb, goal, out rootReference);
            hasRootReference = rootReference.LengthSquared > 1e-10f;
        }

        Stretch(ref limb, float3.Distance(root, goal));

        // reach is the full stretched length, a 2% margin on a near-extended leg hangs the paw that far above the floor -xlinka
        float3 toGoal = goal - root;
        float dist = toGoal.Length;
        limb.LastReachClamped = false;
        if (dist > limb.ChainLength && dist > 1e-6f)
        {
            goal = root + toGoal / dist * limb.ChainLength;
            toGoal = goal - root;
            dist = limb.ChainLength;
            limb.LastReachClamped = true;
        }
        if (toGoal.LengthSquared < 1e-10f)
            return;

        // 3-arg overload, otherwise a paw swinging past its own root flips the plane at the antiparallel crossing
        // and a trot does swing that bloody far
        // a girdle leg's plane turns with the bone carrying the girdle, the shoulder hinge is measured off that girdle.
        // kept in the rest frame a body turned 3 degrees off the avatar folds one foreleg 1.5 cm short -xlinka
        floatQ carried = start > 0 ? CarriedTurn(limb.Bones[0]) : floatQ.Identity;
        floatQ swing = FabrikSolver.FromToRotation(
            carried * limb.ChainRestRootToEnd, toGoal, carried * limb.RestPlaneNormal) * carried;
        float3 planeNormal = swing * limb.RestPlaneNormal;

        // pooled, no fresh float3[n] per limb per frame
        var joints = limb.Joints;
        int n = joints.Length;
        float3 chainRestBase = limb.RestOffsets[start];
        for (int i = 0; i < n; i++)
            joints[i] = root + swing * (limb.RestOffsets[start + i] - chainRestBase);

        if (planeNormal.LengthSquared > 1e-10f)
        {
            planeNormal = planeNormal.Normalized;
            for (int i = 1; i < n; i++)
            {
                float3 offset = joints[i] - root;
                joints[i] = root + (offset - planeNormal * float3.Dot(offset, planeNormal));
            }
        }

        // a bend goal nudges the plane, never replaces it, so a hint steers the knee but cant invert the joint
        // the solver holds the chain to the plane it gets so pass the NUDGED one or the nudge flattens straight back out
        if (target.HasBendGoal && BendGoalWeight > 1e-3f)
        {
            float3 goalDir = toGoal.Normalized;
            float3 hint = target.BendGoal - root;
            float3 inPlane = hint - goalDir * float3.Dot(hint, goalDir);
            if (inPlane.LengthSquared > 1e-8f)
            {
                inPlane = inPlane.Normalized;
                float blend = System.Math.Clamp(BendGoalWeight, 0f, 1f) * 0.5f;
                for (int i = 1; i < n - 1; i++)
                {
                    float3 offset = joints[i] - root;
                    float along = float3.Dot(offset, goalDir);
                    float bendDist = (offset - goalDir * along).Length;
                    float3 nudged = root + goalDir * along + inPlane * bendDist;
                    joints[i] = float3.Lerp(joints[i], nudged, blend);
                }
                planeNormal = RecoverPlaneNormal(joints, root, goalDir, planeNormal);
            }
        }

        for (int i = 0; i < n - 1; i++)
            limb.ChainLengths[i] = limb.Lengths[start + i];

        // fold or straighten the seed to the target span first, the iterations only polish. SeedPlanarFold has why a
        // crouch cant be left to them
        SeedLimbPose(ref limb, root, goal, planeNormal);

        FabrikSolver.SolveHingeChain(
            joints, limb.ChainLengths, goal, planeNormal, limb.Hinges,
            hasRootReference, rootReference, limb.BestJoints, out limb.LastStats,
            iterations: System.Math.Max(LimbIterations, 1), tolerance: MathF.Max(LimbTolerance, 1e-6f),
            stallNudgeRadians: StallNudgeRadians);

        // a goal a few mm inside the shortest fold stalls over a centimetre off and misses the end pin, the paw sinks
        // that far into the floor. back out along the reach to the nearest span MeasureMinSpan would pass -xlinka
        if (!limb.LastStats.EndPinned && !limb.LastReachClamped)
            HoldNearestFold(ref limb, root, goal, planeNormal, hasRootReference, rootReference);

        // bones are written as rotations, the rendered chain is root + segments at exact length not the solved joints
        // one rigid rotation about the root keeps hinge angles and leaves only radial error -xlinka
        float3 prevOld = joints[0];
        joints[0] = root;
        for (int i = 0; i < n - 1; i++)
        {
            float3 dir = joints[i + 1] - prevOld;
            prevOld = joints[i + 1];
            float len = dir.Length;
            joints[i + 1] = len > 1e-8f ? joints[i] + dir / len * limb.ChainLengths[i] : joints[i];
        }
        float3 rendered = joints[n - 1] - root;
        float renderedLen = rendered.Length;
        limb.LastRadialShortfall = dist - renderedLen;
        limb.LastRenderedError = float3.Distance(joints[n - 1], goal);
        if (renderedLen > 1e-6f && limb.LastRenderedError > LimbTolerance)
        {
            floatQ aim = FabrikSolver.FromToRotation(rendered, toGoal, planeNormal);
            for (int i = 1; i < n; i++)
                joints[i] = root + aim * (joints[i] - root);
            limb.LastRenderedError = float3.Distance(joints[n - 1], goal);
        }

        for (int i = 0; i < n - 1; i++)
        {
            float3 dir = joints[i + 1] - joints[i];
            if (dir.LengthSquared > 1e-10f)
            {
                ApplySwing(limb.Bones[start + i], dir);
            }
        }

        ApplyPawTarget(ref limb, target);
    }

    private void ApplyPawTarget(ref LimbChain limb, in LimbTarget target)
    {
        var paw = limb.Bones[^1];
        float weight = System.Math.Clamp(target.RotationWeight, 0f, 1f);
        if (weight <= 1e-4f)
            return;

        if (_restRot.TryGetValue(paw, out var restPawRot))
        {
            if (target.GroundAlign)
            {
                WriteGlobalRotation(paw, floatQ.Slerp(paw.GlobalRotation, GroundPawRotation(restPawRot, target), weight).Normalized);
            }
            else
            {
                WriteGlobalRotation(paw, floatQ.Slerp(paw.GlobalRotation, target.Rotation, weight).Normalized);
            }
        }

        SolveToe(paw, limb.Toe, limb.ToeRel, target.StepLift);
    }

    private float3 SolveScapula(ref LimbChain limb, float3 goal, out float3 solvedDir)
    {
        var scapula = limb.Bones[0];
        float3 scapPos = scapula.GlobalPosition;
        var upper = limb.Bones[limb.ChainStart];
        float3 liveDir = upper.GlobalPosition - scapPos;
        float len = liveDir.Length;
        solvedDir = liveDir.LengthSquared > 1e-10f ? liveDir.Normalized : float3.Zero;
        if (solvedDir.LengthSquared < 0.5f || len < 1e-6f)
            return upper.GlobalPosition;

        float3 nrm = limb.RestPlaneNormal;
        float angle = BladeSwing(ref limb, goal - scapPos);
        limb.LastScapulaSwing = angle;
        if (MathF.Abs(angle) > 1e-5f)
        {
            float alongNormal = float3.Dot(solvedDir, nrm);
            float3 inPlane = solvedDir - nrm * alongNormal;
            float inPlaneLen = inPlane.Length;
            if (inPlaneLen > 1e-6f)
            {
                float3 rotated = FabrikSolver.RotateInPlane(inPlane / inPlaneLen, nrm, angle) * inPlaneLen
                                 + nrm * alongNormal;
                WriteGlobalRotation(scapula, FabrikSolver.FromToRotation(solvedDir, rotated) * scapula.GlobalRotation);
                solvedDir = rotated.Normalized;
            }
        }

        solvedDir = upper.GlobalPosition - limb.Bones[limb.ChainStart - 1].GlobalPosition;
        return upper.GlobalPosition;
    }

    // radians the blade swings in the leg plane toward a paw at this offset, the leg solve and the crouch limit both use it
    private float BladeSwing(ref LimbChain limb, float3 bladeToPaw)
    {
        float3 nrm = limb.RestPlaneNormal;
        float3 restReach = limb.RestRootToEnd - nrm * float3.Dot(limb.RestRootToEnd, nrm);
        float3 toGoal = bladeToPaw;
        toGoal -= nrm * float3.Dot(toGoal, nrm);
        if (restReach.LengthSquared > 1e-10f && toGoal.LengthSquared > 1e-10f)
        {
            float swingAngle = FabrikSolver.SignedAngle(restReach.Normalized, toGoal.Normalized, nrm);
            return System.Math.Clamp(swingAngle * ScapulaWeight, -MaxScapulaSwing, MaxScapulaSwing);
        }
        return 0f;
    }

    // turn since rest of the nearest solved bone above, bones in between that nothing writes ride along with it
    private floatQ CarriedTurn(Slot bone)
    {
        for (var at = bone.Parent; at != null; at = at.Parent)
        {
            if (_restRot.TryGetValue(at, out var rest))
                return (at.GlobalRotation * rest.Inverse).Normalized;
        }
        return floatQ.Identity;
    }

    private static float3 RecoverPlaneNormal(float3[] joints, float3 root, float3 goalDir, float3 fallback)
    {
        float3 bestOffset = float3.Zero;
        float bestDist = 0f;
        for (int i = 1; i < joints.Length - 1; i++)
        {
            float3 offset = joints[i] - root;
            float d = (offset - goalDir * float3.Dot(offset, goalDir)).Length;
            if (d > bestDist)
            {
                bestDist = d;
                bestOffset = offset;
            }
        }
        float3 normal = float3.Cross(goalDir, bestOffset);
        if (normal.LengthSquared < 1e-10f)
            return fallback;
        normal = normal.Normalized;
        return float3.Dot(normal, fallback) < 0f ? -normal : normal;
    }

    // over-extend a hair instead of a hard clamp, smoothstepped in before full reach so theres no derivative jump at
    // full extension, the visible pop
    // measured and applied on the CHAIN, the scapula isnt part of the reach and doesnt stretch
    private void Stretch(ref LimbChain limb, float dist)
    {
        if (limb.ChainLength < 1e-5f)
            return;
        float ratio = dist / limb.ChainLength;
        const float kStart = 0.9f;
        if (ratio <= kStart)
            return;

        float t = System.Math.Clamp((ratio - kStart) / MathF.Max(MaxStretch - kStart, 1e-4f), 0f, 1f);
        float ease = t * t * (3f - 2f * t);
        float scale = 1f + (MaxStretch - 1f) * ease;

        int start = limb.ChainStart;
        limb.TotalLength = 0f;
        limb.ChainLength = 0f;
        for (int i = 0; i < limb.Lengths.Length; i++)
        {
            if (i >= start)
            {
                var child = limb.Bones[i + 1];
                // local offsets keep the armature scale, BeginFrame restores the bind lengths
                child.LocalPosition.SetValueSilently(child.LocalPosition.Value * scale, change: true);
                limb.Lengths[i] *= scale;
                limb.ChainLength += limb.Lengths[i];
            }
            limb.TotalLength += limb.Lengths[i];
        }
    }

    // authored pitch and roll stay, aligning +Y to the ground normal rolls every paw whose Y runs along the segment
    private floatQ GroundPawRotation(floatQ restPawRot, in LimbTarget target)
    {
        float3 normal = target.GroundNormal.LengthSquared > 1e-6f ? target.GroundNormal.Normalized : float3.Up;

        float3 forward = target.HasGroundRotation
            ? target.GroundRotation * float3.Backward
            : target.GroundForward.LengthSquared > 1e-6f ? target.GroundForward : _curBodyForward;
        forward.y = 0f;
        if (forward.LengthSquared < 1e-6f)
        {
            forward = _curBodyForward;
            forward.y = 0f;
            if (forward.LengthSquared < 1e-6f)
                forward = _restBodyForward;
        }
        forward = forward.LengthSquared > 1e-6f ? forward.Normalized : float3.Backward;

        float3 restBody = _restBodyForward;
        restBody.y = 0f;
        restBody = restBody.LengthSquared > 1e-6f ? restBody.Normalized : float3.Backward;

        floatQ rot = FabrikSolver.FromToRotation(restBody, forward, float3.Up) * restPawRot;

        float upDot = System.Math.Clamp(float3.Dot(float3.Up, normal), -1f, 1f);
        if (upDot < 0.9999f)
        {
            float3 axis = float3.Cross(float3.Up, normal);
            if (axis.LengthSquared > 1e-8f)
            {
                float angle = MathF.Min(MathF.Acos(upDot), MathF.PI * 0.25f);
                rot = floatQ.AxisAngleRad(axis.Normalized, angle) * rot;
            }
        }

        return rot;
    }

    private void SolveToe(Slot paw, Slot? toe, floatQ toeRel, float stepLift)
    {
        if (paw == null || toe == null || toe.IsDestroyed)
            return;

        floatQ pawRot = paw.GlobalRotation;
        floatQ toeRot = pawRot * toeRel;
        if (stepLift > 1e-3f)
        {
            float3 right = pawRot * float3.Right;
            toeRot = floatQ.AxisAngle(right, stepLift * ToeCurlRadians) * toeRot;
        }
        WriteGlobalRotation(toe, toeRot);
    }

    private float BodyYaw()
    {
        float3 flat = _curBodyForward;
        flat.y = 0f;
        flat = flat.LengthSquared > 1e-6f ? flat.Normalized : _restBodyForward;
        return MathF.Atan2(flat.x, flat.z);
    }

    // head yaw relative to the body, faded out near straight up or down where yaw flips
    private float NeckYaw(in floatQ look)
    {
        float3 flat = look * float3.Backward;
        flat.y = 0f;
        float level = flat.Length;
        if (level < 1e-4f)
            return 0f;
        float yaw = System.Math.Clamp(WrapPi(MathF.Atan2(flat.x, flat.z) - BodyYaw()), -MaxHeadYaw, MaxHeadYaw);
        return yaw * MathF.Min(level / 0.4f, 1f);
    }

    // clamp view yaw against the body, keep the heads authored axes and headset tilt
    private void WriteHeadFacing(Slot head, in floatQ lookRotation, float rotationWeight)
    {
        rotationWeight = System.Math.Clamp(rotationWeight, 0f, 1f);
        if (head == null || head.IsDestroyed || rotationWeight <= 1e-4f)
            return;
        if (!_restRot.TryGetValue(head, out var restRot))
        {
            WriteGlobalRotation(head, lookRotation);
            return;
        }

        float3 look = lookRotation * float3.Backward;
        if (look.LengthSquared < 1e-8f)
        {
            WriteGlobalRotation(head, restRot);
            return;
        }
        look = look.Normalized;

        float3 lookFlat = look;
        lookFlat.y = 0f;
        if (lookFlat.LengthSquared < 1e-6f)
            lookFlat = _curBodyForward;
        lookFlat = lookFlat.LengthSquared > 1e-6f ? lookFlat.Normalized : _restBodyForward;

        float bodyYaw = BodyYaw();
        float lookYaw = MathF.Atan2(lookFlat.x, lookFlat.z);
        float relativeYaw = System.Math.Clamp(WrapPi(lookYaw - bodyYaw), -MaxHeadYaw, MaxHeadYaw);
        float yawCorrection = WrapPi(bodyYaw + relativeYaw - lookYaw);
        floatQ constrainedLook = floatQ.AxisAngleRad(float3.Up, yawCorrection) * lookRotation;
        floatQ aim = FabrikSolver.ViewRotationDelta(_restBodyForward, constrainedLook);
        WriteGlobalRotation(head, floatQ.Slerp(head.GlobalRotation, aim * restRot, rotationWeight).Normalized);
    }

    private void ApplySwing(Slot bone, float3 solvedDir)
    {
        if (bone == null || solvedDir.LengthSquared < 1e-8f)
            return;
        if (!_restDir.TryGetValue(bone, out var restDir) || !_restRot.TryGetValue(bone, out var restRot))
            return;

        var swing = FabrikSolver.FromToRotation(restDir, solvedDir);
        WriteGlobalRotation(bone, swing * restRot);
    }

    // body up stays perpendicular to a horizontal spine, gives its twist a stable axis
    private void ApplySpineSwing(Slot bone, float3 restDir, float3 solvedDir, float3 bodyUp)
    {
        if (bone == null || solvedDir.LengthSquared < 1e-8f || !_restRot.TryGetValue(bone, out var restRot))
            return;

        floatQ swing = FabrikSolver.FromToRotation(restDir, solvedDir, _restBodyUp);
        floatQ swung = swing * restRot;
        float3 axis = solvedDir.Normalized;
        float3 transported = swing * _restBodyUp;
        float3 current = transported - axis * float3.Dot(transported, axis);
        float3 goal = bodyUp - axis * float3.Dot(bodyUp, axis);
        if (current.LengthSquared > 0.05f && goal.LengthSquared > 0.05f)
        {
            current = current.Normalized;
            goal = goal.Normalized;
            float angle = MathF.Atan2(float3.Dot(float3.Cross(current, goal), axis), float3.Dot(current, goal));
            swung = floatQ.AxisAngleRad(axis, angle) * swung;
        }
        WriteGlobalRotation(bone, swung);
    }
    // no transform listener notify when the rotation hasn't changed
    private static void WriteGlobalRotation(Slot bone, in floatQ rotation)
    {
        if (bone == null || bone.IsDestroyed)
            return;

        var parent = bone.Parent;
        var local = parent != null ? parent.GlobalRotationToLocal(rotation) : rotation;
        float dot = floatQ.Dot(local, bone.LocalRotation.Value);
        if (1f - (dot < 0 ? -dot : dot) > 1e-9f)
            bone.LocalRotation.SetValueSilently(local, change: true);
    }

    // only the common body root gets a global position write
    private static void WriteGlobalPosition(Slot bone, in float3 position)
    {
        if (bone == null || bone.IsDestroyed)
            return;

        var parent = bone.Parent;
        var local = parent != null ? parent.GlobalPointToLocal(position) : position;
        if ((bone.LocalPosition.Value - local).LengthSquared > 1e-12f)
            bone.LocalPosition.SetValueSilently(local, change: true);
    }

    public bool TryGetLimbReach(QuadLimbId id, out float3 root, out float reach)
    {
        ref var limb = ref _limbs[(int)id];
        root = float3.Zero;
        reach = 0f;
        if (!limb.RestValid || limb.Bones == null || limb.Bones.Length == 0)
            return false;
        var rootBone = limb.Bones[0];
        if (rootBone == null || rootBone.IsDestroyed)
            return false;
        root = rootBone.GlobalPosition;
        reach = limb.RestLength * MathF.Max(MaxStretch, 1f);
        return reach > 1e-5f;
    }

    private static float WrapPi(float angle)
    {
        while (angle > MathF.PI) angle -= MathF.PI * 2f;
        while (angle < -MathF.PI) angle += MathF.PI * 2f;
        return angle;
    }

    internal bool TryGetLimbInfo(QuadLimbId id, out int boneCount, out float length, out float bendDegrees)
    {
        ref var limb = ref _limbs[(int)id];
        boneCount = limb.Bones?.Length ?? 0;
        length = limb.RestLength;
        bendDegrees = limb.MaxBendRadians * (180f / MathF.PI);
        return limb.RestValid;
    }

    // rest paw offset from the limb root, Bones[0] or the scapula on a front limb with one, world-oriented as
    // captured
    // this frame
    // zero when the limb has no valid rest
    public float3 RestPawOffset(QuadLimbId id)
    {
        ref var limb = ref _limbs[(int)id];
        if (!limb.RestValid || limb.RestOffsets == null || limb.RestOffsets.Length == 0)
            return float3.Zero;
        return limb.RestOffsets[^1];
    }

    // allocates, diagnostic paths only
    public string DescribeLimbConstraints(QuadLimbId id)
    {
        ref var limb = ref _limbs[(int)id];
        var sb = new System.Text.StringBuilder(256);
        sb.Append(QuadLimb.Name(id));
        if (!limb.RestValid || limb.Bones == null || limb.Bones.Length == 0)
        {
            sb.Append(" rest=INVALID bones=").Append(limb.Bones?.Length ?? 0);
            return sb.ToString();
        }

        const float Deg = 180f / MathF.PI;
        sb.Append(" bones=").Append(limb.Bones.Length);
        sb.Append(" chain=").Append(limb.Joints.Length).Append('@').Append(limb.ChainStart);
        sb.Append(" scapula=").Append(limb.ChainStart > 0 ? "clamped" : "none");
        if (limb.ChainStart > 0)
            sb.Append('(').Append((limb.LastScapulaSwing * Deg).ToString("F1")).Append("deg)");
        sb.Append(" len=").Append(limb.TotalLength.ToString("F3"));
        sb.Append(" chainLen=").Append(limb.ChainLength.ToString("F3"));
        sb.Append(" clearance=").Append(PawGroundClearance[(int)id].ToString("F3"));
        sb.Append(" soleOffset=").Append(SoleOffset.ToString("F3"));
        sb.Append(" normal=").Append(limb.RestPlaneNormal.ToString());

        sb.Append(" hinges=[");
        for (int j = 0; j < limb.Hinges.Length; j++)
        {
            ref var h = ref limb.Hinges[j];
            if (j > 0)
                sb.Append(' ');
            sb.Append(j).Append(':');
            if (!h.Active)
            {
                sb.Append("free");
                continue;
            }
            sb.Append("rest=").Append((h.Rest * Deg).ToString("F0"));
            sb.Append(" range=[").Append((h.Min * Deg).ToString("F0")).Append(',')
              .Append((h.Max * Deg).ToString("F0")).Append(']');
            sb.Append(" fold=").Append(h.FlexSign > 0f ? '+' : '-');
        }
        sb.Append(']');

        ref var st = ref limb.LastStats;
        sb.Append(" last(foldSeed=").Append((limb.LastFoldSeed * Deg).ToString("F1")).Append("deg");
        sb.Append(" iters=").Append(st.Iterations);
        sb.Append(" best=").Append(st.BestIteration);
        sb.Append(" err=").Append(st.EndError == float.MaxValue ? "n/a" : st.EndError.ToString("F4"));
        sb.Append(" rendered=").Append(limb.LastRenderedError.ToString("F4"));
        sb.Append(" radial=").Append(limb.LastRadialShortfall.ToString("F4"));
        sb.Append(st.Converged ? " converged" : st.Stalled ? " STALLED" : " ran-out");
        if (st.EndPinned)
            sb.Append(" end-pinned");
        if (st.Nudges > 0)
            sb.Append(" nudges=").Append(st.Nudges);
        if (limb.LastReachClamped)
            sb.Append(" REACH-CLAMPED");
        sb.Append(')');
        return sb.ToString();
    }
}
