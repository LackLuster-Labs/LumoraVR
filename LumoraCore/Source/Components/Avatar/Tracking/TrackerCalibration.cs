// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Lumora.Core.Assets;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.Import;
using Lumora.Core.Components.UI;
using Lumora.Core.Input;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using LumoraMeshes = Lumora.Core.Components.Meshes;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components.Avatar;

[ComponentCategory("Users/Avatar")]
public sealed class TrackerCalibration : Component
{
    [NonPersistent]
    public readonly Sync<bool> Active = new();

    public struct PairResult
    {
        public string PublicID;
        public string Label;
        public BodyNode Node;
        public float Distance;
        public bool Mapped;
        public string Reason;
    }

    public IReadOnlyList<PairResult> LastResults => _lastResults;

    public IReadOnlyList<PairResult> Preview => _preview;

    public string Message => _message;

    public const string SlotName = "TrackerCalibration";

    private const string HostSlotName = "Body Calibration";

    // this machine only, the calibration lives on a local slot under the local user
    private static string NeedsHeadset => AvatarLocale.NeedsHeadset.Resolve();
    private static string NeedsTracker => AvatarLocale.NeedsTracker.Resolve();
    private static string NeedsHumanoid => AvatarLocale.NeedsHumanoid.Resolve();

    private static string Instructions => AvatarLocale.Instructions.Resolve();
    private static string NothingLinedUp => AvatarLocale.NothingLinedUp.Resolve();

    private const float PressPoint = 0.7f;
    private const float ReleasePoint = 0.3f;

    // metres at tracking scale 1. a puck on a shin or belt sits well inside this even on off proportions
    // a puck a metre from everything got left on a desk
    private const float MaxPairDistance = TrackerBody.Reach;

    // pairs this close in distance go to the runtimes suggested role
    // small enough that it never overrides where the user put the puck
    private const float RoleTieBreak = 0.01f;

    // a puck about as near a real joint as a stand-in goes to the joint, losing an elbow costs more than a wrist
    private const float StandInBias = 0.05f;

    // a lone puck on the belly goes to the hips unless it sits well up the chest. hips left untracked cost the whole
    // body, a chest left untracked only the twist. a puck the runtime calls a chest pays nothing - xlinka
    private const float ChestBias = 0.06f;

    private const float HandReach = 0.08f;

    private const float JointRadius = 0.045f;
    private const float TrackerRadius = 0.016f;
    private const float ControllerRadius = 0.012f;
    private const float SettleSeconds = 0.2f;

    private const float MessageAhead = 0.6f;
    private const float MessageBelowEyes = 0.3f;
    private const float MessageSize = 0.025f;

    private const float ResultSeconds = 0.5f;
    private const float RetrySeconds = 3f;
    private const float SecondBuzzDelay = 0.15f;

    private static readonly colorHDR LeftFill = new(0.2f, 0.7f, 1f);
    private static readonly colorHDR RightFill = new(1f, 0.3f, 0.3f);
    private static readonly colorHDR CentreFill = new(0.7f, 0.4f, 1f);
    private static readonly colorHDR TrackerIdleFill = new(1f, 1f, 1f, 1f);
    private static readonly colorHDR TrackerLostFill = new(0.45f, 0.45f, 0.45f, 0.8f);

    private struct BoneState
    {
        public Slot Bone;
        public float3 LocalPosition;
        public floatQ LocalRotation;
    }

    private sealed class Ball
    {
        public Slot Slot = null!;
        public UnlitOverlayMaterial Material = null!;
        public colorHDR Shown;
        public float Radius;
    }

    // stand ins give wrist trackers a calibration position, they have no handle and drive nothing
    private sealed class JointBall
    {
        public BodyNode Node;
        public Slot Bone = null!;
        public Ball? Ball;
        public bool Valid;
        public float3 Position;
        public bool Claimed;
        public bool StandIn;
    }

    private sealed class HandGuide
    {
        public Chirality Side;
        public Slot Bone = null!;
        public Ball Guide = null!;
        public Ball Controller = null!;
        public float3 BoneOffset;
    }

    private sealed class TrackerBall
    {
        public Ball Ball = null!;
        public bool Seen;
        public bool Placed;
    }

    private struct TrackerSample
    {
        public ITracker Tracker;
        public bool Tracking;
        public float3 Position;
        public floatQ Rotation;
        public TrackerRole Role;
        public BodyNode Suggested;
        // the place picked for it by hand, NONE without one
        public BodyNode Placed;
    }

    private struct Pairing
    {
        public int Tracker;
        public int Joint;
        public float Distance;
    }

    private static readonly Comparison<Pairing> ByJoint = (a, b) => a.Joint.CompareTo(b.Joint);

    private readonly List<PairResult> _lastResults = new();
    private readonly List<PairResult> _preview = new();
    private readonly List<BoneState> _boneStates = new();
    private readonly List<JointBall> _joints = new();
    private readonly List<HandGuide> _hands = new();
    private readonly List<ITracker> _trackers = new();
    private readonly List<TrackerSample> _samples = new();
    private readonly List<Pairing> _pairs = new();
    private readonly TrackerCalibrationMatcher _matcher = new();
    private readonly Dictionary<string, (float3 Position, floatQ Rotation)> _steadySamples = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TrackerBall> _trackerBalls = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _labels = new(StringComparer.Ordinal);
    private readonly List<TrackerFit.Joint> _fitJoints = new();
    private readonly List<TrackerMapping> _written = new();
    private readonly List<string> _unused = new();
    private int _notLinedUp;
    private int _notSeen;

    private UserRoot? _userRoot;
    private AvatarEquipManager? _equip;
    private UserInputState? _inputState;
    private Slot? _avatarRoot;
    private Slot? _avatarParent;
    private HumanoidRig? _rig;
    private AvatarIK? _ik;
    private bool _ikWasEnabled;
    private bool _rootMoved;
    private float3 _rootLocalPosition;
    private floatQ _rootLocalRotation;
    private Slot? _markerRoot;
    private TextRenderer? _text;
    private World.WorldFocus _startFocus;
    private string _message = string.Empty;
    private bool _leftArmed;
    private bool _rightArmed;
    private float _closeIn;
    private float _messageFor;
    private float _secondBuzzIn;
    private int _pairSignature;
    private bool _pairKnown;
    private float _readyFor;

    private static readonly LocaleText TurnedOver = "Calibration.TurnedOver".AsLocale("Calibrating needs normal gravity");

    private static bool Turned(UserRoot? root)
        => root?.Slot?.GetComponent<CharacterController>() is { IsDestroyed: false, OnWorldUp: false };

    public static bool TrackersReady(out string reason)
    {
        var input = Engine.Current?.InputInterface;
        if (input == null || !input.IsVRActive)
        {
            reason = NeedsHeadset;
            return false;
        }
        bool switchedOff = false;
        if (input.GetDevice<ITracker>(t =>
            {
                if (!t.IsDeviceActive || t.SuggestedRole is TrackerRole.Camera or TrackerRole.Keyboard)
                    return false;
                bool off = SwitchedOff(t);
                switchedOff |= off;
                return !off;
            }) == null)
        {
            reason = switchedOff ? AvatarLocale.TrackersSwitchedOff.Resolve() : NoTrackerReason();
            return false;
        }
        reason = string.Empty;
        return true;
    }

    private static bool SwitchedOff(ITracker tracker)
        => TrackerMappingStore.TryGetKnown(tracker.UniqueID, out var known) && known.SwitchedOff;

    // why none showed up when the runtime can say: pucks it knows with no role, or no tracker roles at all
    private static string NoTrackerReason()
    {
        TrackerSupply.Refresh?.Invoke();
        if (TrackerSupply.Offered == false)
            return AvatarLocale.TrackersNotShared.Resolve();
        if (TrackerSupply.WithoutRole > 0)
            return AvatarLocale.TrackersWithoutRole(TrackerSupply.WithoutRole).Resolve();
        return NeedsTracker;
    }

    // a calibration this machine stored, for any tracker, whether its puck is on now or not
    public static bool HasStored()
    {
        var stored = new List<TrackerMapping>();
        TrackerMappingStore.GetAll(stored);
        return stored.Count > 0;
    }

    // clears every stored tracker fit. a fit is stored per tracker and worked out again for each avatar, so this
    // resets all of them. names and switches stay
    // cancels a running calibration first because that holds the body in a pose. call on the worlds
    // thread when there is a world - xlinka
    public static int ResetStored(World? world)
    {
        if (world != null && !world.IsDisposed)
            FindActive(world)?.Cancel();
        var stored = new List<TrackerMapping>();
        TrackerMappingStore.GetKnown(stored);
        int removed = 0;
        foreach (var mapping in stored)
        {
            if (!mapping.IsValid && !mapping.HasFit)
                continue;
            removed++;
            TrackerMappingStore.Remove(mapping.UniqueID);
            if (string.IsNullOrEmpty(mapping.CustomName) && !mapping.SwitchedOff)
                continue;
            var bare = TrackerMapping.Unplaced(mapping.UniqueID);
            bare.CustomName = mapping.CustomName;
            bare.SwitchedOff = mapping.SwitchedOff;
            bare.Model = mapping.Model;
            TrackerMappingStore.Set(bare);
        }
        LumoraLogger.Log($"TrackerCalibration: reset, {removed} stored tracker fit(s) forgotten");
        return removed;
    }

