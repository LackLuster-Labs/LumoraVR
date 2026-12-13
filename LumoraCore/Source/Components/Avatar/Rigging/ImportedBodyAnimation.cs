// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Assets.Interop.Unity;
using Lumora.Core.Components.Avatar.IK;
using Lumora.Core.Input;
using Lumora.Core.Math;
using Lumora.Core.Networking.Streams;
using Lumora.Script;

namespace Lumora.Core.Components.Avatar;

// pose source for AvatarIK, never a second writer fighting the solver
// rest frames persist with the avatar so a reload while posed can't turn the pose into the retargeting bind
[ComponentCategory("Users/Avatar")]
[DefaultUpdateOrder(900)]
public sealed class ImportedBodyAnimation : Component
{
    public readonly SyncRef<HumanoidRig> Rig = new();
    public readonly SyncRefList<ImportedAvatarAnimator> Sources = new();
    public readonly SyncFieldList<floatQ> RestRotations = new(), ParentRotations = new();
    public readonly SyncFieldList<int> ParentBones = new();
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float3> RestHips = new();
    public readonly Sync<floatQ> Orientation = new();
    public readonly Sync<float> HumanScale = new();
    public readonly Sync<bool> PreferImported = new();
    public readonly Sync<bool> PreserveTracking = new();
    public readonly record struct BonePose(floatQ Rotation, float Weight, float3? Position = null, float PositionWeight = 0);
    public readonly Dictionary<BodyNode, BonePose> Pose = new();
    private readonly Dictionary<ImportedAvatarAnimator, UnityHumanoidPose> _decoders = new();
    private readonly floatQ[] _desired = new floatQ[55];
    private static readonly BodyNode[] Nodes = BuildNodes();

    public override void OnInit()
    {
        base.OnInit(); PreferImported.Value = true; PreserveTracking.Value = true;
        Orientation.Value = floatQ.Identity; HumanScale.Value = 1;
    }

    private static BodyNode[] BuildNodes()
    {
        var meta = new UnityModelMeta();
        for (int i = 0; i < 55; i++) meta.HumanBones[UnityHumanoidPose.BoneName(i)] = i.ToString();
        var result = new BodyNode[55]; Array.Fill(result, BodyNode.NONE);
        foreach (var (node, index) in meta.HumanoidMap()) result[int.Parse(index)] = node;
        return result;
    }

    // humanRest = the models humanoid set-up pose, local turns by bone name. a clips T-pose lands on it, take it off
    // the scene instead and an avatar resting in an A-pose plays every clip with its arms down by that angle -xlinka
    public void Capture(HumanoidRig rig, IReadOnlyDictionary<string, floatQ>? humanRest = null)
    {
        Rig.Target = rig;
        RestRotations.Clear(); ParentRotations.Clear(); ParentBones.Clear();
        var root = Slot;
        for (int i = 0; i < 55; i++)
        {
            var bone = rig.TryGetBone(Nodes[i]);
            RestRotations.Add(bone == null ? floatQ.Identity : RestOf(root, bone, humanRest));
            ParentRotations.Add(bone?.Parent == null ? floatQ.Identity : RestOf(root, bone.Parent, humanRest));
            int parent = -1;
            for (var ancestor = bone?.Parent; ancestor != null && ancestor != root; ancestor = ancestor.Parent)
            {
                var node = rig.GetBoneType(ancestor);
                if (node != BodyNode.NONE && Array.IndexOf(Nodes, node) is int found && found >= 0) { parent = found; break; }
            }
            ParentBones.Add(parent);
        }
        var hips = rig.TryGetBone(BodyNode.Hips); var head = rig.TryGetBone(BodyNode.Head);
        var left = rig.TryGetBone(BodyNode.LeftUpperLeg); var right = rig.TryGetBone(BodyNode.RightUpperLeg);
        if (hips == null || head == null || left == null || right == null) return;
        RestHips.Value = root.GlobalPointToLocal(hips.GlobalPosition);
        var x = root.GlobalDirectionToLocal(left.GlobalPosition - right.GlobalPosition).Normalized;
        var y = root.GlobalDirectionToLocal(head.GlobalPosition - hips.GlobalPosition).Normalized;
        var z = float3.Cross(x, y).Normalized; x = float3.Cross(y, z).Normalized;
        Orientation.Value = UnityHumanoidPose.Basis(x, y, z);
        HumanScale.Value = MathF.Max(MathF.Abs(RestHips.Value.y), 1e-4f);
        var ik = root.GetComponent<AvatarIK>();
        if (ik != null) ik.BodyAnimation.Target = this;
    }