    public static TrackerCalibration? FindActive(World world)
    {
        var calibration = Find(world);
        return calibration != null && calibration.Active.Value ? calibration : null;
    }

    private static TrackerCalibration? Find(World? world)
    {
        var root = world?.LocalUser?.Root;
        if (root == null || root.IsDestroyed || root.Slot == null || root.Slot.IsDestroyed)
            return null;
        var calibration = root.Slot.FindChild(HostSlotName)?.GetComponent<TrackerCalibration>();
        return calibration is { IsDestroyed: false } ? calibration : null;
    }

    // local non-persistent slot under the local users root, never replicates or saves. reason is for the calling UI
    public static bool TryBeginForLocalUser(World world, out string reason)
    {
        if (!TrackersReady(out reason) || !TryFindAvatar(world, out var userRoot, out _, out _, out reason))
        {
            LumoraLogger.Log($"TrackerCalibration: not started: {reason}");
            return false;
        }

        var existing = Find(world);
        if (existing != null)
            return existing.TryBegin(out reason);

        var slot = userRoot.Slot.AddLocalSlot(HostSlotName);
        slot.Persistent.Value = false;
        var calibration = slot.AttachComponent<TrackerCalibration>();
        if (calibration.TryBegin(out reason))
            return true;
        slot.Destroy();
        return false;
    }

    private static bool TryFindAvatar(World? world, out UserRoot userRoot, out Slot avatar, out HumanoidRig rig, out string reason)
    {
        userRoot = null!;
        avatar = null!;
        rig = null!;
        reason = NeedsHumanoid;

        var root = world?.LocalUser?.Root;
        if (root == null || root.IsDestroyed || root.Slot == null || root.Slot.IsDestroyed)
            return false;

        var worn = root.GetRegisteredComponent<AvatarEquipManager>()?.CurrentAvatar.Target;
        if (worn == null || worn.IsDestroyed)
            return false;

        // four-legged body keeps its biped rig but solves with QuadrupedIK, nothing here switches that off and no
        // tracker socket feeds it
        var humanoid = TrackerFit.HumanoidOf(worn);
        var ik = OwnParts.Component<AvatarIK>(worn);
        if (humanoid == null || ik == null || ik.IsDestroyed || !ik.Enabled.Value
            || ik.Rig.Target is not { IsDestroyed: false } drivenRig)
            return false;
        humanoid = drivenRig;

        bool anyJoint = false;
        foreach (var node in TrackerRoles.Mappable)
        {
            if (TrackerFit.BoneOf(humanoid, node) != null)
            {
                anyJoint = true;
                break;
            }
        }
        if (!anyJoint)
            return false;

        userRoot = root;
        avatar = worn;
        rig = humanoid;
        reason = string.Empty;
        return true;
    }

    [SyncMethod]
    public void Begin()
    {
        if (!TryBegin(out var reason))
            LumoraLogger.Warn($"TrackerCalibration: refused: {reason}");
    }

    public bool TryBegin(out string reason)
    {
        if (Active.Value)
        {
            reason = AvatarLocale.AlreadyCalibrating.Resolve();
            return false;
        }
        if (!TrackersReady(out reason))
            return false;

        var world = World;
        if (world == null || world.RootSlot == null)
        {
            reason = NeedsHumanoid;
            return false;
        }
        if (!TryFindAvatar(world, out var userRoot, out var avatar, out var rig, out reason))
            return false;
        if (world.IsUserspace || world.LocalUser != userRoot.ActiveUser || Slot?.ActiveUserRoot != userRoot)
        {
            reason = NeedsHumanoid;
            return false;
        }
        if (userRoot.Slot.GetComponent<UserInputState>()?.IsMovementSuppressedBy<Seat>() == true
            || userRoot.Slot.Parent?.GetComponent<Seat>() != null)
        {
            reason = AvatarLocale.StandUp.Resolve();
            return false;
        }
        // pose, markers and mapping all use world up, a turned root measures wrong
        if (Turned(userRoot))
        {
            reason = TurnedOver.Resolve();
            return false;
        }

        _userRoot = userRoot;
        _equip = userRoot.GetRegisteredComponent<AvatarEquipManager>();
        _avatarRoot = avatar;
        _rig = rig;
        _ik = OwnParts.Component<AvatarIK>(avatar);
        _lastResults.Clear();
        _preview.Clear();
        _closeIn = 0f;
        _messageFor = 0f;
        _secondBuzzIn = 0f;
        _startFocus = world.Focus;

        // both hands must release the opening click before either can confirm - xlinka
        var input = Engine.Current?.InputInterface;
        float left = input != null ? TriggerOf(input.LeftController) : 0f;
        float right = input != null ? TriggerOf(input.RightController) : 0f;
        _leftArmed = left <= ReleasePoint;
        _rightArmed = right <= ReleasePoint;
        _pairKnown = false;
        _readyFor = 0f;
        _steadySamples.Clear();

        Active.Value = true;
        try
        {
            userRoot.GetRegisteredComponent<BodyPoser>(static poser => poser.Active.Value)?.End();
            LockAvatar(userRoot);
            BuildMarkers(world, userRoot);
            HoldInput(true);
            if (_equip != null)
                _equip.OnAvatarChanged += OnAvatarChanged;
            SetMessage(Instructions);
        }
        catch
        {
            Finish();
            throw;
        }
        LumoraLogger.Debug($"TrackerCalibration: started with {_joints.Count} joint(s)");
        return true;
    }

    [SyncMethod]
    public void Cancel()
    {
        if (!Active.Value)
            return;
        Finish();
        LumoraLogger.Debug("TrackerCalibration: cancelled, avatar restored");
    }

    // same as the two-trigger click, for a panel button or no controllers
    [SyncMethod]
    public void Confirm()
    {
        if (!Active.Value || _closeIn > 0f)
            return;

        var input = Engine.Current?.InputInterface;
        if (input == null)
        {
            Finish();
            return;
        }
        if (input.HeadDevice is not { IsTracked: true })
        {
            _readyFor = 0f;
            ShowFor(AvatarLocale.TrackingLost.Resolve(), RetrySeconds);
            return;
        }

        float scale = RootScale();
        Sample(input);
        PairUp(scale);
        UpdateReadiness(0f, scale);
        _lastResults.Clear();

        float3 origin = float3.Zero;
        floatQ turn = floatQ.Identity;
        var userSlot = _userRoot?.Slot;
        bool measured = userSlot != null && !userSlot.IsDestroyed && _rig != null && _avatarRoot != null
            && TrackerFit.Measure(userSlot, _rig, _avatarRoot, _fitJoints, out origin, out turn);
        if (MappedPairs() == 0 || !measured)
        {
            ReportUnpaired(scale, disable: false);
            Buzz(input, 0.5f, 0.06f);
            _secondBuzzIn = SecondBuzzDelay;
            ShowFor(NothingLinedUp, RetrySeconds);
            LumoraLogger.Debug($"TrackerCalibration: nothing lined up ({_samples.Count} tracker(s), measured {measured})");
            return;
        }
        if (_readyFor < SettleSeconds)
        {
            ShowFor(AvatarLocale.HoldStill.Resolve(), RetrySeconds);
            return;
        }

        _pairs.Sort(ByJoint);
        Lean(userSlot!, input, origin, turn, out var personOrigin, out var personTurn);
        _written.Clear();
        var names = new List<string>(_pairs.Count);
        for (int i = 0; i < _pairs.Count; i++)
        {
            var pair = _pairs[i];
            var node = _joints[pair.Joint].Node;
            if (_joints[pair.Joint].StandIn || !TryFitJoint(node, out var joint))
                continue;
            WriteMapping(_samples[pair.Tracker], joint, userSlot!, personOrigin, personTurn, pair.Distance);
            names.Add(NodeLabel(node));
        }
        ReportUnpaired(scale, disable: true);
        ReleaseClaimedJoints();
        TrackerBody.Note(_fitJoints);
        _userRoot?.Slot?.GetComponent<TrackerSlotManager>()?.NoteCalibrated(_avatarRoot!, _written);
        TakeHeightFromStance(input);

        Buzz(input, 1f, 0.25f);
        SetMessage(ResultText(names));
        _messageFor = 0f;
        _closeIn = ResultSeconds;
        LumoraLogger.Debug($"TrackerCalibration: mapped {_written.Count} of {_samples.Count} tracker(s)");
    }

    // fit lean from controller hands rather than pucks whose strap placement is asymmetric - xlinka
    private void Lean(Slot userSlot, InputInterface input, float3 origin, floatQ turn, out float3 personOrigin, out floatQ personTurn)
    {
        var pairs = new List<(float3, float3, float3, float3)>(4);
        var leftSlot = _userRoot?.LeftHandSlot;
        var rightSlot = _userRoot?.RightHandSlot;
        var leftBone = _rig?.TryGetBone(BodyNode.LeftHand);
        var rightBone = _rig?.TryGetBone(BodyNode.RightHand);
        if (leftSlot is { IsDestroyed: false } && rightSlot is { IsDestroyed: false }
            && leftBone is { IsDestroyed: false } && rightBone is { IsDestroyed: false }
            && input.LeftController is { IsTracked: true } && input.RightController is { IsTracked: true })
        {
            var leftGuide = _hands.Find(static hand => hand.Side == Chirality.Left);
            var rightGuide = _hands.Find(static hand => hand.Side == Chirality.Right);
            var leftTarget = leftGuide != null ? leftBone.LocalPointToGlobal(leftGuide.BoneOffset) : leftBone.GlobalPosition;
            var rightTarget = rightGuide != null ? rightBone.LocalPointToGlobal(rightGuide.BoneOffset) : rightBone.GlobalPosition;
            pairs.Add((userSlot.GlobalPointToLocal(leftSlot.GlobalPosition), userSlot.GlobalPointToLocal(rightSlot.GlobalPosition),
                userSlot.GlobalPointToLocal(leftTarget), userSlot.GlobalPointToLocal(rightTarget)));
        }
        TrackerFit.Lean(pairs, origin, turn, out personOrigin, out personTurn);
    }

    // keep the elbow facing perpendicular to the arm or flexion can flip the bend plane - xlinka
    private float3 ElbowFacing(BodyNode node, Slot userSlot, float3 trackerPosition, floatQ turn)
    {
        float3 behind = TrackerFit.Facing(node);
        var hand = node == BodyNode.LeftLowerArm ? _userRoot?.LeftHandSlot : _userRoot?.RightHandSlot;
        if (hand == null || hand.IsDestroyed)
            return behind;
        float3 arm = turn.Inverse * (userSlot.GlobalPointToLocal(hand.GlobalPosition) - userSlot.GlobalPointToLocal(trackerPosition));
        if (arm.LengthSquared < 1e-4f)
            return behind;
        arm = arm.Normalized;
        float3 square = behind - arm * float3.Dot(behind, arm);
        return square.LengthSquared > 0.1f ? square.Normalized : behind;
    }

    private int PairOn(BodyNode node)
    {
        for (int i = 0; i < _pairs.Count; i++)
        {
            var joint = _joints[_pairs[i].Joint];
            if (!joint.StandIn && joint.Node == node)
                return i;
        }
        return -1;
    }

    private int MappedPairs()
    {
        int count = 0;
        for (int i = 0; i < _pairs.Count; i++)
        {
            if (!_joints[_pairs[i].Joint].StandIn)
                count++;
        }
        return count;
    }

    private bool TryFitJoint(BodyNode node, out TrackerFit.Joint joint)
    {
        for (int i = 0; i < _fitJoints.Count; i++)
        {
            if (_fitJoints[i].Node == node)
            {
                joint = _fitJoints[i];
                return true;
            }
        }
        joint = default;
        return false;
    }

    private string ResultText(List<string> names)
    {
        var lines = new List<string>(5) { AvatarLocale.JointsSet(string.Join(", ", names)).Resolve() };
        if (_unused.Count > 0)
            lines.Add(AvatarLocale.NotUsed(string.Join(", ", _unused)).Resolve());
        if (_notLinedUp > 0)
            lines.Add(AvatarLocale.NotLinedUp(_notLinedUp).Resolve());
        if (_notSeen > 0)
            lines.Add(AvatarLocale.NotSeen(_notSeen).Resolve());
        if (OneFootOnly())
            lines.Add(AvatarLocale.OneFoot.Resolve());
        return string.Join("\n", lines);
    }

    // the legs only follow trackers as a pair, a lone foot puck would read as set and then do nothing
    private static bool OneFootOnly()
    {
        var stored = new List<TrackerMapping>();
        TrackerMappingStore.GetAll(stored);
        bool left = false, right = false;
        for (int i = 0; i < stored.Count; i++)
        {
            if (!stored[i].Enabled)
                continue;
            left |= stored[i].Node == BodyNode.LeftFoot;
            right |= stored[i].Node == BodyNode.RightFoot;
        }
        return left != right;
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        if (!Active.Value)
            return;

        if (_avatarRoot == null || _avatarRoot.IsDestroyed || _rig == null || _rig.IsDestroyed
            || (_equip != null && !_equip.IsDestroyed && _equip.CurrentAvatar.Target != _avatarRoot))
        {
            Finish();
            LumoraLogger.Warn("TrackerCalibration: avatar changed mid-calibration, cancelled");
            return;
        }

        var world = World;
        if (world != null && world.Focus != _startFocus && world.Focus != World.WorldFocus.Focused)
        {
            Finish();
            LumoraLogger.Debug("TrackerCalibration: world lost focus, cancelled");
            return;
        }

        if (Turned(_userRoot))
        {
            Finish();
            LumoraLogger.Warn("TrackerCalibration: gravity turned them mid-calibration, cancelled");
            return;
        }

        // out of VR nothing can click and the held input would lock the desktop camera, so the pose auto-releases
        var input = Engine.Current?.InputInterface;
        if (input == null || !input.IsVRActive)
        {
            Finish();
            LumoraLogger.Debug("TrackerCalibration: headset gone, cancelled");
            return;
        }

        if (_secondBuzzIn > 0f)
        {
            _secondBuzzIn -= delta;
            if (_secondBuzzIn <= 0f)
                Buzz(input, 0.5f, 0.06f);
        }

        if (_closeIn > 0f)
        {
            _closeIn -= delta;
            if (_closeIn <= 0f)
                Finish();
            return;
        }

        if (_messageFor > 0f)
        {
            _messageFor -= delta;
            if (_messageFor <= 0f)
                SetMessage(Instructions);
        }

        float scale = RootScale();
        FollowHead();
        Sample(input);
        PairUp(scale);
        UpdateReadiness(delta, scale);
        RefreshPreview();
        RefreshBalls(input, scale);
        PollClick(input);
    }

    public override void OnDestroy()
    {
        if (Active.Value)
            Finish();
        base.OnDestroy();
    }

    private void OnAvatarChanged(Slot avatar)
    {
        if (!Active.Value || avatar == _avatarRoot)
            return;
        Finish();
        LumoraLogger.Warn("TrackerCalibration: avatar changed mid-calibration, cancelled");
    }

    // ---- avatar lock / restore ----

    private void LockAvatar(UserRoot userRoot)
    {
        var avatar = _avatarRoot!;
        var rig = _rig!;
        // where the worn body stood its ankles, before the T-pose stretches the legs - xlinka
        _standingLeft = AnkleHeight(rig, BodyNode.LeftFoot);
        _standingRight = AnkleHeight(rig, BodyNode.RightFoot);

        _ikWasEnabled = _ik != null && !_ik.IsDestroyed && _ik.IKEnabled.Value;
        if (_ik != null && !_ik.IsDestroyed)
            _ik.IKEnabled.Value = false;

        _avatarParent = avatar.Parent;
        _rootLocalPosition = avatar.LocalPosition.Value;
        _rootLocalRotation = avatar.LocalRotation.Value;
        _rootMoved = false;

        LumoraLogger.Debug("POSEWRITE TrackerCalibration.LockAvatar: restoring rest and forcing a T-pose");
        SnapshotBones(avatar, rig);
        RestoreAuthoredRest(avatar, rig);
        // arms out along the same front PlaceUnderHead turns to the headset, a saved rig front can point anywhere -xlinka
        rig.MakeTPose(AvatarFacing(avatar, rig));
        PlaceUnderHead(userRoot, avatar, rig);
    }

    private void SnapshotBones(Slot avatar, HumanoidRig rig)
    {
        _boneStates.Clear();
        var seen = new HashSet<Slot>();

        foreach (var node in rig.Bones.Keys)
        {
            var bone = rig.TryGetBone(node);
            if (bone != null && !bone.IsDestroyed && seen.Add(bone))
                _boneStates.Add(new BoneState { Bone = bone, LocalPosition = bone.LocalPosition.Value, LocalRotation = bone.LocalRotation.Value });
        }

        var skeleton = OwnParts.Component<SkeletonBuilder>(avatar);
        if (skeleton == null || skeleton.IsDestroyed)
            return;
        for (int i = 0; i < skeleton.BoneSlots.Count; i++)
        {
            var bone = skeleton.BoneSlots[i];
            if (bone != null && !bone.IsDestroyed && seen.Add(bone))
                _boneStates.Add(new BoneState { Bone = bone, LocalPosition = bone.LocalPosition.Value, LocalRotation = bone.LocalRotation.Value });
        }
    }

    // bones above the hips left alone, equip re-frames those and a build-time value undoes that
    private static void RestoreAuthoredRest(Slot avatar, HumanoidRig rig)
    {
        var rest = new List<(Slot Bone, float3 Position, floatQ Rotation)>();
        TrackerFit.RestLocals(avatar, rig, rest);
        foreach (var (bone, position, rotation) in rest)
        {
            if (bone.LocalPosition.IsDriven || bone.LocalRotation.IsDriven)
                continue;
            bone.LocalPosition.Value = position;
            bone.LocalRotation.Value = rotation;
        }
    }