    private static floatQ RestOf(Slot root, Slot bone, IReadOnlyDictionary<string, floatQ>? humanRest)
    {
        if (humanRest == null || humanRest.Count == 0)
            return root.GlobalRotationToLocal(bone.GlobalRotation);
        var turn = floatQ.Identity;
        var at = bone;
        while (at != null && !ReferenceEquals(at, root))
        {
            var local = humanRest.TryGetValue(at.SlotName.Value ?? string.Empty, out var rest) ? rest : at.LocalRotation.Value;
            turn = local * turn;
            at = at.Parent;
        }
        return at == null ? root.GlobalRotationToLocal(bone.GlobalRotation) : turn.Normalized;
    }

    public bool IsAvailable => Enabled.Value && Slot.IsActive && PreferImported.Value && Pose.Count > 0;
    public bool KeepsTracking => PreserveTracking.Value && !_handedOver;
    private bool _handedOver;

    // the parts a state handed to the animation. anything else stays on tracking over the pose -xlinka
    public bool HeadAnimated { get; private set; }
    public bool LeftHandAnimated { get; private set; }
    public bool RightHandAnimated { get; private set; }
    public bool HipAnimated { get; private set; }
    public bool LeftFootAnimated { get; private set; }
    public bool RightFootAnimated { get; private set; }
    // a state holds the view on the animated head, the parts on the animation stand where the clip puts them
    public bool PoseHeld { get; private set; }
    // the avatar's own sitting layer poses the seated body, in place of the seat's own pose
    public bool SitPosed { get; private set; }
    public bool ReplacesFeet => IsAvailable && Full(BodyNode.LeftUpperLeg) && Full(BodyNode.LeftLowerLeg)
        && Full(BodyNode.RightUpperLeg) && Full(BodyNode.RightLowerLeg);
    private bool Full(BodyNode node) => Pose.TryGetValue(node, out var pose) && pose.Weight >= .999f;

    internal bool HasLeftLegPose => Pose.ContainsKey(BodyNode.LeftUpperLeg) || Pose.ContainsKey(BodyNode.LeftLowerLeg)
        || Pose.ContainsKey(BodyNode.LeftFoot) || Pose.ContainsKey(BodyNode.LeftToes);
    internal bool HasRightLegPose => Pose.ContainsKey(BodyNode.RightUpperLeg) || Pose.ContainsKey(BodyNode.RightLowerLeg)
        || Pose.ContainsKey(BodyNode.RightFoot) || Pose.ContainsKey(BodyNode.RightToes);

    public override void OnUpdate(float delta) => Sample();

    private static readonly floatQ[] ReferenceInverse = BuildReferenceInverse();
    private static floatQ[] BuildReferenceInverse()
    {
        var result = new floatQ[55];
        for (int i = 0; i < 55; i++) result[i] = UnityHumanoidPose.ReferenceGlobal[i].Inverse;
        return result;
    }

    // saved frames and rig bones as plain arrays, rebuilt when anything here changes
    private readonly floatQ[] _rest = new floatQ[55], _parentRest = new floatQ[55];
    private readonly int[] _parents = new int[55];
    private readonly Slot?[] _bones = new Slot?[55];
    private bool _cached;

    public override void OnChanges() { base.OnChanges(); _cached = false; }

    private void Cache(HumanoidRig rig)
    {
        if (_cached)
            return;
        for (int i = 0; i < 55; i++)
        {
            _rest[i] = RestRotations[i];
            _parentRest[i] = ParentRotations[i];
            _parents[i] = ParentBones[i];
            _bones[i] = rig.TryGetBone(Nodes[i]);
        }
        _cached = true;
    }
    public void Sample()
    {
        Pose.Clear();
        HeadAnimated = LeftHandAnimated = RightHandAnimated = HipAnimated = LeftFootAnimated = RightFootAnimated = false;
        _handedOver = PoseHeld = SitPosed = false;
        var rig = Rig.Target;
        if (!Enabled.Value || !Slot.IsActive || !PreferImported.Value || rig == null || rig.IsDestroyed
            || RestRotations.Count != 55 || ParentRotations.Count != 55 || ParentBones.Count != 55) return;
        var wearer = KeptLocal() ? Slot.ActiveUserRoot?.ActiveUser : null;
        bool mine = wearer != null && ReferenceEquals(wearer, World?.LocalUser);
        if (wearer != null && !mine && ReadSent(wearer))
            return;
        Decode(rig);
        if (mine)
            Send(wearer!);
    }