    private void PlaceUnderHead(UserRoot userRoot, Slot avatar, HumanoidRig rig)
    {
        var headBone = rig.TryGetBone(BodyNode.Head);
        var headSlot = userRoot.HeadSlot;
        if (headBone == null || headBone.IsDestroyed || headSlot == null || headSlot.IsDestroyed)
            return;
        if (avatar.LocalPosition.IsDriven || avatar.LocalRotation.IsDriven)
            return;

        float3 want = headSlot.GlobalRotation * float3.Backward;
        want.y = 0f;
        float3 have = AvatarFacing(avatar, rig);
        if (want.LengthSquared > 1e-6f && have.LengthSquared > 1e-6f)
        {
            float delta = MathF.Atan2(want.x, want.z) - MathF.Atan2(have.x, have.z);
            while (delta > MathF.PI) delta -= 2f * MathF.PI;
            while (delta < -MathF.PI) delta += 2f * MathF.PI;
            if (MathF.Abs(delta) > 0.005f)
                avatar.GlobalRotation = floatQ.AxisAngleRad(float3.Up, delta) * avatar.GlobalRotation;
        }

        // the eyes rather than the head bone, else every calibration keeps the view offset. where the eyes would be
        // with the head level over the persons neck, so a look down at the start doesnt stand the body out in front
        float3 front = AvatarFacing(avatar, rig);
        float3 neck = PersonNeck(headSlot);
        float3 shift = neck + front * (EyeAheadOfNeck * RootScale()) - TrackerFit.EyePoint(avatar, headBone);
        shift.y = 0f;
        // up and down too, the eyes where the worn body puts them with the head level over the neck. left on its own
        // floor a body authored a little off it, or whose legs straighten for the T-pose, stood its hips and ankles
        // that far from the pucks and every calibration bent the knees by it after - xlinka
        float lift = neck.y + EyeAboveNeck * RootScale() - TrackerFit.EyePoint(avatar, headBone).y;
        // but never an ankle under where the worn body stood it. legs the T-pose stretches well past their standing
        // length, bent and digitigrade ones, keep their feet on the floor and the hips take the rest - xlinka
        lift = MathF.Max(lift, MathF.Max(Sunk(_standingLeft, AnkleHeight(rig, BodyNode.LeftFoot)), Sunk(_standingRight, AnkleHeight(rig, BodyNode.RightFoot))));
        if (float.IsFinite(lift) && MathF.Abs(lift) < MostEyeLift * RootScale())
            shift.y = lift;
        if (shift.LengthSquared > 1e-8f)
            avatar.GlobalPosition = avatar.GlobalPosition + shift;

        _rootMoved = true;
        _neckAtLock = neck;
        _rootAtLock = avatar.GlobalPosition;
        _follows = true;
    }

    // the frozen body follows the persons neck across the floor. a step while calibrating takes the body and the
    // guides along, a look down at the guides or round the room turns the head about that neck and moves nothing. a
    // persons neck, not the avatars, sized by the users scale - xlinka
    private const float EyeAboveNeck = 0.18f;
    // metres, past this the eye point is off rather than the body
    private const float MostEyeLift = 0.25f;
    private float _standingLeft = float.NegativeInfinity, _standingRight = float.NegativeInfinity;

    private static float AnkleHeight(HumanoidRig rig, BodyNode node)
        => rig.TryGetBone(node) is { IsDestroyed: false } bone ? bone.GlobalPosition.y : float.NegativeInfinity;

    private static float Sunk(float standing, float now)
        => float.IsFinite(standing) && float.IsFinite(now) ? standing - now : float.NegativeInfinity;
    private const float EyeAheadOfNeck = 0.09f;
    private float3 _neckAtLock, _rootAtLock;
    private bool _follows;

    private float3 PersonNeck(Slot head)
        => head.GlobalPosition + head.GlobalRotation * (new float3(0f, -EyeAboveNeck, EyeAheadOfNeck) * RootScale());

    private void FollowHead()
    {
        if (!_follows || _avatarRoot is not { IsDestroyed: false } avatar || avatar.Parent != _avatarParent
            || _userRoot?.HeadSlot is not { IsDestroyed: false } head || avatar.LocalPosition.IsDriven)
            return;
        float3 walked = PersonNeck(head) - _neckAtLock;
        walked.y = 0f;
        float3 at = _rootAtLock + walked;
        if (float3.DistanceSquared(avatar.GlobalPosition, at) > 1e-8f)
            avatar.GlobalPosition = at;
    }

    // an avatar swap can reparent the old body before this runs and its old local pose means fuck all under the new parent
    private void RestoreAvatar()
    {
        var avatar = _avatarRoot;
        if (avatar != null && !avatar.IsDestroyed)
        {
            for (int i = 0; i < _boneStates.Count; i++)
            {
                var state = _boneStates[i];
                if (state.Bone == null || state.Bone.IsDestroyed)
                    continue;
                if (!state.Bone.LocalPosition.IsDriven)
                    state.Bone.LocalPosition.Value = state.LocalPosition;
                if (!state.Bone.LocalRotation.IsDriven)
                    state.Bone.LocalRotation.Value = state.LocalRotation;
            }

            if (_rootMoved && avatar.Parent == _avatarParent)
            {
                if (!avatar.LocalPosition.IsDriven)
                    avatar.LocalPosition.Value = _rootLocalPosition;
                if (!avatar.LocalRotation.IsDriven)
                    avatar.LocalRotation.Value = _rootLocalRotation;
            }
        }

        if (_ik != null && !_ik.IsDestroyed && _ikWasEnabled)
            _ik.IKEnabled.Value = true;
    }

    // turning swings the frozen body round with the root so hold the whole locomotion channel not just translation
    private void HoldInput(bool hold)
    {
        if (hold)
            _inputState = _userRoot?.Slot?.GetComponent<UserInputState>();

        var state = _inputState;
        if (state != null && !state.IsDestroyed)
        {
            state.SetMovementSuppressed(this, hold);
            state.SetDesktopInputSuppressed(this, hold);
            // trigger captured for the confirm, the beams point sideways at random shit and mustnt click it
            state.SetTriggerCaptured(this, hold);
        }

        if (!hold)
            _inputState = null;
    }

    private void Finish()
    {
        if (_equip != null)
            _equip.OnAvatarChanged -= OnAvatarChanged;
        HoldInput(false);
        DestroyMarkers();
        RestoreAvatar();

        Active.Value = false;
        _message = string.Empty;

        _userRoot = null;
        _equip = null;
        _avatarRoot = null;
        _avatarParent = null;
        _rig = null;
        _ik = null;
        _rootMoved = false;
        _follows = false;
        _boneStates.Clear();
        _trackers.Clear();
        _samples.Clear();
        _pairs.Clear();
        _steadySamples.Clear();
        _pairKnown = false;
        _readyFor = 0f;
        _preview.Clear();
        _labels.Clear();
        _fitJoints.Clear();
        _written.Clear();
        _leftArmed = false;
        _rightArmed = false;
        _closeIn = 0f;
        _messageFor = 0f;
        _secondBuzzIn = 0f;
    }

    // ---- markers ----

    private void BuildMarkers(World world, UserRoot userRoot)
    {
        DestroyMarkers();

        // hangs off the world root not the user, a billboard on the body turns with the view
        _markerRoot = world.RootSlot.AddLocalSlot(SlotName);
        _markerRoot.Persistent.Value = false;

        float scale = RootScale();
        var rig = _rig!;

        foreach (var node in TrackerRoles.Mappable)
        {
            var bone = TrackerFit.BoneOf(rig, node);
            if (bone == null)
                continue;
            var ball = AddGuide("Joint " + node, GuideRadius(bone, scale), Dim(FillFor(node)));
            ball.Slot.GlobalPosition = bone.GlobalPosition;
            _joints.Add(new JointBall { Node = node, Bone = bone, Ball = ball, Valid = true, Position = bone.GlobalPosition });
        }
        AddStandIn(BodyNode.LeftHand, rig.TryGetBone(BodyNode.LeftHand));
        AddStandIn(BodyNode.RightHand, rig.TryGetBone(BodyNode.RightHand));

        AddHand(Chirality.Left, rig, scale);
        AddHand(Chirality.Right, rig, scale);
        BuildMessage(userRoot, scale);
        BuildMirror(userRoot, scale);
    }

    // a mirror ahead of the person for the length of the calibration, to see the body and the balls line up. it hangs
    // off the marker root so it is this machines alone, never saved, and goes with the markers. the balls sit on the
    // layer every mirror draws and so does the head the wearers own eyes skip, so it shows the whole body. small and
    // cheap, a body and some balls is all it has to show - xlinka
    private const float MirrorAhead = 1.4f;      // m ahead of the eyes, user scale 1
    private const float MirrorWidth = 1.8f;      // m, half a T-pose and some either side of its reflection
    private const float MirrorOverHead = 0.35f;  // m of glass above the eyes
    private const int MirrorResolution = 1024;
    private const float MirrorReach = 6f;        // m the reflection draws out to

    private void BuildMirror(UserRoot userRoot, float scale)
    {
        var head = userRoot.HeadSlot;
        var floorSlot = userRoot.Slot;
        if (_markerRoot == null || head == null || head.IsDestroyed || floorSlot == null || floorSlot.IsDestroyed)
            return;

        float3 ahead = head.GlobalRotation * float3.Backward;
        ahead.y = 0f;
        if (ahead.LengthSquared < 1e-6f && _avatarRoot != null && _rig != null)
            ahead = AvatarFacing(_avatarRoot, _rig);
        ahead = ahead.LengthSquared > 1e-6f ? ahead.Normalized : float3.Backward;

        // floor to a little over the head, the glass faces back at the person
        float floor = floorSlot.GlobalPosition.y;
        float height = MathF.Max(head.GlobalPosition.y - floor + MirrorOverHead * scale, scale);
        float3 eyes = head.GlobalPosition;
        var slot = _markerRoot.AddSlot("Mirror");
        slot.GlobalPosition = new float3(eyes.x, floor + height * 0.5f, eyes.z) + ahead * (MirrorAhead * scale);
        slot.GlobalRotation = floatQ.AxisAngleRad(float3.Up, MathF.Atan2(ahead.x, ahead.z));

        var mirror = slot.AttachComponent<Mirror>();
        mirror.Size.Value = new float2(MirrorWidth * scale, height);
        mirror.Resolution.Value = MirrorResolution;
        mirror.FarClip.Value = MirrorReach * scale;
    }

    private void AddStandIn(BodyNode node, Slot? bone)
    {
        if (bone != null && !bone.IsDestroyed)
            _joints.Add(new JointBall { Node = node, Bone = bone, Valid = true, Position = bone.GlobalPosition, StandIn = true });
    }

    private void AddHand(Chirality side, HumanoidRig rig, float scale)
    {
        var node = side.HandNode();
        var bone = rig.TryGetBone(node);
        if (bone == null || bone.IsDestroyed)
            return;

        var fill = side == Chirality.Left ? LeftFill : RightFill;
        var grip = AvatarCalibration.ComputeHandGrip(_avatarRoot!, rig, side == Chirality.Right);
        var at = grip.Valid ? _avatarRoot!.LocalPointToGlobal(grip.LocalPosition) : bone.GlobalPosition;
        if (_ik != null && _ik.TryGetHandGripPoint(side == Chirality.Right, out var fitted))
            at = fitted;
        var guide = AddGuide("Hand " + node, GuideRadius(bone, scale), Bright(fill));
        guide.Slot.GlobalPosition = at;
        var controller = AddBall("Controller " + side, ControllerRadius * scale, Dim(fill));
        controller.Slot.ActiveSelf.Value = false;
        _hands.Add(new HandGuide
        {
            Side = side,
            Bone = bone,
            Guide = guide,
            Controller = controller,
            BoneOffset = bone.GlobalPointToLocal(at)
        });
    }

    private float GuideRadius(Slot bone, float scale)
    {
        float radius = JointRadius * scale;
        foreach (var node in TrackerRoles.Mappable)
        {
            var other = TrackerFit.BoneOf(_rig, node);
            if (other == null || other == bone)
                continue;
            float distance = float3.Distance(bone.GlobalPosition, other.GlobalPosition);
            if (distance > 1e-4f * scale)
                radius = MathF.Min(radius, distance * 0.3f);
        }
        return MathF.Max(radius, 0.006f * scale);
    }

    private Ball AddGuide(string name, float radius, colorHDR fill)
    {
        var slot = _markerRoot!.AddSlot(name);
        var mesh = slot.AttachComponent<LumoraMeshes.TorusMesh>();
        mesh.MajorRadius.Value = radius;
        mesh.MinorRadius.Value = radius * 0.055f;
        mesh.MajorSegments.Value = 24;
        mesh.MinorSegments.Value = 5;
        var material = slot.AttachComponent<UnlitOverlayMaterial>();
        material.UseVertexColor.Value = false;
        material.BlendMode.Value = BlendMode.Alpha;

        // an open cage leaves the live ball visible at its measured position, even when lined up - xlinka
        for (int i = 0; i < 3; i++)
        {
            var ring = slot.AddSlot("Ring " + i);
            ring.LocalRotation.Value = i == 0 ? floatQ.Identity
                : floatQ.AxisAngleRad(i == 1 ? float3.Right : float3.Forward, MathF.PI * 0.5f);
            var renderer = ring.AttachComponent<MeshRenderer>();
            renderer.Mesh.Target = mesh;
            renderer.Material.Target = material;
            renderer.ShadowCastMode.Value = ShadowCastMode.Off;
        }
        var guide = new Ball { Slot = slot, Material = material, Radius = radius };
        Paint(guide, fill);
        return guide;
    }

    private void BuildMessage(UserRoot userRoot, float scale)
    {
        var slot = _markerRoot!.AddSlot("Message");
        var head = userRoot.HeadSlot;
        if (head != null && !head.IsDestroyed)
        {
            float3 ahead = head.GlobalRotation * float3.Backward;
            ahead.y = 0f;
            ahead = ahead.LengthSquared > 1e-6f ? ahead.Normalized : float3.Backward;
            slot.GlobalPosition = head.GlobalPosition + ahead * (MessageAhead * scale) - float3.Up * (MessageBelowEyes * scale);
        }
        slot.AttachComponent<FaceLocalUser>();

        // text with no font draws nothing
        var font = slot.AttachComponent<FontProvider>();
        font.URL.Value = ImportPanel.ResolveFontUrl(World) ?? DashTheme.FontRegular;

        var text = slot.AttachComponent<TextRenderer>();
        text.Font.Target = font;
        text.Size.Value = MessageSize * scale;
        text.Color.Value = new color(1f, 1f, 1f, 1f);
        text.HorizontalAlign.Value = TextHorizontalAlignment.Center;
        text.VerticalAlign.Value = TextVerticalAlignment.Middle;
        text.OutlineColor.Value = new colorHDR(0f, 0f, 0f, 1f);
        text.OutlineThickness.Value = 1.2f;
        _text = text;
    }

    // overlay material like the rig editors joint balls, these sit inside the body and have to show through it
    private Ball AddBall(string name, float radius, colorHDR fill)
    {
        var slot = _markerRoot!.AddSlot(name);

        var mesh = slot.AttachComponent<LumoraMeshes.SphereMesh>();
        mesh.Radius.Value = radius;
        mesh.Segments.Value = 16;
        mesh.Rings.Value = 12;
        var renderer = slot.AttachComponent<MeshRenderer>();
        renderer.Mesh.Target = mesh;
        renderer.ShadowCastMode.Value = ShadowCastMode.Off;

        var material = slot.AttachComponent<UnlitOverlayMaterial>();
        material.UseVertexColor.Value = false;
        material.BlendMode.Value = BlendMode.Alpha;
        renderer.Material.Target = material;

        var ball = new Ball { Slot = slot, Material = material, Radius = radius };
        Paint(ball, fill);
        return ball;
    }