    private void Decode(HumanoidRig rig)
    {
        var orientation = Orientation.Value;
        var orientationInverse = orientation.Inverse;
        foreach (var source in Sources)
        {
            if (source == null || source.IsDestroyed || !source.Enabled.Value || !source.Slot.IsActive
                || source.Runtime is not { } runtime || runtime.Graph.MuscleBindings.Length == 0) continue;
            if (!_decoders.TryGetValue(source, out var decoder)) _decoders[source] = decoder = new UnityHumanoidPose();
            decoder.Sample(runtime);
            if (!decoder.HasPose) continue;
            PoseHeld |= source.HoldsPose;
            SitPosed |= runtime.PosesSeatedLegs;
            HeadAnimated |= source.TrackingMode(0) == 2;
            LeftHandAnimated |= source.TrackingMode(1) == 2;
            RightHandAnimated |= source.TrackingMode(2) == 2;
            HipAnimated |= source.TrackingMode(3) == 2;
            LeftFootAnimated |= source.TrackingMode(4) == 2;
            RightFootAnimated |= source.TrackingMode(5) == 2;
            Cache(rig);
            for (int i = 0; i < 55; i++)
                _desired[i] = (orientation * decoder.GlobalRotations[i] * ReferenceInverse[i] * orientationInverse * _rest[i]).Normalized;
            for (int i = 0; i < 55; i++)
            {
                float weight = System.Math.Clamp(decoder.Weights[i], 0f, 1f);
                var bone = _bones[i];
                if (weight <= 0 || bone == null || bone.IsDestroyed) continue;
                int parent = _parents[i];
                var parentRotation = parent < 0 || parent >= 55 ? _parentRest[i]
                    : _desired[parent] * _rest[parent].Inverse * _parentRest[i];
                var rotation = (parentRotation.Inverse * _desired[i]).Normalized;
                float3? position = null;
                if (i == 0 && decoder.PositionWeight > 0)
                {
                    var local = RestHips.Value + orientation * (decoder.HipsPosition - new float3(0, 1, 0)) * HumanScale.Value;
                    var world = Slot.LocalPointToGlobal(local);
                    position = bone.Parent == null ? world : bone.Parent.GlobalPointToLocal(world);
                }
                if (Pose.TryGetValue(Nodes[i], out var before))
                {
                    float total = before.Weight * (1 - weight) + weight;
                    rotation = floatQ.Slerp(before.Rotation, rotation, weight / total);
                    weight = total;
                }
                Pose[Nodes[i]] = new(rotation, weight, position, decoder.PositionWeight);
            }
        }
        // An empty sitting layer must leave the seat's pelvis and foot targets alone.
        SitPosed &= HasLeftLegPose && HasRightLegPose;
        _handedOver = HeadAnimated && LeftHandAnimated && RightHandAnimated && HipAnimated
            && LeftFootAnimated && RightFootAnimated && ReplacesFeet;
    }

    // replicate the wearers resolved animation pose because IsLocal layers differ on remote peers - xlinka
    private const string RotationsName = "Body.Rotations", WeightsName = "Body.Weights", HipsName = "Body.Hips", PartsName = "Body.Parts";
    private const uint StreamPeriod = 2;
    private FloatQArrayValueStream? _sentRotations;
    private FloatArrayValueStream? _sentWeights;
    private Float3ValueStream? _sentHips;
    private UShortValueStream? _sentParts;
    private User? _streamUser;

    private bool KeptLocal()
    {
        foreach (var source in Sources)
            if (source is { IsDestroyed: false, Runtime: { } runtime } && runtime.Graph.BodyKeptLocal)
                return true;
        return false;
    }