    private void RefreshBalls(InputInterface input, float scale)
    {
        if (_markerRoot == null || _markerRoot.IsDestroyed)
            return;

        for (int i = 0; i < _joints.Count; i++)
        {
            var joint = _joints[i];
            if (joint.Ball == null || joint.Ball.Slot.IsDestroyed)
                continue;
            Show(joint.Ball.Slot, joint.Valid);
            if (!joint.Valid)
                continue;
            Move(joint.Ball.Slot, joint.Position);
            var fill = FillFor(joint.Node);
            Paint(joint.Ball, joint.Claimed ? Bright(fill) : Dim(fill));
        }

        foreach (var tracker in _trackerBalls.Values)
            tracker.Seen = false;

        for (int t = 0; t < _samples.Count; t++)
        {
            var sample = _samples[t];
            string key = sample.Tracker.UniqueID;
            if (!_trackerBalls.TryGetValue(key, out var tracker) || tracker.Ball.Slot.IsDestroyed)
            {
                // PublicID only, the unique id is a serial and stays out of the scene graph
                var ball = AddBall("Tracker " + (sample.Tracker.PublicID ?? "?"), TrackerRadius * scale, TrackerIdleFill);
                tracker = new TrackerBall { Ball = ball };
                _trackerBalls[key] = tracker;
            }

            // a puck that hasnt tracked since calibration began has no position yet
            // an on-top ball left at world origin shows through every bloody wall
            tracker.Seen = true;
            if (!sample.Tracking)
            {
                Show(tracker.Ball.Slot, tracker.Placed);
                Paint(tracker.Ball, TrackerLostFill);
                continue;
            }

            Show(tracker.Ball.Slot, true);
            Move(tracker.Ball.Slot, sample.Position);
            tracker.Placed = true;
            var fill = sample.Suggested == BodyNode.NONE ? TrackerIdleFill : Bright(FillFor(sample.Suggested));
            float radius = TrackerRadius * scale;
            for (int i = 0; i < _pairs.Count; i++)
            {
                if (_pairs[i].Tracker == t && !_joints[_pairs[i].Joint].StandIn)
                {
                    fill = Bright(FillFor(_joints[_pairs[i].Joint].Node));
                    if (_joints[_pairs[i].Joint].Ball is { } guide)
                        radius = MathF.Min(radius, guide.Radius * 0.35f);
                    break;
                }
            }
            Paint(tracker.Ball, fill);
            SizeBall(tracker.Ball, radius);
        }

        foreach (var tracker in _trackerBalls.Values)
        {
            if (!tracker.Seen && !tracker.Ball.Slot.IsDestroyed)
                Show(tracker.Ball.Slot, false);
        }

        for (int i = 0; i < _hands.Count; i++)
        {
            var hand = _hands[i];
            if (hand.Guide.Slot.IsDestroyed || hand.Controller.Slot.IsDestroyed)
                continue;

            bool boneValid = hand.Bone != null && !hand.Bone.IsDestroyed;
            Show(hand.Guide.Slot, boneValid);
            if (boneValid)
                Move(hand.Guide.Slot, hand.Bone!.LocalPointToGlobal(hand.BoneOffset));

            var controller = hand.Side == Chirality.Left ? input.LeftController : input.RightController;
            var handSlot = hand.Side == Chirality.Left ? _userRoot?.LeftHandSlot : _userRoot?.RightHandSlot;
            bool live = controller is { IsDeviceActive: true, IsTracked: true }
                && handSlot != null && !handSlot.IsDestroyed;
            Show(hand.Controller.Slot, live);
            if (!live)
                continue;

            float3 at = handSlot!.GlobalPosition;
            Move(hand.Controller.Slot, at);
            SizeBall(hand.Controller, MathF.Min(ControllerRadius * scale, hand.Guide.Radius * 0.35f));
            bool near = boneValid && float3.Distance(at, hand.Guide.Slot.GlobalPosition) <= HandReach * scale;
            var fill = hand.Side == Chirality.Left ? LeftFill : RightFill;
            Paint(hand.Controller, near ? Bright(fill) : Dim(fill));
        }
    }

    private void DestroyMarkers()
    {
        _trackerBalls.Clear();
        _joints.Clear();
        _hands.Clear();
        _text = null;
        if (_markerRoot != null && !_markerRoot.IsDestroyed)
            _markerRoot.Destroy();
        _markerRoot = null;
    }

    private static void Paint(Ball ball, colorHDR fill)
    {
        if (ball.Shown == fill || ball.Material == null || ball.Material.IsDestroyed)
            return;
        ball.Shown = fill;
        ball.Material.BaseColor.Value = fill;
        ball.Material.HiddenColor.Value = fill;
    }

    private static void Move(Slot slot, float3 position)
    {
        if (float3.DistanceSquared(slot.GlobalPosition, position) > 1e-8f)
            slot.GlobalPosition = position;
    }

    private static void Show(Slot slot, bool show)
    {
        if (slot.ActiveSelf.Value != show)
            slot.ActiveSelf.Value = show;
    }

    private static void SizeBall(Ball ball, float radius)
    {
        var size = float3.One * (radius / ball.Radius);
        if (ball.Slot.LocalScale.Value != size)
            ball.Slot.LocalScale.Value = size;
    }

    private static colorHDR Bright(colorHDR fill) => new(fill.r, fill.g, fill.b, 1f);

    private static colorHDR Dim(colorHDR fill) => new(fill.r * 0.4f, fill.g * 0.4f, fill.b * 0.4f, 0.55f);

    // ---- pairing ----

    // each trigger arms once its seen let go and both down at once fires, so one controller or a trigger held from the
    // menu click never can. a press landing on both in the same frame counts, nothing has to be seen in between
    private void PollClick(InputInterface input)
    {
        float l = TriggerOf(input.LeftController);
        float r = TriggerOf(input.RightController);
        if (l <= ReleasePoint)
            _leftArmed = true;
        if (r <= ReleasePoint)
            _rightArmed = true;

        if (_leftArmed && _rightArmed && l >= PressPoint && r >= PressPoint)
        {
            _leftArmed = false;
            _rightArmed = false;
            Confirm();
        }
    }

    // read whether the controller is tracking or not, arms out in a T-pose is right where inside-out tracking loses
    // them and the trigger still works. a click with no travel reported counts as all the way
    private static float TriggerOf(VRController? controller)
        => controller is not { IsDeviceActive: true } ? 0f : MathF.Max(controller.TriggerValue, controller.TriggerClick ? 1f : 0f);

    private void Sample(InputInterface input)
    {
        _trackers.Clear();
        ReadStored();
        input.GetDevices(_trackers, t => t.IsDeviceActive && t.SuggestedRole is not (TrackerRole.Camera or TrackerRole.Keyboard)
            && !(_stored.TryGetValue(t.UniqueID ?? string.Empty, out var known) && known.SwitchedOff));
        _trackers.Sort(static (a, b) =>
        {
            int id = string.CompareOrdinal(a.UniqueID, b.UniqueID);
            if (id != 0) return id;
            int live = b.IsTracking.CompareTo(a.IsTracking);
            return live != 0 ? live : b.Priority.CompareTo(a.Priority);
        });

        _samples.Clear();
        string? previous = null;
        for (int i = 0; i < _trackers.Count; i++)
        {
            var tracker = _trackers[i];
            if (string.IsNullOrEmpty(tracker.UniqueID) || tracker.UniqueID == previous)
                continue;
            previous = tracker.UniqueID;
            var position = tracker.Position;
            var rotation = tracker.Rotation;
            bool tracking = tracker.IsTracking && !tracker.FreezeTracking && Finite(position)
                && float.IsFinite(rotation.LengthSquared) && rotation.LengthSquared > 1e-8f;
            _samples.Add(new TrackerSample
            {
                Tracker = tracker,
                Tracking = tracking,
                Position = tracking ? position : float3.Zero,
                Rotation = tracking ? rotation.Normalized : floatQ.Identity,
                Role = tracker.SuggestedRole,
                Suggested = TrackerRoles.ToBodyNode(tracker.SuggestedRole),
                Placed = PlacedOn(tracker.UniqueID),
            });
        }

        for (int i = 0; i < _joints.Count; i++)
        {
            var joint = _joints[i];
            joint.Valid = joint.Bone != null && !joint.Bone.IsDestroyed && Finite(joint.Bone.GlobalPosition);
            if (joint.Valid)
                joint.Position = joint.Bone!.GlobalPosition;
        }
    }

    private readonly Dictionary<string, TrackerMapping> _stored = new(StringComparer.Ordinal);
    private long _storedGeneration = -1;

    private void ReadStored()
    {
        long generation = TrackerMappingStore.Generation;
        if (generation == _storedGeneration)
            return;
        _storedGeneration = generation;
        _stored.Clear();
        var known = new List<TrackerMapping>();
        TrackerMappingStore.GetKnown(known);
        foreach (var mapping in known)
            _stored[mapping.UniqueID] = mapping;
    }

    private BodyNode PlacedOn(string uniqueId)
        => _stored.TryGetValue(uniqueId, out var known) && known.Placed && TrackerRoles.IsMappable(known.Node) ? known.Node : BodyNode.NONE;

    // joint index of the place picked by hand, -1 when the tracker is too far from it or closer to the
    // same joint on the other side - xlinka
    private int PlacedJoint(in TrackerSample sample, float maxDistance)
    {
        if (sample.Placed == BodyNode.NONE)
            return -1;
        int joint = -1;
        float away = 0f, mirrored = float.PositiveInfinity;
        var mirror = TrackerBody.Mirror(sample.Placed);
        for (int j = 0; j < _joints.Count; j++)
        {
            if (!_joints[j].Valid || _joints[j].StandIn)
                continue;
            if (_joints[j].Node == sample.Placed)
            {
                joint = j;
                away = float3.Distance(sample.Position, _joints[j].Position);
            }
            else if (_joints[j].Node == mirror)
            {
                mirrored = float3.Distance(sample.Position, _joints[j].Position);
            }
        }
        return joint >= 0 && away <= maxDistance && away <= mirrored ? joint : -1;
    }

    private static bool Finite(float3 value)
        => float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);

    private void PairUp(float scale)
    {
        _pairs.Clear();
        _matcher.Reset(_samples.Count, _joints.Count);
        float maxDistance = MaxPairDistance * scale;

        for (int t = 0; t < _samples.Count; t++)
        {
            var tracker = _samples[t];
            if (!tracker.Tracking || tracker.Role is TrackerRole.Camera or TrackerRole.Keyboard)
                continue;
            int placed = PlacedJoint(tracker, maxDistance);
            if (placed >= 0)
            {
                _matcher.Offer(t, placed, 0f);
                continue;
            }
            for (int j = 0; j < _joints.Count; j++)
            {
                var joint = _joints[j];
                if (!joint.Valid)
                    continue;
                // a wrist/shoulder/prop role must never steal a nearby elbow or hip - xlinka
                if (tracker.Role != TrackerRole.None && !TrackerRoles.IsMappable(tracker.Suggested)
                    && tracker.Suggested != joint.Node)
                    continue;
                float distance = float3.Distance(tracker.Position, joint.Position);
                if (distance > maxDistance)
                    continue;
                float key = distance;
                if (tracker.Role != TrackerRole.None && tracker.Suggested == joint.Node)
                    key -= RoleTieBreak * scale;
                if (joint.StandIn)
                    key += StandInBias * scale;
                else if (joint.Node == BodyNode.Chest && tracker.Suggested != BodyNode.Chest)
                    key += ChestBias * scale;
                if (key > maxDistance)
                    continue;
                _matcher.Offer(t, j, key / maxDistance);
            }
        }
        _matcher.Solve();
        for (int t = 0; t < _samples.Count; t++)
        {
            int joint = _matcher.JointFor(t);
            if (joint >= 0)
                _pairs.Add(new Pairing
                {
                    Tracker = t,
                    Joint = joint,
                    Distance = float3.Distance(_samples[t].Position, _joints[joint].Position)
                });
        }
    }

    private void UpdateReadiness(float delta, float scale)
    {
        var signature = new HashCode();
        bool moved = false;
        int count = 0;
        for (int i = 0; i < _pairs.Count; i++)
        {
            var pair = _pairs[i];
            if (_joints[pair.Joint].StandIn)
                continue;
            var sample = _samples[pair.Tracker];
            string id = sample.Tracker.UniqueID;
            signature.Add(id, StringComparer.Ordinal);
            signature.Add(_joints[pair.Joint].Node);
            count++;
            if (!_steadySamples.TryGetValue(id, out var previous))
                moved = true;
            else
            {
                var q = sample.Rotation;
                var p = previous.Rotation;
                float dot = MathF.Abs(q.x * p.x + q.y * p.y + q.z * p.z + q.w * p.w);
                moved |= float3.Distance(sample.Position, previous.Position) > 0.02f * scale || dot < 0.985f;
            }
        }
        int stamp = signature.ToHashCode();
        if (!_pairKnown || stamp != _pairSignature || moved || count == 0)
        {
            _pairKnown = true;
            _pairSignature = stamp;
            _readyFor = 0f;
            _steadySamples.Clear();
            foreach (var pair in _pairs)
            {
                var sample = _samples[pair.Tracker];
                _steadySamples[sample.Tracker.UniqueID] = (sample.Position, sample.Rotation);
            }
        }
        else
            _readyFor = MathF.Min(SettleSeconds, _readyFor + System.Math.Clamp(delta, 0f, 0.05f));
    }

    private void RefreshPreview()
    {
        _preview.Clear();
        for (int i = 0; i < _joints.Count; i++)
            _joints[i].Claimed = false;

        for (int i = 0; i < _pairs.Count; i++)
        {
            var pair = _pairs[i];
            var joint = _joints[pair.Joint];
            if (joint.StandIn)
                continue;
            joint.Claimed = true;
            var tracker = _samples[pair.Tracker].Tracker;
            _preview.Add(new PairResult
            {
                PublicID = tracker.PublicID ?? string.Empty,
                Label = LabelFor(tracker),
                Node = joint.Node,
                Distance = pair.Distance,
                Mapped = false,
                Reason = string.Empty,
            });
        }
    }

    // tracking but lined up with nothing = put down, stops driving. not tracking = mapping kept, cant be judged
    private void ReportUnpaired(float scale, bool disable)
    {
        float maxDistance = MaxPairDistance * scale;
        _unused.Clear();
        _notLinedUp = 0;
        _notSeen = 0;
        for (int t = 0; t < _samples.Count; t++)
        {
            bool paired = false;
            BodyNode standIn = BodyNode.NONE;
            for (int p = 0; p < _pairs.Count && !paired && standIn == BodyNode.NONE; p++)
            {
                if (_pairs[p].Tracker != t)
                    continue;
                if (_joints[_pairs[p].Joint].StandIn)
                    standIn = _joints[_pairs[p].Joint].Node;
                else
                    paired = true;
            }
            if (paired)
                continue;

            var sample = _samples[t];
            var tracker = sample.Tracker;
            string label = LabelFor(tracker);
            if (standIn != BodyNode.NONE)
            {
                string part = standIn switch
                {
                    BodyNode.LeftHand => AvatarLocale.LeftWrist.Resolve(),
                    BodyNode.RightHand => AvatarLocale.RightWrist.Resolve(),
                    _ => NodeLabel(standIn),
                };
                if (!_unused.Contains(part))
                    _unused.Add(part);
                string kept = disable && TrackerMappingStore.SetEnabled(tracker.UniqueID, false) ? ", disabled" : string.Empty;
                Report(tracker, label, standIn, -1f, false, "sits on a part nothing drives" + kept);
                continue;
            }
            if (!sample.Tracking)
            {
                _notSeen++;
                Report(tracker, label, BodyNode.NONE, -1f, false, "not tracking");
                continue;
            }
            CountUnpaired(sample.Role);

            float nearest = float.MaxValue;
            BodyNode nearestNode = BodyNode.NONE;
            for (int j = 0; j < _joints.Count; j++)
            {
                if (!_joints[j].Valid || _joints[j].StandIn)
                    continue;
                float distance = float3.Distance(sample.Position, _joints[j].Position);
                if (distance < nearest)
                {
                    nearest = distance;
                    nearestNode = _joints[j].Node;
                }
            }

            string reason = nearestNode == BodyNode.NONE ? "no joint available"
                : nearest > maxDistance ? $"nearest joint {NodeLabel(nearestNode)} is {nearest:F2} m away, over the {maxDistance:F2} m limit"
                : $"nearest joint {NodeLabel(nearestNode)} was claimed by a closer tracker";
            if (disable && TrackerMappingStore.SetEnabled(tracker.UniqueID, false))
                reason += ", disabled";
            Report(tracker, label, nearestNode, nearestNode == BodyNode.NONE ? -1f : nearest, false, reason);
            if (disable)
                LumoraLogger.Debug($"TrackerCalibration: '{label}' ({tracker.PublicID}) not mapped: {reason}");
        }
    }

    // a camera or keyboard puck is a prop and left out. one labelled for a part with no joint to drive gets named so a
    // shoulder tracker doesnt read as a failed one
    private void CountUnpaired(TrackerRole role)
    {
        if (role is TrackerRole.Camera or TrackerRole.Keyboard)
            return;
        var part = TrackerRoles.ToBodyNode(role);
        if (role != TrackerRole.None && part != BodyNode.NONE && !TrackerRoles.IsMappable(part))
        {
            string name = RoleLabel(role);
            if (!_unused.Contains(name))
                _unused.Add(name);
            return;
        }
        _notLinedUp++;
    }

    // a puck off or out of sight at the click keeps its mapping unless its joint went to another puck
    // two pucks on one joint = body follows whichever socket holds the driver, which can be the dead fucking one
    private void ReleaseClaimedJoints()
    {
        var stored = new List<TrackerMapping>();
        TrackerMappingStore.GetAll(stored);
        for (int i = 0; i < stored.Count; i++)
        {
            var mapping = stored[i];
            if (!mapping.Enabled)
                continue;

            bool claimed = false;
            bool claimant = false;
            for (int p = 0; p < _pairs.Count; p++)
            {
                if (_joints[_pairs[p].Joint].StandIn || _joints[_pairs[p].Joint].Node != mapping.Node)
                    continue;
                claimed = true;
                claimant = string.Equals(_samples[_pairs[p].Tracker].Tracker.UniqueID, mapping.UniqueID, StringComparison.Ordinal);
                break;
            }

            // a switched off tracker or one waiting for calibration only loses its place, the rest stays
            if (claimed && !claimant && (mapping.SwitchedOff || mapping.NeedsCalibration))
                TrackerPlaces.GiveUp(mapping.UniqueID);
            else if (claimed && !claimant && TrackerMappingStore.SetEnabled(mapping.UniqueID, false))
                LumoraLogger.Debug($"TrackerCalibration: {NodeLabel(mapping.Node)} went to another tracker, older mapping disabled");
        }
    }

    // a cm under what the height setting steps in, the same height
    private const float HeightStep = 0.01f;

    // m over the playspace floor a foot puck sits standing, strapped on the shoe or the ankle
    private const float FootPuckLowest = -0.02f;
    private const float FootPuckHighest = 0.2f;
    // m apart in height, both feet flat
    private const float FeetLevel = 0.05f;
    // headset forward more than about 20 deg off level, a look down drops the eyes
    private const float LevelHead = 0.34f;

    // the person holds still and straight for the T-pose, so the headset here is their real eye height. the avatar is
    // sized from the height setting and calibration puts its eyes on the headset, so a setting taller than the person
    // sinks the feet through the floor and the floor pin folds the knees, shorter stretches the legs. a stance read
    // the way the height measure reads one sets it, the trackers refit to the new size by themselves once this closes
    // - xlinka
    // only over the real floor tho. a playspace moved by a tool, a floor set up wrong or a seat with the space lifted
    // reads the headset tens of cm off, that stuck to the height for good and every session after with no pucks
    // crouched or floated by it. foot pucks stand on the real floor so they show whether the playspace floor is it,
    // without them the setting stays as it was - xlinka
    private void TakeHeightFromStance(InputInterface input)
    {
        if (!HeightMeasure.CanOffer(input) || input.HeadDevice is not { IsTracked: true } head)
            return;
        if (MathF.Abs(head.Forward.Y) > LevelHead)
        {
            LumoraLogger.Log("TrackerCalibration: height left as it is, the head wasn't level at the click");
            return;
        }
        if (!FeetOnFloor(out string why))
        {
            LumoraLogger.Log($"TrackerCalibration: height left as it is, {why}");
            return;
        }
        float eyes = head.Position.Y;
        if (!float.IsFinite(eyes) || eyes < HeightMeasure.LowestStandingEyes || eyes > HeightMeasure.HighestEyes)
            return;
        float metres = MathF.Round(BodyHeight.FromEyes(eyes), 2);
        float before = EngineSettings.UserHeight;
        if (MathF.Abs(metres - before) < HeightStep)
            return;
        EngineSettings.UserHeight = metres;
        LumoraLogger.Log($"TrackerCalibration: height {before:F2} m -> {metres:F2} m from the T-pose stance (eyes {eyes:F2} m)");
    }

    // raw heights, the same playspace the headset reads in
    private bool FeetOnFloor(out string why)
    {
        float left = float.NaN, right = float.NaN;
        for (int i = 0; i < _pairs.Count; i++)
        {
            var joint = _joints[_pairs[i].Joint];
            var sample = _samples[_pairs[i].Tracker];
            if (joint.StandIn || !sample.Tracking)
                continue;
            if (joint.Node == BodyNode.LeftFoot)
                left = sample.Tracker.RawPosition.y;
            else if (joint.Node == BodyNode.RightFoot)
                right = sample.Tracker.RawPosition.y;
        }
        if (!float.IsFinite(left) || !float.IsFinite(right))
        {
            why = "no foot pucks to show the floor";
            return false;
        }
        if (MathF.Min(left, right) < FootPuckLowest || MathF.Max(left, right) > FootPuckHighest || MathF.Abs(left - right) > FeetLevel)
        {
            why = $"the foot pucks sit {left:F2} and {right:F2} m over the playspace floor, that floor isn't the real one";
            return false;
        }
        why = string.Empty;
        return true;
    }

    // tracker-local bone pose in user-root units with elbow/knee bend facing instead of bone rotation
    // retain the T-pose tracker position for refitting another avatar - xlinka
    private void WriteMapping(in TrackerSample sample, in TrackerFit.Joint joint, Slot userSlot, float3 origin, floatQ turn, float distance)
    {
        var tracker = sample.Tracker;
        var node = joint.Node;
        float3 trackerPosition = sample.Position;
        floatQ trackerRotation = sample.Rotation;
        TrackerFit.ToFrame(origin, turn, userSlot.GlobalPointToLocal(trackerPosition), userSlot.GlobalRotationToLocal(trackerRotation),
            out var fitPosition, out var fitRotation);
        float3 facing = node is BodyNode.LeftLowerArm or BodyNode.RightLowerArm
            ? ElbowFacing(node, userSlot, trackerPosition, turn)
            : TrackerFit.Facing(node);
        TrackerFit.Offsets(joint, fitPosition, fitRotation, facing, out var positionOffset, out var rotationOffset);

        float rootScale = RootScale();
        float3 want = userSlot.LocalPointToGlobal(TrackerFit.FromFrame(origin, turn, joint.Position));
        float3 check = trackerPosition + trackerRotation * (positionOffset * rootScale);
        float error = float3.Distance(check, want);
        if (error > 0.001f * rootScale)
            LumoraLogger.Warn($"TrackerCalibration: offset round-trip for {node} is off by {error * 1000f:F1} mm");

        TrackerMappingStore.TryGetKnown(tracker.UniqueID, out var existing);

        var mapping = new TrackerMapping
        {
            UniqueID = tracker.UniqueID,
            Node = node,
            PositionOffset = positionOffset,
            RotationOffset = rotationOffset,
            Enabled = true,
            CustomName = existing.CustomName,
            Placed = existing.Placed && existing.Node == node,
            Model = string.IsNullOrEmpty(tracker.Model) ? existing.Model : tracker.Model,
            CalibratedRole = tracker.SuggestedRole,
            CalibratedUtcTicks = DateTime.UtcNow.Ticks,
            HasFit = true,
            FitPosition = fitPosition,
            FitRotation = fitRotation,
        };
        TrackerMappingStore.Set(mapping);
        bool applied = TrackerMappingStore.Apply(tracker, mapping);
        _written.Add(mapping);

        string label = LabelFor(tracker);
        Report(tracker, label, node, distance, true, applied ? "set" : "set, not applied to the device");
        LumoraLogger.Debug(
            $"TrackerCalibration: '{label}' ({tracker.PublicID}) -> {node} at {distance:F3} m, " +
            $"posOffset={positionOffset} rotOffset={rotationOffset} live={(applied ? "applied" : "not applied")}");
    }

    private void Report(ITracker tracker, string label, BodyNode node, float distance, bool mapped, string reason)
    {
        _lastResults.Add(new PairResult
        {
            PublicID = tracker.PublicID ?? string.Empty,
            Label = label,
            Node = node,
            Distance = distance,
            Mapped = mapped,
            Reason = reason,
        });
    }

    // ---- feedback ----

    private void SetMessage(string text)
    {
        _message = text;
        if (_text != null && !_text.IsDestroyed && _text.Text.Value != text)
            _text.Text.Value = text;
    }

    private void ShowFor(string text, float seconds)
    {
        SetMessage(text);
        _messageFor = seconds;
    }

    // a controller out of sight still buzzes, the T-pose is where it most likely is
    private static void Buzz(InputInterface input, float amplitude, float seconds)
    {
        input.LeftController?.TriggerHaptic(amplitude, seconds);
        input.RightController?.TriggerHaptic(amplitude, seconds);
    }

    // ---- frames and helpers ----

    private float3 AvatarFacing(Slot avatar, HumanoidRig rig)
    {
        float3 forward;
        if (!AvatarCalibration.TryComputeBodyAxes(rig, out _, out _, out forward))
            forward = avatar.GlobalRotation * float3.Backward;
        forward.y = 0f;
        return forward.LengthSquared > 1e-6f ? forward.Normalized : float3.Backward;
    }

    private float RootScale()
    {
        var root = (_userRoot ?? World?.LocalUser?.Root)?.Slot;
        if (root == null || root.IsDestroyed)
            return 1f;
        float s = root.GlobalScale.x;
        return s > 1e-4f && !float.IsNaN(s) && !float.IsInfinity(s) ? s : 1f;
    }

    private static colorHDR FillFor(BodyNode node)
    {
        string name = node.ToString();
        if (name.StartsWith("Left", StringComparison.Ordinal)) return LeftFill;
        if (name.StartsWith("Right", StringComparison.Ordinal)) return RightFill;
        return CentreFill;
    }

    private static string NodeLabel(BodyNode node) => node switch
    {
        BodyNode.Hips => AvatarLocale.Hips.Resolve(),
        BodyNode.Chest => AvatarLocale.Chest.Resolve(),
        BodyNode.LeftFoot => AvatarLocale.LeftFoot.Resolve(),
        BodyNode.RightFoot => AvatarLocale.RightFoot.Resolve(),
        BodyNode.LeftLowerLeg => AvatarLocale.LeftKnee.Resolve(),
        BodyNode.RightLowerLeg => AvatarLocale.RightKnee.Resolve(),
        BodyNode.LeftLowerArm => AvatarLocale.LeftElbow.Resolve(),
        BodyNode.RightLowerArm => AvatarLocale.RightElbow.Resolve(),
        BodyNode.LeftShoulder => AvatarLocale.LeftShoulder.Resolve(),
        BodyNode.RightShoulder => AvatarLocale.RightShoulder.Resolve(),
        _ => node.ToString(),
    };

    private static string RoleLabel(TrackerRole role) => role switch
    {
        TrackerRole.LeftWrist => AvatarLocale.LeftWrist.Resolve(),
        TrackerRole.RightWrist => AvatarLocale.RightWrist.Resolve(),
        _ => NodeLabel(TrackerRoles.ToBodyNode(role)),
    };

    private string LabelFor(ITracker tracker)
    {
        string key = tracker.UniqueID ?? string.Empty;
        if (!_labels.TryGetValue(key, out var label))
        {
            label = TrackerLabel(tracker);
            _labels[key] = label;
        }
        return label;
    }

    private static string TrackerLabel(ITracker tracker)
    {
        if (TrackerMappingStore.TryGetKnown(tracker.UniqueID, out var mapping) && !string.IsNullOrEmpty(mapping.CustomName))
            return mapping.CustomName!;
        if (tracker.SuggestedRole != TrackerRole.None)
            return tracker.SuggestedRole.ToString();
        string id = tracker.PublicID ?? string.Empty;
        return "Tracker " + (id.Length > 4 ? id[^4..] : id);
    }
}