    private bool OpenStreams(User user, bool own)
    {
        if (ReferenceEquals(user, _streamUser) && _sentRotations is { IsRemoved: false } && _sentWeights is { IsRemoved: false }
            && _sentHips is { IsRemoved: false } && _sentParts is { IsRemoved: false })
            return true;
        _streamUser = user;
        int count = FullBodyIKSolver.DrivenNodes.Length;
        string group = Lumora.Core.Networking.Session.StreamInterest.PoseGroup;
        if (own)
        {
            _sentRotations = user.GetStreamOrAdd<FloatQArrayValueStream>(RotationsName, s =>
            {
                s.Count = count;
                s.Encoding = ValueEncoding.Quantized;
                s.FullFrameBits = 12;
                s.FullFrameMin = new floatQ(-1f, -1f, -1f, -1f);
                s.FullFrameMax = new floatQ(1f, 1f, 1f, 1f);
                s.SetInterpolation();
                s.SetUpdatePeriod(StreamPeriod, 0);
                s.Group = group;
            });
            _sentWeights = user.GetStreamOrAdd<FloatArrayValueStream>(WeightsName, s =>
            {
                s.Count = count + 1;
                s.Encoding = ValueEncoding.Bytes;
                s.FullFrameMin = 0f;
                s.FullFrameMax = 1f;
                s.SetInterpolation();
                s.SetUpdatePeriod(StreamPeriod, 0);
                s.Group = group;
            });
            _sentHips = user.GetStreamOrAdd<Float3ValueStream>(HipsName, s =>
            {
                s.SetInterpolation();
                s.SetUpdatePeriod(StreamPeriod, 0);
                s.Group = group;
            });
            _sentParts = user.GetStreamOrAdd<UShortValueStream>(PartsName, s =>
            {
                s.SetUpdatePeriod(StreamPeriod, 0);
                s.Group = group;
            });
        }
        else
        {
            _sentRotations = user.GetStream<FloatQArrayValueStream>(s => s.Name == RotationsName);
            _sentWeights = user.GetStream<FloatArrayValueStream>(s => s.Name == WeightsName);
            _sentHips = user.GetStream<Float3ValueStream>(s => s.Name == HipsName);
            _sentParts = user.GetStream<UShortValueStream>(s => s.Name == PartsName);
        }
        return _sentRotations != null && _sentWeights != null && _sentHips != null && _sentParts != null;
    }

    private void Send(User user)
    {
        if (!OpenStreams(user, own: true))
            return;
        var nodes = FullBodyIKSolver.DrivenNodes;
        if (_sentRotations!.Count != nodes.Length || _sentWeights!.Count != nodes.Length + 1)
            return;
        for (int i = 0; i < nodes.Length; i++)
        {
            bool posed = Pose.TryGetValue(nodes[i], out var pose);
            _sentRotations[i] = posed ? pose.Rotation : floatQ.Identity;
            _sentWeights[i] = posed ? System.Math.Clamp(pose.Weight, 0f, 1f) : 0f;
        }
        bool placed = Pose.TryGetValue(BodyNode.Hips, out var hips) && hips.Position.HasValue;
        _sentWeights[nodes.Length] = placed ? System.Math.Clamp(hips.PositionWeight, 0f, 1f) : 0f;
        _sentHips!.Value = placed ? hips.Position!.Value : float3.Zero;
        int parts = (HeadAnimated ? 1 : 0) | (LeftHandAnimated ? 2 : 0) | (RightHandAnimated ? 4 : 0) | (HipAnimated ? 8 : 0)
            | (LeftFootAnimated ? 16 : 0) | (RightFootAnimated ? 32 : 0) | (_handedOver ? 64 : 0) | (PoseHeld ? 128 : 0)
            | (SitPosed ? 256 : 0);
        _sentParts!.Value = (ushort)parts;
    }

    // false until the wearers pose has come in, this machines own stand-in shows meanwhile
    private bool ReadSent(User user)
    {
        if (!OpenStreams(user, own: false) || !_sentRotations!.HasValidData || !_sentWeights!.HasValidData || !_sentParts!.HasValidData)
            return false;
        var nodes = FullBodyIKSolver.DrivenNodes;
        if (_sentRotations.Count != nodes.Length || _sentWeights.Count != nodes.Length + 1)
            return false;
        int parts = _sentParts.Value;
        HeadAnimated = (parts & 1) != 0;
        LeftHandAnimated = (parts & 2) != 0;
        RightHandAnimated = (parts & 4) != 0;
        HipAnimated = (parts & 8) != 0;
        LeftFootAnimated = (parts & 16) != 0;
        RightFootAnimated = (parts & 32) != 0;
        _handedOver = (parts & 64) != 0;
        PoseHeld = (parts & 128) != 0;
        SitPosed = (parts & 256) != 0;
        float placed = _sentWeights[nodes.Length];
        for (int i = 0; i < nodes.Length; i++)
        {
            float weight = _sentWeights[i];
            if (weight <= 1e-3f)
                continue;
            float3? position = nodes[i] == BodyNode.Hips && placed > 1e-3f && _sentHips!.HasValidData ? _sentHips.Value : null;
            Pose[nodes[i]] = new(_sentRotations[i].Normalized, weight, position, position.HasValue ? placed : 0f);
        }
        return true;
    }
}
