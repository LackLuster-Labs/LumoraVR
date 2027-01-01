// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Components.Touch;
using Lumora.Core.Input;
using Lumora.Core.Input.Actions;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Interaction;

[ComponentCategory("Interaction")]
[DefaultUpdateOrder(-1000)]
public sealed class HandTool : Tool
{
    public enum BeamRotationMode
    {
        AxisX,
        AxisY,
        AxisZ,
        [OldName("Unconstrained")]
        Free
    }

    public readonly Sync<float> HoldScrollStep = new();
    public readonly Sync<float> HoldScaleStep = new();
    public readonly Sync<float> HoldRotationSensitivity = new();
    public readonly Sync<float> GrabSmoothing = new();
    public readonly Sync<BeamRotationMode> RotationMode = new();
    public readonly SyncRef<ToolItem> ActiveToolItem = new();

    // DESKTOP TOOL HOLD
    // only the owner writes the controller node, a remote peer reads its transform stream
    // intent replicates as HoldToolInView so every peer runs the same ease and weights the arm by HoldWeight -xlinka
    public readonly Sync<bool> HoldToolInView = new();

    // presses only exist on the owners machine, owner writes and every other machine reads -xlinka
    [NonPersistent]
    public readonly Sync<bool> ToolInUse = new();

    private Slot? _grabberSlot;
    private Slot? _laserSlot;
    private Slot? _toolHolderSlot;
    private Slot? _toolCacheSlot;
    private Grabber? _grabber;
    private InteractionBeam? _laser;

    // AVATAR TOOL ANCHORS
    // no re-parent, ToolSnapper ResolveLaser EnsureRig need the rig here
    // per frame, change-gated, rescale moves the world-metre offset -xlinka
    private Slot? _anchorAvatar;
    private Chirality _anchorSide;
    private Slot? _gripReference;
    private Slot? _toolAnchorReference;
    private Slot? _grabAnchorReference;
    private bool _toolAnchorApplied;
    private bool _grabAnchorApplied;

    // derive hand back from measured bone axes rather than local +Y
    // socket bones use raw alignment while IK hand targets use grip alignment - xlinka
    private Slot? _handBone;
    private AvatarSocket? _handSocket;
    private HandPoseDriver? _fingerDriver;
    private float3 _boneFingerAxis;
    private float3 _boneBackAxis;
    // bone space, -Z down the fingers +Y out of the palm, as AvatarCalibration builds it
    private floatQ _gripInBone = floatQ.Identity;
    private bool _handFrameValid;
    private double _nextHandFrameRetry = double.NegativeInfinity;
    private bool _holdViaGrip;
    private float3 _lastToolVisualWorld;
    private bool _hasToolVisualWorld;

    private bool _primaryHeld;
    private bool _prevPrimaryHeld;
    // trigger captured elsewhere (UserInputState.TriggerCaptured) and this hand has no menu up
    // second flag outlives the capture till the trigger is released so a pull that started captured never becomes a
    // press when it ends
    private bool _triggerCaptured;
    private bool _primaryHeldOff;
    // this hand's menu was up when the laser cast this frame
    // a plate acts as the press lands inside the cast, without this the press that closes the menu also reaches the tool
    private bool _menuOpenAtCast;
    private bool _secondaryHeld;
    private bool _prevSecondaryHeld;
    private bool _gripHeld;
    private bool _prevGripHeld;
    // a tool a hand grab took up, in use while the grip is held then let go of as the held object it was
    private ToolItem? _gripEquipped;
    private Slot? _gripEquipParent;
    private GrabMoveUndo? _gripEquipUndo;
    // a grip that closed on the dash belongs to the dash, not the body
    private bool _gripTakenElsewhere;
    // the pull went to something this hand holds, squeezed on through it presses nothing behind it
    private bool _pressTakenByHeld;
    private ToolItem? _activePrimaryToolItem;
    private ToolItem? _activeSecondaryToolItem;
    private bool _isHoldingWithLaser;
    private float _laserGrabDistance;
    // where this beam took hold of the load it stretches, local to the part it hit
    private Slot? _stretchSpot;
    private float3 _stretchSpotLocal;
    private InteractionBeam.HoldReference _holdSpace;
    private Slot? _carryPoseSpace;
    private float3 _carryPosition;
    private floatQ _carryRotation;
    private bool _desktopCarryPaused;
    private bool _resumeDesktopGrip;
    private float _carryResumeBlend = 1f;
    // no push under MenuPushMinimum, reach re-measures by millimetres so reopening the menu would creep the load
    // hand holding only the scale reference is never pushed, moving that holder rescales the object -xlinka
    private const float MenuHoldClearance = 0.12f;
    private const float MenuPushDuration = 0.2f;
    private const float MenuPushMinimum = 0.01f;
    private bool _menuPushActive;
    private float _menuPushFrom;
    private float _menuPushTo;
    private float _menuPushLerp;
    private float _holderAxisOffset;
    private floatQ _holderRotationOffset = floatQ.Identity;
    // controller roll about the beam at hold start. in VR a laser hold turns with the wrist from here at half rate
    private float _originalTwistOffset;
    private bool _desktopInputSuppressed;
    private bool _scrollWheelCaptured;
    private bool _carryStickHeld;
    private bool _carryOnClick;
    private readonly LaserCarry.Straightener _straightener = new();
    // release on the input state the hold was raised on, a world switch mid-hold strands it otherwise
    private UserInputState? _desktopSuppressedOn;
    private UserInputState? _wheelCapturedOn;
    private double _lastAlignPress = -1000.0;
    private long _holdPoseFrame = long.MinValue;
    private long _holdPoseWrittenFrame = long.MinValue;

    // desktop tool hold state, see HoldToolInView
    private float _holdWeight;
    private float _remoteHoldVelocity;
    private float3 _restLocalPosition;
    private floatQ _restLocalRotation = floatQ.Identity;
    private bool _hasRestPose;
    private bool _wroteHoldPose;
    private Slot? _bodyNodeSlot;
    private StreamedTransform? _bodyNodeStream;
    private bool _bodyNodeStreamChecked;
    private bool _holdWanted;
    private float _ikHandWeight = -1f;
    private HoldLogState _holdLogState;
    private double _holdLogAt = double.NegativeInfinity;
    private bool _holdLogPending;

    // simulated desktop hand, owner only, on a local slot so peers never carry a component they won't run
    // its pose reaches peers as the body node's transform stream -xlinka
    private DesktopHandSimulator? _simulator;
    private Slot? _simulatorSlot;
    private Slot? _neckBone;
    private Slot? _hipsBone;
    private const string SimulatorSlotName = "Hand Simulator";

    private const float ToolTransitionSpeed = 50f;

    // 0..1 desktop tool hold progress, the simulator's eased interaction lerp
    // AvatarIK multiplies the arm IK weight by it so an untracked desktop hand only gets a target while one is
    // driven. 0 in VR
    public float HoldWeight => _holdWeight;

    public bool WantsToolHold => _holdWanted;

    public DesktopHandSimulator? HandSimulator => _simulator != null && !_simulator.IsDestroyed ? _simulator : null;

    internal void ReportIKHandWeight(float weight) => _ikHandWeight = weight;

    public override Grabber? Grabber => _grabber;
    public override InteractionBeam? Laser => _laser;
    public override bool PrimaryHeld => _primaryHeld;
    public override bool SecondaryHeld => _secondaryHeld;
    public override bool GripHeld => _gripHeld;
    public bool IsHoldingObjects => _grabber?.IsHoldingObjects == true;
    public bool IsScalingObjects => _grabber?.IsScaling == true;
    // a scale reference rides the beam like a hold, its holder has to follow the laser or the two-holder distance
    // never changes
    // beam reads loaded for the same reason -xlinka
    public bool IsHoldingObjectsWithLaser => _isHoldingWithLaser && (IsHoldingObjects || IsScalingObjects);

    public bool HasGripEquippedTool => _gripEquipped is { IsDestroyed: false } tool && ReferenceEquals(ActiveToolItem.Target, tool);

    // grip held with nothing in this hand belongs to the body, to climb or pull the world with. decided here after the
    // hand had its go at taking something, locomotion runs earlier and reads last frame's -xlinka
    public bool LocomotionGripHeld { get; private set; }

    // equip checks the item, how ToolUse applies. host rechecks against the sender, never trusts the peers check
    // item not arrived yet, falls back to the domain -xlinka
    public override void OnAwake()
    {
        base.OnAwake();
        ActiveToolItem.CheckRemoteSets((user, _, item) => item != null
            ? item.AllowsEquip(user)
            : World?.DataModelPermissions?.AllowsDomain(user, DataModelPermissionDomain.ToolUse) != false);
    }

    public override void OnInit()
    {
        base.OnInit();
        HoldScrollStep.Value = 0.12f;
        HoldScaleStep.Value = 0.10f;
        HoldRotationSensitivity.Value = MathF.PI * 2f;
        // 1/s, 1/8 s time constant. below bare-pointer SmoothSpeed cos a load on a long ray magnifies sampling noise -xlinka
        GrabSmoothing.Value = 8f;
        RotationMode.Value = BeamRotationMode.AxisY;
    }

    public override void OnStart()
    {
        base.OnStart();
        BindInteractionInput();
        EnsureRig();
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        BindInteractionInput();
        EnsureRig();
        LocomotionGripHeld = false;

        if (IsUnderLocalUser && World?.IsFocused != true)
        {
            _laser?.SetToolState(false, false);
            _laser?.SetDormant(true);
            return;
        }

        // before the dash stand-down below on purpose, hold is a body pose not an interaction
        // bailing with the dash up freezes the arm halfway wherever the dash caught it, looks shit
        UpdateToolHold(delta);
        // same reason, where the tool sits IN the hand is avatar shape not interaction
        // they compose, the hold moves the controller node and the anchor moves the rig slots under it
        UpdateAvatarAnchors();
        // the beam starts off the tool, so after the anchors and before the laser casts
        UpdateLaserAnchor();

        if (!IsUnderLocalUser)
        {
            return;
        }

        if (_laser == null)
        {
            return;
        }

        UpdateDesktopCarryPause();
        var dashOwner = Engine.Current?.InputInterface;
        if (dashOwner != null && (dashOwner.IsAnyUserspaceLaserActive || (!dashOwner.IsVRActive && dashOwner.IsDashboardOpen)))
        {
            _laser.SetToolState(false, false);
            _laser.SetHandState(false, false, false);
            _laser.SetHoldDistance(null);
            _laser.ArmRaySmoothing(false);
            _laser.SetExclusiveRoot(null);
            _laser.SetDormant(true);
            SetDesktopInputSuppression(false);
            SetScrollWheelCapture(false);
            PublishToolUse(false);
            HoldCarryStick(false);
            return;
        }

        // a ring this hand still has open could only be closed by its own button, and that is off while it carries the menu
        bool carriesMenu = dashOwner?.MenuHand == Side.Value;
        if (carriesMenu && IsContextMenuOpenByThisHand())
            FindContextMenu()?.Close();

        SampleInput(_laser);
        // a beam with a captured trigger can't click so it hides, unless it's already carrying a load
        _laser.SetDormant((_triggerCaptured || carriesMenu) && !IsHoldingObjectsWithLaser);
        // desktop, the menu owns a mouse pointer so the laser goes inactive or its frozen center aim presses menu items
        var inputInterface = Engine.Current?.InputInterface;
        bool vrActive = inputInterface?.IsVRActive == true;
        bool menuVisible = IsContextMenuOpenByThisHand();
        bool desktopMenuOpen = menuVisible && !vrActive;
        UpdateDesktopMenuAim(desktopMenuOpen);
        // primary presses have to reach the modal target mid-grab, holding normally suppresses canvas presses
        Slot? exclusiveRoot = null;
        if (menuVisible)
            exclusiveRoot = _contextMenu?.VisualRoot;
        else if (!vrActive && inputInterface?.IsDashboardOpen == true)
            exclusiveRoot = UI.UserspaceDashboard.LocalInstance?.SurfaceSlot;
        _laser.SetExclusiveRoot(exclusiveRoot);
        var heldSlot = HeldSlotInspector.Find(this);
        bool uiPress = _primaryHeld && (menuVisible || !IsHoldingObjectsWithLaser && heldSlot == null)
            && EyedropperFor(_laser) == null;
        // VR the carry survives the menu, the load rides the beam pushed behind the ring (see UpdateMenuPush) and the
        // beam picks wedges touching only the ring
        // desktop the menu owns the pointer and the hold pauses
        bool carryingOnLaser = IsHoldingObjectsWithLaser && (!menuVisible || vrActive);
        // damp the whole cast only while something rides the laser
        // a bare VR pointer is steadied inside the laser on its current target (StepPointerSmoothing), with the
        // desktop menu open the mouse IS the pointer
        _laser.ArmRaySmoothing(carryingOnLaser, GrabSmoothing.Value);
        bool carryingCard = carryingOnLaser && CarriesCard();
        _laser.SetToolState(uiPress, carryingOnLaser, allowHeldCardScroll: carryingCard && !menuVisible);
        // distance here is last frame's, the late pass below pushes the fresh one before placing the holder -xlinka
        var equipped = ActiveToolItem.Target;
        _laser.SetHandState(equipped != null, equipped?.UsesLaser == true, menuVisible);
        _laser.SetHoldDistance(carryingOnLaser ? _laserGrabDistance : null, seesPanels: carryingCard);
        MarkHeldSpot(_laser, carryingOnLaser);
        // pushed per frame not on equip, the beam is built lazily and an equip can land before it exists
        // null under a modal menu, the beam may only touch the menu -xlinka
        _laser.SetHitClassifier(menuVisible ? null : ActiveToolItem.Target as ILaserHitClassifier);
        _menuOpenAtCast = menuVisible;
        _laser.RefreshNow(delta);
        carryingOnLaser = IsHoldingObjectsWithLaser && (!menuVisible || vrActive);
        ProcessPrimary(_laser, heldSlot);
        ProcessMenuKey(_laser);
        ProcessSelection(_laser);
        ProcessSecondary(_laser);
        UpdateDesktopCarryPause();
        ProcessGrip(_laser, delta);
        ProcessSeenPinch();
        menuVisible = IsContextMenuOpenByThisHand();
        carryingOnLaser = IsHoldingObjectsWithLaser && (!menuVisible || vrActive);
        LocomotionGripHeld = _gripHeld && !_gripTakenElsewhere && !menuVisible && !IsHoldingObjects && !IsScalingObjects
            && !HasGripEquippedTool;
        PublishToolUse(ActiveToolItem.Target is { IsDestroyed: false } used && used.IsInUse);

        // capture the wheel while holding on the laser, or third-person orbit zooms on the same notch -xlinka
        SetScrollWheelCapture(!vrActive && IsHoldingObjectsWithLaser && !menuVisible);
        // the stick too, slide and twist on a carry use the same stick that turns, walks and hops
        // kept past the drop till the stick is centred or one still pushed at release turns or walks the moment the
        // load is gone -xlinka
        HoldCarryStick(vrActive && UsesCarryStick);

        if (carryingOnLaser)
        {
            ProcessLaserHold(_laser, delta, menuVisible);
        }
        else
        {
            _menuPushActive = false;
            SetDesktopInputSuppression(false);
        }

        ProcessToolShortcuts(vrActive, menuVisible);
    }

    // owner only, and only on a change
    private void PublishToolUse(bool inUse)
    {
        if (IsUnderLocalUser && ToolInUse.Value != inUse)
            ToolInUse.Value = inUse;
    }

    // true = offer taken, caller must not write the node. two writers alternate, hand jitters like hell
    // taken live not snapshotted at equip, right hands rest rotation pitches with the camera -xlinka
    public bool OfferRestPose(in float3 localPosition, in floatQ localRotation)
    {
        _restLocalPosition = localPosition;
        _restLocalRotation = localRotation;
        _hasRestPose = true;
        return _wroteHoldPose || _holdWeight > 0f;
    }

    // drives the controller body node from the simulated desktop hand while a tool is held, back to the rig's rest
    // once the reach drops
    // see HoldToolInView for why it's the body node and not the avatar's hand target -xlinka
    private void UpdateToolHold(float delta)
    {
        var node = ResolveBodyNodeSlot();
        if (node == null)
        {
            LogToolHold(null, "no-body-node");
            return;
        }

        bool vrActive = Engine.Current?.InputInterface?.IsVRActive == true;

        // owner decides. HoldToolInView replicates, remote peers run the same ease against the transform stream
        // owner eases from its decision not the written value, driven fields and post-join gate refuse near-silently -xlinka
        bool localOwner = IsUnderLocalUser;
        bool laserLive = _laser != null && !_laser.IsDestroyed && _laser.HasAimPoint;
        if (localOwner)
        {
            // the hand comes up whenever its used, a tool, the laser on something, a grab
            _holdWanted = !vrActive && laserLive
                && (ActiveToolItem.Target != null || _laser!.CurrentTarget != null || IsHoldingObjects || IsScalingObjects);
            if (HoldToolInView.Value != _holdWanted)
            {
                HoldToolInView.Value = _holdWanted;
            }
        }
        else
        {
            _holdWanted = HoldToolInView.Value;
        }

        // capture rest only while AT rest so we ease back to the rigs authored pose, or where tracking left the node
        // after VR->desktop, not a baked constant
        // stops once a hold write lands or the hold captures itself
        if (!vrActive && _holdWeight <= 0f)
        {
            _restLocalPosition = node.LocalPosition.Value;
            _restLocalRotation = node.LocalRotation.Value;
            _hasRestPose = true;
        }

        float transitionSpeed = _holdWanted && ActiveToolItem.Target != null ? ToolTransitionSpeed : DesktopHandSimulator.DefaultTransitionSpeed;

        // a remote node is driven by its owner's transform stream, a second writer fights it
        // still run the same ease so AvatarIK can weight that user's arm
        if (!localOwner)
        {
            _holdWeight = SnapWeight(DesktopHandSimulator.SmoothDamp(
                _holdWeight, _holdWanted ? 1f : 0f, ref _remoteHoldVelocity, transitionSpeed, delta));
            LogToolHold(node, "remote");
            return;
        }

        var simulator = EnsureSimulator();
        if (simulator == null)
        {
            _holdWeight = 0f;
            LogToolHold(node, "no-simulator");
            return;
        }

        var root = FindUserRootSlot();
        DesktopHandSimulator.BodyFrame frame = default;
        bool framed = !vrActive && DesktopHandSimulator.TryResolveBodyFrame(
            Slot?.ActiveUserRoot, _neckBone, _hipsBone, out frame);
        var input = new DesktopHandSimulator.HandInput
        {
            InteractionLerp = framed && _holdWanted ? 1f : 0f,
            TransitionSpeed = transitionSpeed,
            ToolFrame = floatQ.Identity,
        };
        if (framed)
        {
            // resolved even with the beam off so rest keeps the reach's roll
            // and the hand doesn't twist on the way down when the beam goes dormant mid-hold
            ResolveToolFrame(node, out input.ToolOrigin, out input.ToolFrame);
            if (laserLive && root != null)
            {
                input.HasTarget = true;
                input.TargetPoint = root.GlobalPointToLocal(_laser!.AimPoint);
            }
        }
        simulator.Step(in frame, in input, delta);
        _holdWeight = SnapWeight(simulator.InteractionLerp);

        if (!_hasRestPose)
        {
            LogToolHold(node, "no-rest-pose");
            return;
        }

        if (_holdWeight <= 0f)
        {
            // give the node back exactly once. leaving it parked strands the arm up after an unequip
            // rewriting rest every frame fights anything else driving this node
            if (_wroteHoldPose)
            {
                WriteBodyNode(node, _restLocalPosition, _restLocalRotation);
                _wroteHoldPose = false;
            }
            LogToolHold(node, "released");
            return;
        }

        var parent = node.Parent;
        if (!framed || root == null || parent == null || parent.IsDestroyed)
        {
            LogToolHold(node, "no-hold-pose");
            return;
        }

        // simulator works in user-root space, the node is written in its parent's space, the same frame its rest pose
        // is captured in
        float3 globalPosition = root.LocalPointToGlobal(simulator.HandPosition);
        floatQ globalRotation = root.LocalRotationToGlobal(simulator.HandRotation);
        WriteBodyNode(node,
            parent.GlobalPointToLocal(globalPosition),
            parent.GlobalRotationToLocal(globalRotation).Normalized);
        _wroteHoldPose = true;
        LogToolHold(node, "holding");
    }

    private static float SnapWeight(float weight)
    {
        if (weight < 0.001f)
            return 0f;
        if (weight > 0.999f)
            return 1f;
        return weight;
    }

    private DesktopHandSimulator? EnsureSimulator()
    {
        if (_simulator != null && !_simulator.IsDestroyed)
        {
            return _simulator;
        }

        if (Slot == null || Slot.IsRemoved)
        {
            return null;
        }

        if (_simulatorSlot == null || _simulatorSlot.IsDestroyed)
        {
            _simulatorSlot = Slot.FindChild(SimulatorSlotName, recursive: false);
            if (_simulatorSlot == null)
            {
                _simulatorSlot = Slot.AddLocalSlot(SimulatorSlotName);
                _simulatorSlot.Persistent.Value = false;
            }
        }

        _simulator = _simulatorSlot.GetComponent<DesktopHandSimulator>()
                     ?? _simulatorSlot.AttachComponent<DesktopHandSimulator>();
        _simulator.Side.Value = Side.Value;
        return _simulator;
    }

    private void ResolveToolFrame(Slot node, out float3 toolOrigin, out floatQ toolFrame)
    {
        toolOrigin = float3.Zero;
        float3 toolDirection = float3.Backward;
        float3 toolUp = float3.Up;
        _holdViaGrip = false;

        var holder = _toolHolderSlot;
        if (holder != null && !holder.IsDestroyed)
        {
            toolOrigin = node.GlobalPointToLocal(holder.GlobalPosition);
            floatQ holderInNode = node.GlobalRotationToLocal(holder.GlobalRotation).Normalized;
            toolDirection = holderInNode * float3.Backward;
            toolUp = holderInNode * float3.Up;
        }

        var hand = Side.Value == Chirality.Left ? Slot?.ActiveUserRoot?.LeftHandSlot : Slot?.ActiveUserRoot?.RightHandSlot;
        if (_handFrameValid && hand != null && !hand.IsDestroyed && ReferenceEquals(hand.Parent, node))
        {
            bool viaGrip = SocketDrivenByPoseNode();
            _holdViaGrip = viaGrip;
            floatQ boneInNode = viaGrip
                ? (hand.LocalRotation.Value * _gripInBone.Inverse).Normalized
                : hand.LocalRotation.Value;
            toolUp = boneInNode * _boneBackAxis;
        }

        toolFrame = DesktopHandSimulator.PointingRotation(toolDirection, toolUp);
    }

    // TOOL-HOLD TRACE
    // ikHandWeight -1 with a healthy holdWeight = solver never found this tool, not zero arm weight -xlinka
    private const double HoldLogInterval = 2.0;

    // compared field by field not as a formatted string, runs every frame on both hands so the string only builds on
    // frames that print
    // floats quantized to 0.01 so a hold jittering in the last decimal isnt a change -xlinka
    private readonly struct HoldLogState : IEquatable<HoldLogState>
    {
        private readonly string _outcome;
        private readonly System.Type? _item;
        private readonly int _hold;
        private readonly int _ik;
        private readonly int _x;
        private readonly int _y;
        private readonly int _z;
        private readonly bool _wanted;
        private readonly bool _synced;
        private readonly bool _driven;
        private readonly int _finger;
        private readonly int _grip;
        private readonly int _attach;
        private readonly int _visualDistance;

        public HoldLogState(string outcome, System.Type? item, float hold, float ik, float3 local,
            bool wanted, bool synced, bool driven, int finger, float grip, int attach, float visualDistance)
        {
            _outcome = outcome;
            _item = item;
            _hold = (int)MathF.Round(hold * 100f);
            _ik = (int)MathF.Round(ik * 100f);
            _x = (int)MathF.Round(local.x * 100f);
            _y = (int)MathF.Round(local.y * 100f);
            _z = (int)MathF.Round(local.z * 100f);
            _wanted = wanted;
            _synced = synced;
            _driven = driven;
            _finger = finger;
            _grip = (int)MathF.Round(grip * 100f);
            _attach = attach;
            _visualDistance = (int)MathF.Round(visualDistance * 100f);
        }

        public bool Equals(HoldLogState other)
            => ReferenceEquals(_outcome, other._outcome) && ReferenceEquals(_item, other._item)
               && _hold == other._hold && _ik == other._ik
               && _x == other._x && _y == other._y && _z == other._z
               && _wanted == other._wanted && _synced == other._synced && _driven == other._driven
               && _finger == other._finger && _grip == other._grip && _attach == other._attach
               && _visualDistance == other._visualDistance;

        public override bool Equals(object? obj) => obj is HoldLogState other && Equals(other);
        public override int GetHashCode() => System.HashCode.Combine(_outcome, _item, _hold, _ik, _x, _y, _wanted);
    }

    private void LogToolHold(Slot? node, string outcome)
    {
        // every hand comes through here each frame, remote ones too, and it's a debug line
        if (!Logging.Logger.EnableDebug)
            return;
        bool alive = node != null && !node.IsDestroyed;
        bool driven = alive && node!.LocalPosition.IsDriven;
        float3 local = alive ? node!.LocalPosition.Value : float3.Zero;
        var item = ActiveToolItem.Target;

        // -1 = no poser on the hand bone. equip can attach it after this tool first saw the avatar so retry a miss
        if ((_fingerDriver == null || _fingerDriver.IsDestroyed) && _handBone != null && !_handBone.IsDestroyed)
        {
            _fingerDriver = _handBone.GetComponent<HandPoseDriver>();
        }
        var driver = _fingerDriver;
        bool driverAlive = driver != null && !driver.IsDestroyed;
        int finger = driverAlive ? (int)driver!.CurrentState : -1;
        float grip = driverAlive ? driver!.GripWeight : 0f;

        // 0 = no measured hand frame (the tool holders own up), 1 = raw bone-to-socket, 2 = through the grip reference
        int attach = !_handFrameValid ? 0 : (_holdViaGrip ? 2 : 1);

        float visualDistance = -1f;
        _hasToolVisualWorld = false;
        var visual = item?.HeldVisual ?? item?.Slot;
        if (visual != null && !visual.IsDestroyed)
        {
            _lastToolVisualWorld = visual.GlobalPosition;
            _hasToolVisualWorld = true;
            if (_handBone != null && !_handBone.IsDestroyed)
            {
                visualDistance = float3.Distance(_lastToolVisualWorld, _handBone.GlobalPosition);
            }
        }

        var state = new HoldLogState(outcome, item?.GetType(), _holdWeight, _ikHandWeight, local,
            _holdWanted, HoldToolInView.Value, driven, finger, grip, attach, visualDistance);
        if (!state.Equals(_holdLogState))
        {
            _holdLogState = state;
            _holdLogPending = true;
        }
        if (!_holdLogPending)
        {
            return;
        }

        double now = World?.Time.TotalTime ?? 0.0;
        if (now - _holdLogAt < HoldLogInterval)
        {
            return;
        }
        _holdLogAt = now;
        _holdLogPending = false;

        string fingerText = driverAlive ? $"{driver!.CurrentState}/{grip:F2}" : "<no-poser>";
        string attachText = attach switch { 1 => "raw", 2 => "grip", _ => "unmeasured" };
        string visualText = _hasToolVisualWorld
            ? $"{_lastToolVisualWorld} dHand={(visualDistance >= 0f ? visualDistance.ToString("F3") : "<no-bone>")}"
            : "<none>";
        string boneText = _handBone != null && !_handBone.IsDestroyed ? _handBone.GlobalPosition.ToString() : "<none>";

        Logging.Logger.Debug(
            $"TOOLHOLD: side={Side.Value} outcome={outcome} wants={_holdWanted} synced={HoldToolInView.Value} "
            + $"item={item?.GetType().Name ?? "<null>"} holdWeight={_holdWeight:F3} ikHandWeight={_ikHandWeight:F3} "
            + $"nodeDriven={driven} nodeLocal={local} vr={Engine.Current?.InputInterface?.IsVRActive == true} "
            + $"localOwner={IsUnderLocalUser} fingers={fingerText} attach={attachText} boneW={boneText} "
            + $"toolVisualW={visualText}");
    }

    // structural not a name match, the userspace pointer rig has LeftController/RightController slots too -xlinka
    private Slot? ResolveBodyNodeSlot()
    {
        if (_bodyNodeSlot != null && !_bodyNodeSlot.IsDestroyed)
        {
            return _bodyNodeSlot;
        }

        _bodyNodeSlot = null;
        _bodyNodeStream = null;
        _bodyNodeStreamChecked = false;

        // middleman touched this, walk up to the positioner slot -lillypk
        for (var parent = Slot?.Parent; parent != null && !parent.IsDestroyed; parent = parent.Parent)
        {
            var node = parent.GetComponent<TrackedDeviceDriver>()?.PreferredNode.Value;
            if (node == BodyNode.LeftController || node == BodyNode.RightController)
            {
                _bodyNodeSlot = parent;
                return _bodyNodeSlot;
            }
        }

        return null;
    }

    // true = AvatarIK places the bone THROUGH the grip reference, its pose node holds the socket
    // false = the bone aligns to the socket raw, the avatars own hand object took it
    private bool SocketDrivenByPoseNode()
        => _handSocket != null && !_handSocket.IsDestroyed
           && _handSocket.Equipped?.Target is AvatarPoseDriver poseNode
           && poseNode.IsEquippedAndActive;

    // raw-path turn weighted by the desktop hold, only then is the raw bone pinned to the socket
    // VR never runs the hold so the tool keeps pointing down the controller where the beam goes -xlinka
    private floatQ GripWorldRotation(Slot hand)
    {
        var socket = hand.GlobalRotation;
        if (_handFrameValid && _holdWeight > 0f && !SocketDrivenByPoseNode())
        {
            var boneFrame = (socket * _gripInBone).Normalized;
            return _holdWeight >= 1f ? boneFrame : floatQ.Slerp(socket, boneFrame, _holdWeight).Normalized;
        }
        return socket;
    }

    // rotation about unit `axis` taking `from` onto `to`, both projected perpendicular to it
    private static floatQ RollAbout(float3 axis, float3 from, float3 to)
    {
        from -= axis * float3.Dot(from, axis);
        to -= axis * float3.Dot(to, axis);
        if (from.LengthSquared < 1e-10f || to.LengthSquared < 1e-10f)
        {
            return floatQ.Identity;
        }
        from = from.Normalized;
        to = to.Normalized;
        float angle = MathF.Atan2(float3.Dot(float3.Cross(from, to), axis), float3.Dot(from, to));
        return floatQ.AxisAngle(axis, angle);
    }

    // a StreamedTransform on the body node IS the transport for its pose, write silently when one's there
    // a plain assignment sends every frame's pose twice. same rule as TrackedDeviceDriver on that slot -xlinka
    private void WriteBodyNode(Slot node, float3 localPosition, floatQ localRotation)
    {
        if (!_bodyNodeStreamChecked)
        {
            _bodyNodeStream = node.GetComponent<StreamedTransform>();
            _bodyNodeStreamChecked = true;
        }

        if (_bodyNodeStream != null && !_bodyNodeStream.IsDestroyed)
        {
            node.LocalPosition.SetValueSilently(localPosition, change: true);
            node.LocalRotation.SetValueSilently(localRotation, change: true);
        }
        else
        {
            node.LocalPosition.Value = localPosition;
            node.LocalRotation.Value = localRotation;
        }
    }

    private void UpdateAvatarAnchors()
    {
        if (_toolHolderSlot == null || _grabberSlot == null || !IsUnderLocalUser)
        {
            return;
        }

        var userRoot = Slot?.ActiveUserRoot;
        var avatar = userRoot?.GetRegisteredComponent<AvatarEquipManager>()?.CurrentAvatar.Target;

        if (!ReferenceEquals(avatar, _anchorAvatar) || _anchorSide != Side.Value
            || IsGone(_gripReference) || IsGone(_toolAnchorReference) || IsGone(_grabAnchorReference)
            || IsGone(_handBone) || IsGone(_neckBone) || IsGone(_hipsBone))
        {
            ResolveAvatarAnchors(avatar);
        }

        var hand = Side.Value == Chirality.Left ? userRoot?.LeftHandSlot : userRoot?.RightHandSlot;
        if (!ReferenceEquals(_handSocket?.Slot, hand))
        {
            _handSocket = hand != null && !hand.IsDestroyed ? hand.GetComponent<AvatarSocket>() : null;
        }

        // rig can still be filling in finger bones at first sight so retry slowly till it measures or the avatar changes
        if (!_handFrameValid && avatar != null && !avatar.IsDestroyed)
        {
            double now = World?.Time.TotalTime ?? 0.0;
            if (now >= _nextHandFrameRetry)
            {
                _nextHandFrameRetry = now + 1.0;
                ResolveHandFrame(avatar);
            }
        }

        ApplyAvatarAnchor(_toolHolderSlot, _toolAnchorReference, hand, ref _toolAnchorApplied);
        ApplyAvatarAnchor(_grabberSlot, _grabAnchorReference, hand, ref _grabAnchorApplied);
    }

    // LASER ANCHOR
    // finger data must not steer the beam, an index curled after a face button casts the ray 120 degrees off -xlinka
    private const float LaserTipOffset = 0.075f;
    private const float LaserAnchorEpsilon = 1e-5f;

    private static readonly (float3 position, floatQ rotation, bool valid)[] PublishedTipPose = new (float3, floatQ, bool)[3];

    // world hand laser pose in CONTROLLER NODE space, for the userspace pointer on the same controller
    // the dash cursor must start where the world beam does or they disagree by the holder offset
    // published by the hand in the focused world, false when none is publishing
    public static bool TryGetPublishedTipPose(Chirality side, out float3 localPosition, out floatQ localRotation)
    {
        int index = (int)side;
        if (index < 0 || index >= PublishedTipPose.Length || !PublishedTipPose[index].valid)
        {
            localPosition = float3.Zero;
            localRotation = floatQ.Identity;
            return false;
        }
        localPosition = PublishedTipPose[index].position;
        localRotation = PublishedTipPose[index].rotation;
        return true;
    }

    private void UpdateLaserAnchor()
    {
        if (_laserSlot == null || _laserSlot.IsDestroyed || Slot == null || !IsUnderLocalUser)
        {
            return;
        }

        var input = Engine.Current?.InputInterface;
        float3 position = float3.Zero;
        floatQ rotation = floatQ.Identity;
        if (input?.IsVRActive == true)
        {
            ResolveLaserAnchor(out position, out rotation);
            // middleman touched this -lillypk
            rotation = (rotation * HandOffsetPose.LaserRotation(Side.Value)).Normalized;
            // local like the hand offset: authored in controller axes, turned back out of the middleman
            // rotation above this slot so the shift lands in the same frame the hand offset uses -lillypk
            var offset = HandOffsetPose.Rotation(Side.Value).Inverse * HandOffsetPose.LaserPosition(Side.Value);
            if (offset != float3.Zero)
                position += offset;
        }

        if (float3.Distance(_laserSlot.LocalPosition.Value, position) > LaserAnchorEpsilon)
        {
            _laserSlot.LocalPosition.Value = position;
        }
        if (MathF.Abs(floatQ.Dot(_laserSlot.LocalRotation.Value, rotation)) < 1f - LaserAnchorEpsilon)
        {
            _laserSlot.LocalRotation.Value = rotation;
        }

        var focused = Engine.Current?.WorldManager?.FocusedWorld;
        if (focused == null || ReferenceEquals(focused, World))
        {
            int index = (int)Side.Value;
            if (index >= 0 && index < PublishedTipPose.Length)
            {
                PublishedTipPose[index] = (
                    Slot.LocalPosition.Value + Slot.LocalRotation.Value * position,
                    (Slot.LocalRotation.Value * rotation).Normalized,
                    input?.IsVRActive == true);
            }
        }
    }

    // in this slot's space. the holder is a direct child so its local pose is already here
    // a docked tool is deeper so its tip goes through world space
    private void ResolveLaserAnchor(out float3 position, out floatQ rotation)
    {
        float3 holderPosition = float3.Zero;
        floatQ holderRotation = floatQ.Identity;
        var holder = _toolHolderSlot;
        if (holder != null && !holder.IsDestroyed)
        {
            holderPosition = holder.LocalPosition.Value;
            holderRotation = holder.LocalRotation.Value;
        }

        var tool = ActiveToolItem.Target;
        if (tool != null && !tool.IsDestroyed && tool.Slot != null && !tool.Slot.IsDestroyed
            && tool.HasTipReference && tool.UsesLaser)
        {
            position = Slot!.GlobalPointToLocal(tool.Tip);
            float3 forward = Slot.GlobalDirectionToLocal(tool.TipForward);
            rotation = DesktopHandSimulator.PointingRotation(forward, holderRotation * float3.Up);
            return;
        }

        position = holderPosition + holderRotation * (float3.Backward * LaserTipOffset);
        rotation = holderRotation;
    }

    private void ResolveHandFrame(Slot? avatar)
    {
        _handBone = null;
        _fingerDriver = null;
        _handFrameValid = false;
        if (avatar == null || avatar.IsDestroyed)
        {
            return;
        }

        var rig = OwnParts.Component<HumanoidRig>(avatar);
        if (rig == null || rig.IsDestroyed)
        {
            return;
        }

        var side = Side.Value;
        var bone = rig.TryGetBone(side == Chirality.Left ? BodyNode.LeftHand : BodyNode.RightHand);
        if (bone == null || bone.IsDestroyed)
        {
            return;
        }
        _handBone = bone;
        _fingerDriver = bone.GetComponent<HandPoseDriver>();

        // rotation only, the avatar root carries the wear scale and a direction must not take it
        var inverse = bone.GlobalRotation.Inverse;
        float3 origin = bone.GlobalPosition;

        var knuckle = FirstBone(rig,
            FingerType.Middle.ComposeFinger(FingerSegmentType.Proximal, side),
            FingerType.Index.ComposeFinger(FingerSegmentType.Proximal, side),
            FingerType.Ring.ComposeFinger(FingerSegmentType.Proximal, side));
        var thumb = FirstBone(rig,
            FingerType.Thumb.ComposeFinger(FingerSegmentType.Proximal, side),
            FingerType.Thumb.ComposeFinger(FingerSegmentType.Metacarpal, side),
            FingerType.Thumb.ComposeFinger(FingerSegmentType.Distal, side));
        if (knuckle == null || thumb == null)
        {
            _nextHandFrameRetry = double.PositiveInfinity;
            Logging.Logger.Log($"HandTool: {side} hand frame unmeasured on '{bone.SlotName.Value}' (knuckle={knuckle != null} thumb={thumb != null}); hold rolls off the tool holder");
            return;
        }

        float3 fingers = inverse * (knuckle.GlobalPosition - origin);
        float3 toThumb = inverse * (thumb.GlobalPosition - origin);
        if (fingers.LengthSquared < 1e-10f || toThumb.LengthSquared < 1e-10f)
        {
            return;
        }
        fingers = fingers.Normalized;

        // palm normal for desktop palm-inward posing, separate from the thumb-up grip frame
        float3 back = float3.Cross(fingers, toThumb.Normalized);
        if (side == Chirality.Left)
        {
            back = -back;
        }
        back -= fingers * float3.Dot(back, fingers);
        if (back.LengthSquared < 1e-8f)
        {
            return;
        }

        _boneFingerAxis = fingers;
        _boneBackAxis = back.Normalized;

        var grip = AvatarCalibration.ComputeHandGrip(avatar, rig, side == Chirality.Right);
        _gripInBone = (inverse * avatar.LocalRotationToGlobal(grip.LocalRotation)).Normalized;

        _handFrameValid = true;
        Logging.Logger.Debug($"HandTool: {side} hand frame in '{bone.SlotName.Value}' space fingers={_boneFingerAxis} back={_boneBackAxis}");
    }

    private static Slot? FirstBone(HumanoidRig rig, params BodyNode[] nodes)
    {
        foreach (var node in nodes)
        {
            var bone = rig.TryGetBone(node);
            if (bone != null && !bone.IsDestroyed)
            {
                return bone;
            }
        }
        return null;
    }

    private static bool IsGone(Slot? slot) => slot != null && slot.IsDestroyed;

    private void ResolveAvatarAnchors(Slot? avatar)
    {
        _anchorAvatar = avatar;
        _anchorSide = Side.Value;
        _gripReference = null;
        _toolAnchorReference = null;
        _grabAnchorReference = null;
        // hand frame re-measures via the throttled retry in UpdateAvatarAnchors, right away on the first pass since
        // the clock resets here
        _handBone = null;
        _fingerDriver = null;
        _handFrameValid = false;
        _nextHandFrameRetry = double.NegativeInfinity;
        _neckBone = null;
        _hipsBone = null;
        if (avatar == null || avatar.IsDestroyed)
        {
            return;
        }

        // simulator takes its rest pose and reach origin from the worn body's neck and hips, without a rig it
        // estimates both from the head
        var rig = OwnParts.Component<HumanoidRig>(avatar);
        if (rig != null && !rig.IsDestroyed)
        {
            _neckBone = rig.TryGetBone(BodyNode.Neck);
            _hipsBone = rig.TryGetBone(BodyNode.Hips);
        }

        bool left = Side.Value == Chirality.Left;
        var gripKind = left ? AvatarReferenceKind.LeftHandGrip : AvatarReferenceKind.RightHandGrip;
        var toolKind = left ? AvatarReferenceKind.LeftHandToolAnchor : AvatarReferenceKind.RightHandToolAnchor;
        var grabKind = left ? AvatarReferenceKind.LeftHandGrabAnchor : AvatarReferenceKind.RightHandGrabAnchor;

        // whole avatar, first of each kind wins, same walk and tie-break as AvatarIK's grip lookup
        foreach (var point in OwnParts.Components<AvatarReferencePoint>(avatar))
        {
            var slot = point?.Slot;
            if (slot == null || slot.IsDestroyed)
            {
                continue;
            }
            var kind = point!.Kind.Value;
            if (kind == gripKind)
            {
                _gripReference ??= slot;
            }
            else if (kind == toolKind)
            {
                _toolAnchorReference ??= slot;
            }
            else if (kind == grabKind)
            {
                _grabAnchorReference ??= slot;
            }
        }

        // anchors are authored as offsets from the grip. no grip, no frame to read them in, so absent, never guessed
        // against the wrist
        if (_gripReference == null)
        {
            _toolAnchorReference = null;
            _grabAnchorReference = null;
        }
    }

    // aim pose doesn't swing with the hand animation, and on a wand handle the wrist sits 40 degrees below it -xlinka
    private bool AimsWithController => Engine.Current?.InputInterface?.IsVRActive == true;

    private const float AnchorPositionEpsilon = 0.001f;
    private const float AnchorRotationDotFloor = 1f - 1e-6f;

    private void ApplyAvatarAnchor(Slot rigSlot, Slot? anchor, Slot? hand, ref bool applied)
    {
        if (rigSlot.IsDestroyed || Slot == null)
        {
            return;
        }

        var grip = _gripReference;
        if (anchor == null || anchor.IsDestroyed || grip == null || grip.IsDestroyed || hand == null || hand.IsDestroyed)
        {
            // nothing authored for this hand or no hand socket, back to EnsureRig's identity
            // written once on the way out so an avatar with no anchors costs no writes
            if (applied)
            {
                rigSlot.LocalPosition.Value = float3.Zero;
                rigSlot.LocalRotation.Value = floatQ.Identity;
                applied = false;
            }
            return;
        }

        // anchor relative to grip, hung off the hand socket, into this slot. global math so units match the rig slot
        // socket is the grip frame only while AvatarIK's pose node has it. the avatar's own hand object aligns the bone
        // raw
        // GripWorldRotation picks the frame matching the attachment -xlinka
        floatQ gripInverse = grip.GlobalRotation.Inverse;
        float3 relativePosition = gripInverse * (anchor.GlobalPosition - grip.GlobalPosition);
        floatQ relativeRotation = gripInverse * anchor.GlobalRotation;
        floatQ handRotation = GripWorldRotation(hand);
        float3 worldPosition = hand.GlobalPosition + handRotation * relativePosition;
        floatQ worldRotation = (AimsWithController ? Slot.GlobalRotation : handRotation) * relativeRotation;
        float3 localPosition = Slot.GlobalPointToLocal(worldPosition);
        floatQ localRotation = Slot.GlobalRotationToLocal(worldRotation).Normalized;

        if (applied
            && float3.DistanceSquared(rigSlot.LocalPosition.Value, localPosition) <= AnchorPositionEpsilon * AnchorPositionEpsilon
            && MathF.Abs(floatQ.Dot(rigSlot.LocalRotation.Value, localRotation)) >= AnchorRotationDotFloor)
        {
            return;
        }

        rigSlot.LocalPosition.Value = localPosition;
        rigSlot.LocalRotation.Value = localRotation;
        applied = true;
    }

    // indexed by stock number key in ToolActions.ByKey order. an index with no tool PUTS THE CURRENT TOOL AWAY
    // only the equipped item belongs in the holder, EnsureRig equips anything it finds there -xlinka
    private static readonly System.Type?[] ShortcutTools =
    {
        typeof(GlueTool),          // 0
        null,                            // 1  - put the current tool away
        typeof(DevToolItem),             // 2
        typeof(ScriptNodeTool),    // 3  - node graph
        typeof(MaterialTool),      // 4
        typeof(ShapeTool),         // 5
        typeof(LightTool),         // 6
        typeof(MicTool),           // 7  - microphone
        typeof(MeshColliderTool),  // 8
        typeof(MeterTool),         // 9
    };

    private void ProcessToolShortcuts(bool vrActive, bool menuVisible)
    {
        // desktop, primary hand, no menu up. right is the desktop primary, same rule as the menu key
        if (vrActive || menuVisible || Side.Value != Chirality.Right)
            return;

        var input = Engine.Current?.InputInterface;
        var actions = input?.Actions;
        if (input == null || actions == null)
            return;

        // typing must never fire a shortcut, the dash has the keyboard while open and a focused text field has it anywhere
        if (input.IsDashboardOpen || Helio.UI.TextInput.Focused != null || UI.DashWindowPanel.TakesKeys)
            return;

        // acts on the desktop hand's load through the held-object menu's undoable path. selected or hovered isn't held
        if (actions.Editing.DeleteHeld.Pressed && _grabber is { IsHoldingObjects: true })
        {
            var history = OwnParts.Component<UndoManager>(Slot.ActiveUserRoot?.Slot);
            GrabbedObjectContextActions.DestroyGrabbed(_grabber, history);
        }

        // ctrl + D, the held menu's Duplicate without opening it (issue 400). the copy is left where the load is and
        // the hand keeps the original
        if (actions.Editing.DuplicateHeld.Pressed && _grabber is { IsHoldingObjects: true })
        {
            var history = OwnParts.Component<UndoManager>(Slot.ActiveUserRoot?.Slot);
            GrabbedObjectContextActions.DuplicateGrabbed(_grabber, history);
        }

        // the dev tool's inspector the way its menu item opens one, or the node tool's own browser (issue 361) - xlinka
        if (actions.Editing.Inspect.Pressed && World is { } world)
        {
            if (ActiveToolItem.Target is DevToolItem devTool && devTool.IsEquippedInHand(this))
                InspectorContextActions.Open(world, devTool);
            else if (ActiveToolItem.Target is ScriptNodeTool nodeTool)
                nodeTool.ToggleBrowser();
        }

        var tools = actions.Tools.ByKey;
        for (int i = 0; i < ShortcutTools.Length && i < tools.Count; i++)
        {
            if (!tools[i].Pressed)
                continue;

            var toolType = ShortcutTools[i];
            if (toolType == null)
            {
                StashOrUnequipTool();
                continue;
            }

            EquipToolByType(toolType);
        }

        var hand = actions.Interaction(Side.Value);
        if (hand.NextTool.Pressed)
            CycleTool(1);
        else if (hand.PreviousTool.Pressed)
            CycleTool(-1);
    }

    private static readonly int[] ToolCycle = { 2, 3, 4, 5, 6, 9, 0 };

    private void CycleTool(int step)
    {
        var current = ActiveToolItem.Target?.GetType();
        int at = -1;
        for (int i = 0; i < ToolCycle.Length; i++)
        {
            if (current != null && ShortcutTools[ToolCycle[i]] == current)
                at = i;
        }
        int next = at < 0 ? (step > 0 ? 0 : ToolCycle.Length - 1) : at + step;
        if (next < 0 || next >= ToolCycle.Length)
        {
            StashOrUnequipTool();
            return;
        }
        var toolType = ShortcutTools[ToolCycle[next]];
        if (toolType != null)
            EquipToolByType(toolType);
    }

    public void EquipToolByType(System.Type toolType)
    {
        if (!IsUnderLocalUser)
            return;

        if (ActiveToolItem.Target != null && ActiveToolItem.Target.GetType() == toolType)
        {
            StashOrUnequipTool();
            return;
        }

        var item = EquipNewToolItemOfType(toolType, toolType.Name);
        if (item == null)
            Lumora.Core.Logging.Logger.Warn($"HandTool: tool shortcut could not equip {toolType.Name}");
    }

    private ToolItem? EquipNewToolItemOfType(System.Type toolType, string slotName)
    {
        EnsureRig();
        var cache = EnsureToolCache();
        if (cache == null)
            return null;

        var item = _toolHolderSlot?.FindChild(slotName, recursive: false)?.GetComponent(toolType) as ToolItem;
        if (item == null)
        {
            foreach (var child in cache.Children)
            {
                if (child.GetComponent(toolType) is ToolItem cached && !cached.IsDestroyed)
                {
                    item = cached;
                    break;
                }
            }
        }

        // build under the inactive cache too, a denied equip must not leave a visible tool behind
        item ??= cache.AddSlot(slotName).AttachComponent(toolType) as ToolItem;
        if (item == null)
            return null;

        EquipToolItem(item, pulse: true, stashPrevious: true);
        return item;
    }

    private Slot? EnsureToolCache()
    {
        if (!IsUnderLocalUser || Slot == null || Slot.IsRemoved)
            return null;

        _toolCacheSlot = RigSlot(_toolCacheSlot, "Tool Cache", build: true);
        if (_toolCacheSlot != null)
        {
            _toolCacheSlot.ActiveSelf.Value = false;
            _toolCacheSlot.Persistent.Value = false;
        }
        return _toolCacheSlot;
    }

    private void StashOrUnequipTool()
    {
        if (ActiveToolItem.Target == null)
            return;
        EquipToolItem(null, pulse: false, stashPrevious: true);
    }

    // the hand's tool goes back with the user's other tools, same as a shortcut swap
    internal void TakeTool(ToolItem item)
    {
        ForgetGripEquip();
        EquipToolItem(item, pulse: true, stashPrevious: true);
    }

    internal void PutAwayTool(bool stash)
    {
        if (ActiveToolItem.Target != null)
            EquipToolItem(null, pulse: false, stashPrevious: stash);
    }

    public override void OnDestroy()
    {
        UnbindInteractionInput();
        _interactionInput = null;
        ResetInteraction(releaseHeld: true);
        // the published tip pose belongs to this world, the next focused hand republishes on its first frame
        if (IsUnderLocalUser)
        {
            int index = (int)Side.Value;
            if (index >= 0 && index < PublishedTipPose.Length)
            {
                PublishedTipPose[index] = default;
            }
        }
        // restore authored hand pose before rig teardown or avatar replacement inherits the hold offset - xlinka
        if (_wroteHoldPose && _hasRestPose && IsUnderLocalUser)
        {
            var node = _bodyNodeSlot;
            if (node != null && !node.IsDestroyed)
            {
                WriteBodyNode(node, _restLocalPosition, _restLocalRotation);
            }
        }
        _wroteHoldPose = false;
        _holdWeight = 0f;
        // don't pop the item into the world mid-teardown, it goes down with the rig
        _suppressHolderRelease = true;
        EquipToolItem(null);
        base.OnDestroy();
    }

    private bool _suppressHolderRelease;

    private ToolItem? _refusedEquip;

    private void EnsureRig()
    {
        if (Slot == null || Slot.IsRemoved)
        {
            return;
        }

        // only the hands owner builds this, a machine meeting the hand before its rig replicates mints a second
        // others adopt by name. owner status waits on the User<->UserRoot link after a join so next frame retries -xlinka
        bool owner = IsUnderLocalUser;
        // host's own rig is made in the host rig scope (World.EnterHostRigScope), a built rig opens none
        using var hostRig = owner && !RigBuilt ? World?.EnterHostRigScope(Slot) : null;
        _grabberSlot = RigSlot(_grabberSlot, "Grabber", owner);
        _laserSlot = RigSlot(_laserSlot, "Laser", owner);
        _toolHolderSlot = RigSlot(_toolHolderSlot, "Tool Holder", owner);

        if (_grabberSlot != null)
        {
            if (owner && _grabberSlot.GetComponent<SearchStop>() == null)
            {
                _grabberSlot.AttachComponent<SearchStop>();
            }
            _grabber = RigPart(_grabber, _grabberSlot, owner);
        }

        if (_laserSlot != null)
        {
            _laser = RigPart(_laser, _laserSlot, owner);
            if (_laser != null)
            {
                if (owner)
                {
                    _laser.ControllerSide.Value = Side.Value;
                }
                _laser.SetIgnoreRoot(Slot);
            }
        }

        if (_toolHolderSlot == null || !owner)
        {
            return;
        }
        GrabPoseHand.Watch(this);
        if (_toolHolderSlot.GetComponent<GrabGuard>() == null)
        {
            _toolHolderSlot.AttachComponent<GrabGuard>();
        }
        if (_toolHolderSlot.GetComponent<SearchStop>() == null)
        {
            _toolHolderSlot.AttachComponent<SearchStop>();
        }

        if (ActiveToolItem.Target == null)
        {
            var item = _toolHolderSlot.GetComponentInChildren<ToolItem>(includeSelf: false);
            if (item != null)
            {
                EquipToolItem(item, pulse: false);
            }
        }
    }

    private bool RigBuilt => _grabber is { IsDestroyed: false } && _laser is { IsDestroyed: false }
        && _toolHolderSlot is { IsDestroyed: false } && _grabberSlot is { IsDestroyed: false } && _laserSlot is { IsDestroyed: false };

    // the rig slot this hand holds, else the owner's found by name, else a new one when building
    private Slot? RigSlot(Slot? held, string name, bool build)
    {
        if (held != null && !held.IsDestroyed)
        {
            return held;
        }
        return Slot.FindChild(name, recursive: false) ?? (build ? Slot.AddSlot(name) : null);
    }

    private static T? RigPart<T>(T? held, Slot slot, bool build) where T : Component, new()
    {
        if (held != null && !held.IsDestroyed && ReferenceEquals(held.Slot, slot))
        {
            return held;
        }
        return slot.GetComponent<T>() ?? (build ? slot.AttachComponent<T>() : null);
    }

    // asked for so it stays, a tool the grip took up and then equipped this way is no longer handed back on letting go
    public void EquipToolItem(ToolItem? item)
    {
        ForgetGripEquip();
        EquipToolItem(item, pulse: true);
    }

    // pulse = haptic when a tool goes into the hand, not for the rigs own tool re-taken at start
    // putUnder = where a let-go tool goes, if it still exists and isnt a users body
    private void EquipToolItem(ToolItem? item, bool pulse, bool stashPrevious = false, bool popOff = true, Slot? putUnder = null)
    {
        var previous = ActiveToolItem.Target;
        if (ReferenceEquals(previous, item))
        {
            return;
        }

        // putting a tool DOWN is never gated, a role that loses ToolUse mid-session must still be able to let go
        // EnsureRig re-offers the holder's item every frame, log the refusal once per item or the console floods -xlinka
        if (item != null && !item.AllowsEquip(World?.LocalUser))
        {
            if (!ReferenceEquals(_refusedEquip, item))
            {
                _refusedEquip = item;
                Logging.Logger.Log($"{item.GetType().Name} not equipped: tools are not available to you in this world.");
            }
            // explicit request so show the refusal. the rigs own re-offer stays silent
            if (pulse)
                ToolNotice.Refused(World, item.EquipName.Value);
            return;
        }
        _refusedEquip = null;

        // tool in another users hand or holder, refuse up front, touch nothing till it can all succeed
        // a partial take (parent, equip link refused) points this hand at a fucking phantom only deleting the tool clears
        if (item?.Slot is { } itemSlot && itemSlot.ActiveUser is { } holder && !ReferenceEquals(holder, World?.LocalUser)
            && !itemSlot.ParentSlotRef.IsWriteAllowedQuietly())
        {
            if (pulse)
            {
                string owner = UI.SessionPermissionsPanel.DisplayName(holder);
                ToolNotice.Say(World, UI.EditConsentLocale.RefusedTitle(owner).Resolve(), UI.EditConsentLocale.RefusedText(owner).Resolve());
            }
            return;
        }

        if (previous != null)
        {
            // a held trigger must stop driving the tool as soon as it's put away
            if (ReferenceEquals(_activePrimaryToolItem, previous))
            {
                _activePrimaryToolItem = null;
                previous.OnPrimaryRelease();
            }
            if (ReferenceEquals(_activeSecondaryToolItem, previous))
            {
                _activeSecondaryToolItem = null;
                previous.OnSecondaryRelease();
            }
            previous.OnUnequipped();
            previous.SetActiveTool(null);
            ReleaseFromHolder(previous, stashPrevious, popOff, putUnder);
            ForgetGripEquip();
        }

        ActiveToolItem.Target = item!;
        if (item != null)
        {
            item.SetActiveTool(this);
            item.OnEquipped();
            DockInHolder(item);
            if (pulse)
                Haptics.Pulse(Slot?.ActiveUser, Side.Value, TouchHaptics.Medium);
        }
    }

    // move the equipped item into the Tool Holder, the equip link alone moves nothing so a world tool would stay put
    // no-op for items already in the holder like the rigs default tool -xlinka
    private void DockInHolder(ToolItem item)
    {
        var itemSlot = item?.Slot;
        if (itemSlot == null || itemSlot.IsDestroyed)
            return;
        EnsureRig();
        if (_toolHolderSlot == null || itemSlot == _toolHolderSlot || itemSlot.IsDescendantOf(_toolHolderSlot))
            return;

        // release before reparenting or the grabber keeps a stale ref
        var grabbable = itemSlot.GetComponent<Grabbable>();
        if (grabbable != null && grabbable.IsGrabbed)
            grabbable.Grabber?.Release(grabbable);

        itemSlot.SetParent(_toolHolderSlot, preserveGlobalTransform: false);
        itemSlot.LocalPosition.Value = float3.Zero;
        itemSlot.LocalRotation.Value = floatQ.Identity;
        // hand-sized on every pick up. dropped it keeps its world size, which must not come back as its own scale
        // or each pick up at a small size shrinks it again -xlinka
        itemSlot.LocalScale.Value = float3.One;
    }

    // unequip must move the item out of the Tool Holder or EnsureRig's auto-equip finds it next update, snaps it back
    // ffs
    // shortcuts put it away, explicit world-tool unequips drop it just off the hand
    private void ReleaseFromHolder(ToolItem item, bool stash, bool popOff, Slot? putUnder)
    {
        if (_suppressHolderRelease)
            return;
        var itemSlot = item?.Slot;
        if (itemSlot == null || itemSlot.IsDestroyed || _toolHolderSlot == null)
            return;
        if (itemSlot != _toolHolderSlot && !itemSlot.IsDescendantOf(_toolHolderSlot))
            return;

        if (stash && EnsureToolCache() is { } cache)
        {
            itemSlot.SetParent(cache, preserveGlobalTransform: false);
            return;
        }

        var userRootSlot = Slot?.ActiveUserRoot?.Slot;
        var newParent = putUnder is { IsDestroyed: false } under && under.ActiveUserRoot == null && !under.IsDescendantOf(itemSlot)
            ? under
            : userRootSlot?.Parent ?? World?.RootSlot;
        if (newParent == null || newParent.IsDestroyed)
            return;

        itemSlot.SetParent(newParent, preserveGlobalTransform: true);
        // pop it off the hand a little so it isn't left intersecting the grip
        if (popOff && Slot != null)
        {
            itemSlot.GlobalPosition += Slot.Forward * 0.05f;
        }
    }

    public T EquipNewToolItem<T>(string slotName) where T : ToolItem, new()
    {
        return EquipNewToolItemOfType(typeof(T), slotName) as T
            ?? throw new InvalidOperationException("Cannot create a tool without a local hand rig.");
    }

    private ToolItem? GetUsableToolItem()
    {
        var toolItem = ActiveToolItem.Target;
        if (toolItem == null || !toolItem.Enabled.Value || toolItem.IsDestroyed)
        {
            return null;
        }

        if (IsHoldingObjects && !toolItem.CanUseWhenHolding)
        {
            return null;
        }

        // rechecked at press not just equip, role or world lock can change while held
        // right lost = press is a no-op, the handler never runs
        if (!toolItem.AllowsEquip(World?.LocalUser))
        {
            return null;
        }

        return toolItem;
    }

    private void SampleInput(InteractionBeam laser)
    {
        bool claimed = Engine.Current?.InputInterface?.IsHandClaimed(Side.Value) == true;
        // a captured trigger only presses this hand's own menu, the way out of the capture
        _triggerCaptured = OwnInputState()?.TriggerCaptured == true && !IsContextMenuOpenByThisHand();
        bool primaryRaw = ReadPrimaryPressed(laser);
        if (_triggerCaptured)
            _primaryHeldOff = true;
        else if (!primaryRaw)
            _primaryHeldOff = false;
        _primaryHeld = !claimed && !_primaryHeldOff && primaryRaw;
        _secondaryHeld = !claimed && ReadSecondaryPressed(laser);
        _gripHeld = ReadGripPressed(laser);
        var input = Engine.Current?.InputInterface;
        if (_resumeDesktopGrip && input?.IsVRActive == false && input.Actions?.Interaction(Side.Value).Grab is { } grab)
        {
            // the dash gates the action until release, only continue a carry that was already held -xlinka
            _gripHeld = input.Actions.ReadHeldIgnoringGates(grab);
            if (!_gripHeld || grab.Held)
                _resumeDesktopGrip = false;
        }
    }

    // tool reads the raw action in the press handlers below, so it stands down here or a dash click fires it -xlinka
    private bool DashOwnsThisHand()
        => Engine.Current?.InputInterface?.IsUserspaceLaserActive(Side.Value) == true;

    // true when this frames click or grip was used in this world, for other code on the same button. still true when
    // the target closed or was destroyed by the press - xlinka
    private bool TookPress(Chirality side, bool grip)
    {
        if (side != Side.Value || IsDestroyed || !Enabled.Value || !Slot.IsActive || !IsUnderLocalUser || World.Focus != World.WorldFocus.Focused)
            return false;
        if (_menuOpenAtCast || IsContextMenuOpenByThisHand() || DashOwnsThisHand() || IsHoldingObjectsWithLaser)
            return true;
        if (grip ? IsHoldingObjects : _pressTakenByHeld)
            return true;
        if (_laser is not { IsDestroyed: false, CurrentTarget: { } target } laser)
            return false;
        bool presses = target switch
        {
            Component { IsDestroyed: true } or Component { Slot: not { IsActive: true } } => true,
            Helio.UI.Canvas canvas => canvas.HasControlUnder(laser),
            // most touch controls only work with a fingertip, the beam ignores those
            TouchControl control => control.AcceptsRemote,
            ILaserPointerTarget => true,
            IGrabbable => false,
            _ => target.GetInteractionDescription(laser).Cursor != LaserCursor.Disabled,
        };
        return presses || CanPickUp(target, laser.CurrentHitSlot);
    }

    // a grabbable under the beam, but not the vehicle the user sits in or its cockpit blocks the guns
    private bool CanPickUp(IInteractionTarget target, Slot? hitSlot)
        => _grabber != null && FindBestGrabbable(_grabber, target, hitSlot) is Component { Slot: { } at }
            && FindUserRootSlot() is { } body && !body.IsDescendantOf(at);

    private void ProcessPrimary(InteractionBeam laser, ReferenceGrip? heldSlot)
    {
        // edge tracking still advances so a press that began on the dash stays spent when the hand leaves it
        // a tool press or handle drag that began in the world lets go, never keeps running under the dash -xlinka
        if (DashOwnsThisHand())
        {
            if (_activePrimaryToolItem != null)
            {
                _activePrimaryToolItem.OnPrimaryRelease();
                _activePrimaryToolItem = null;
            }
            _prevPrimaryHeld = _primaryHeld;
            return;
        }

        // menu press only, the chain below would activate a held card first and Destroy finds an empty hand -xlinka
        if (_primaryHeld && !_prevPrimaryHeld && (_menuOpenAtCast || IsContextMenuOpenByThisHand()))
        {
            _prevPrimaryHeld = _primaryHeld;
            return;
        }

        if (_primaryHeld && !_prevPrimaryHeld && TryEyedropperPress(laser))
        {
            _prevPrimaryHeld = _primaryHeld;
            return;
        }

        // headset beam carry: what the press does to the load waits for the trigger's click and reads the stick there,
        // so stick and trigger go in either order. a half pull that never clicks does nothing to the load -xlinka
        bool carryOnClick = _primaryHeld && !_prevPrimaryHeld && IsHoldingObjectsWithLaser
            && LaserCarry.AlignWaitsForClick(Engine.Current?.InputInterface, Side.Value);

        if (_primaryHeld && !_prevPrimaryHeld && IsHoldingObjectsWithLaser
            && LaserCarry.TurnsHeld(Engine.Current?.InputInterface, Side.Value))
        {
            _pressTakenByHeld = false;
            _carryOnClick = carryOnClick;
            if (!_carryOnClick)
                ProcessAlignPress(laser);
            laser.ResetLaserTimeout();
            _prevPrimaryHeld = _primaryHeld;
            return;
        }

        if (_primaryHeld && !_prevPrimaryHeld && heldSlot != null)
        {
            _carryOnClick = carryOnClick;
            if (!_carryOnClick)
                PressHeldCard(laser, heldSlot);
            laser.ResetLaserTimeout();
            _prevPrimaryHeld = _primaryHeld;
            return;
        }

        if (_primaryHeld && !_prevPrimaryHeld)
        {
            _pressTakenByHeld = false;
            var toolItem = GetUsableToolItem();
            if (toolItem != null && toolItem.OnPrimaryPress())
            {
                _activePrimaryToolItem = toolItem;
            }
            else if (IsHoldingObjectsWithLaser)
            {
                _carryOnClick = carryOnClick;
                if (!_carryOnClick)
                    PressCarry(laser);
            }
            // in the hand, what it holds takes the pull before whatever the beam is on, a panel under the beam already
            // had it -xlinka
            else if (IsHoldingObjects && laser.CurrentPointerTarget == null && TryActivateHeldObject())
            {
                _pressTakenByHeld = true;
                laser.ResetLaserTimeout();
            }
            else if (laser.CurrentTarget != null && laser.CurrentPointerTarget == null)
            {
                laser.CurrentRayTarget?.NotifyActivated(laser.CurrentHitPoint);
                laser.NotifyActivatedByTool(laser.CurrentTarget, laser.CurrentHitPoint);
                laser.ResetLaserTimeout();
            }
            else if (laser.CurrentTarget != null)
            {
                // a press on a panel keeps the beam up
                laser.ResetLaserTimeout();
            }
            else
            {
                if (laser.LaserActive && laser.LocalLaserTimeout > 0f)
                    laser.ClearLaserTimeout();
                else
                    laser.ResetLaserTimeout();
            }
        }
        else if (_primaryHeld && _activePrimaryToolItem != null)
        {
            _activePrimaryToolItem.OnPrimaryHold();
        }
        else if (_primaryHeld && !IsHoldingObjectsWithLaser && !_pressTakenByHeld && laser.CurrentTarget is { } deepTarget && laser.CurrentPointerTarget == null
            && !_menuOpenAtCast && !IsContextMenuOpenByThisHand() && EyedropperFor(laser) == null && ReadPrimaryDeepPressed(laser))
        {
            // part-way trigger squeezed to full is its own press on what the beam hits now. bare world targets only,
            // an equipped tool keeps the plain press so holds and strokes never split -xlinka
            laser.CurrentRayTarget?.NotifyActivated(laser.CurrentHitPoint);
            laser.NotifyActivatedByTool(deepTarget, laser.CurrentHitPoint);
            laser.ResetLaserTimeout();
        }
        else if (!_primaryHeld && _prevPrimaryHeld && _activePrimaryToolItem != null)
        {
            _activePrimaryToolItem.OnPrimaryRelease();
            _activePrimaryToolItem = null;
        }

        if (_carryOnClick && (!_primaryHeld || !IsHoldingObjectsWithLaser))
        {
            _carryOnClick = false;
        }
        else if (_carryOnClick && ReadPrimaryDeepHeld(laser))
        {
            _carryOnClick = false;
            if (LaserCarry.TurnsHeld(Engine.Current?.InputInterface, Side.Value))
                ProcessAlignPress(laser);
            else if (heldSlot != null)
                PressHeldCard(laser, heldSlot);
            else
                PressCarry(laser);
        }

        _prevPrimaryHeld = _primaryHeld;
    }

    // a field's card under the dev tool drops on the field it's over or opens what it points at, the rest of this
    // pull is spent
    private void PressHeldCard(InteractionBeam laser, ReferenceGrip heldSlot)
    {
        _primaryHeldOff = true;
        _pressTakenByHeld = true;
        if (TryDropProxyOnUI(laser, pastLoad: true) || _cardTurnedDown)
            return;
        if (IsHoldingObjectsWithLaser && CarriesCrookedAction(laser))
            ProcessAlignPress(laser, toggles: false);
        else
            HeldSlotInspector.Open(this, heldSlot);
    }

    // try the receiver before the held action so activation cannot consume an unassigned card
    // keep refused cards held instead of replacing the panel showing the refusal - xlinka
    private void PressCarry(InteractionBeam laser)
    {
        if (TryDropProxyOnUI(laser, pastLoad: true) || _cardTurnedDown)
            return;
        if (CarriesCrookedAction(laser))
            ProcessAlignPress(laser, toggles: false);
        else if (!TryActivateHeldObject())
            ProcessAlignPress(laser);
    }

    // a crooked load with its own press comes upright on the press and the next one uses it, or a card that opens on
    // every press can never be lined up. the camera keeps the hand for its shutter so it never gets here, tilting it
    // is how it aims -xlinka
    private bool CarriesCrookedAction(InteractionBeam laser)
    {
        if (_grabber == null)
            return false;
        // the holder rode the hand since the late pass levelled it, level it again or the wrist's wobble reads as tilt
        if (_grabber.HolderSlot is { IsRemoved: false } holder)
            UpdateHolderRotation(laser, holder);
        float3 rootUp = FindUserRootSlot()?.Up ?? float3.Up;
        bool vr = Engine.Current?.InputInterface?.IsVRActive == true;
        foreach (var grabbable in _grabber.GrabbedObjects)
        {
            if (grabbable is not Component { IsDestroyed: false, Slot: { IsRemoved: false } slot } component || !HasHeldAction(slot))
                continue;
            var placed = HeldPlace(component);
            if (!_straightener.Keeps(placed) && LaserCarry.Tilt(placed, rootUp, ownUp: !vr && IsPanel(placed)) > LaserCarry.StraightTolerance)
                return true;
        }
        return false;
    }

    private static bool HasHeldAction(Slot slot)
    {
        foreach (var activatable in slot.GetComponentsImplementing<IHeldActivatable>())
        {
            if (activatable is not Component c || (c.Enabled.Value && !c.IsDestroyed))
                return true;
        }
        return false;
    }

    // armed = next world press samples and stops, no tool, held object or canvas under the pointer (see uiPress)
    // exception on both paths is the armed panels own surface or Cancel, Save and Pick cant be clicked -xlinka
    private static ColorPickerPanel? EyedropperFor(InteractionBeam laser)
    {
        var sampler = ColorPickerPanel.ActiveSampler;
        if (sampler == null || sampler.IsDestroyed || !sampler.IsSampling)
        {
            return null;
        }

        var hitSlot = laser.CurrentHitSlot;
        var panelSlot = sampler.Slot;
        if (hitSlot != null && panelSlot != null && !panelSlot.IsDestroyed
            && (ReferenceEquals(hitSlot, panelSlot) || hitSlot.IsDescendantOf(panelSlot)))
        {
            return null;
        }
        return sampler;
    }

    // a miss leaves the picker's value but still ends the mode, staying armed after a press that did nothing looks broken
    private static bool TryEyedropperPress(InteractionBeam laser)
    {
        if (EyedropperFor(laser) is not { } sampler)
        {
            return false;
        }

        // interaction hits skip plain scenery, laser keeps its colliders slot and point. pixel fallback = no collider -xlinka
        var hitSlot = laser.CurrentHitSlot ?? laser.CurrentColliderHitSlot;
        float3 point = laser.CurrentHitSlot != null ? laser.CurrentHitPoint
            : laser.CurrentColliderHitSlot != null ? laser.CurrentColliderHitPoint
            : laser.HasAimPoint ? laser.AimPoint : laser.CurrentHitPoint;

        if (ColorSampling.TrySample(hitSlot, point, out var sampled))
        {
            sampler.ApplySampledColor(sampled);
        }
        sampler.DisarmSampling();
        return true;
    }

    private static bool TryCancelEyedropper()
    {
        var sampler = ColorPickerPanel.ActiveSampler;
        if (sampler == null || sampler.IsDestroyed || !sampler.IsSampling)
        {
            return false;
        }
        sampler.DisarmSampling();
        return true;
    }

    // snapshot the hold list first, a claimer may pull itself out of the hand mid-iteration -xlinka
    private bool TryActivateHeldObject()
    {
        if (_grabber == null)
            return false;

        var held = new List<IGrabbable>(_grabber.GrabbedObjects);
        foreach (var grabbable in held)
        {
            if (grabbable is not Component component || component.Slot == null || component.IsDestroyed)
                continue;
            foreach (var activatable in component.Slot.GetComponentsImplementing<IHeldActivatable>())
            {
                if (activatable is Component c && (!c.Enabled.Value || c.IsDestroyed))
                    continue;
                if (activatable.OnHeldActivate(_grabber))
                    return true;
            }
        }
        return false;
    }

    private void ProcessSelection(InteractionBeam laser)
    {
        var input = Engine.Current?.InputInterface;
        if (input?.IsVRActive != true || IsHoldingObjects || IsScalingObjects || _triggerCaptured || DashOwnsThisHand()
            || _menuOpenAtCast || IsContextMenuOpenByThisHand() || input.Actions?.Interaction(Side.Value).ContextMenu.Pressed == true)
            return;
        if (input.Actions?.Interaction(Side.Value).Select.Pressed == true
            && GetUsableToolItem() is DevToolItem dev && dev.IsEquippedInHand(this))
            dev.SelectTarget();
    }

    private void ProcessSecondary(InteractionBeam laser)
    {
        // saved bindings can overlap so the menu has to win over secondary input - xlinka
        if (DashOwnsThisHand() || _menuOpenAtCast || IsContextMenuOpenByThisHand()
            || Engine.Current?.InputInterface?.Actions?.Interaction(Side.Value).ContextMenu.Pressed == true)
        {
            if (_activeSecondaryToolItem != null)
            {
                _activeSecondaryToolItem.OnSecondaryRelease();
                _activeSecondaryToolItem = null;
            }
            _prevSecondaryHeld = _secondaryHeld;
            return;
        }

        if (_secondaryHeld && !_prevSecondaryHeld)
        {
            if (TryCancelEyedropper())
            {
                _prevSecondaryHeld = _secondaryHeld;
                return;
            }

            var toolItem = GetUsableToolItem();
            if (toolItem != null && toolItem.UsesSecondary && toolItem.OnSecondaryPress())
            {
                _activeSecondaryToolItem = toolItem;
            }
        }
        else if (_secondaryHeld && _activeSecondaryToolItem != null)
        {
            _activeSecondaryToolItem.OnSecondaryHold();
        }
        else if (!_secondaryHeld && _prevSecondaryHeld && _activeSecondaryToolItem != null)
        {
            _activeSecondaryToolItem.OnSecondaryRelease();
            _activeSecondaryToolItem = null;
        }

        _prevSecondaryHeld = _secondaryHeld;
    }

    // PINCH BY A SEEN HAND
    // a hand the runtime tracks itself, no controller in it and no hand profile gripping for it
    // a firm pinch takes the nearest thing at the pinching fingers and letting the pinch go lets it go -xlinka
    private const float SeenPinchReach = 0.02f;
    private bool _seenPinch;
    private bool _seenPinchTook;

    private void ProcessSeenPinch()
    {
        var input = Engine.Current?.InputInterface;
        var hand = input?.GetHand(Side.Value);
        bool pinch = input != null && input.IsVRActive && hand != null && hand.PinchGrab && !_gripHeld && !ProfileGrips(input);
        if (pinch && !_seenPinch && _grabber != null && !IsHoldingObjects && !IsContextMenuOpenByThisHand())
        {
            var local = hand!.RootPosition + hand.RootRotation * hand.PinchPoint;
            var space = hand.Palm.TrackingSpace;
            var point = space != null ? space.Transform(local) : local;
            float scale = Slot?.ActiveUserRoot?.GlobalScale ?? 1f;
            _seenPinchTook = _grabber.TryGrabNearest(point, SeenPinchReach * (scale > 0.0001f ? scale : 1f), out _);
        }
        else if (!pinch && _seenPinch && _seenPinchTook)
        {
            _seenPinchTook = false;
            _grabber?.ReleaseAll();
        }
        _seenPinch = pinch;
    }

    // the hand profile already gives a seen hand its grip
    private bool ProfileGrips(InputInterface input)
        => ControllerSample.ProfileOf(input, Side.Value == Chirality.Right).Contains("hand_interaction", StringComparison.OrdinalIgnoreCase);

    private HandTool? OtherHand()
    {
        var root = FindUserRootSlot();
        if (root == null)
            return null;
        foreach (var hand in OwnParts.Components<HandTool>(root))
        {
            if (!ReferenceEquals(hand, this) && hand.Side.Value != Side.Value && !hand.IsDestroyed)
                return hand;
        }
        return null;
    }

    private void ToggleContextMenu(InteractionBeam laser)
    {
        var menu = FindContextMenu();
        if (menu == null)
            return;

        menu.Toggle(new UI.ContextMenuContext
        {
            Pointer = _laserSlot ?? Slot,
            Target = laser?.CurrentHitSlot,
            Side = Side.Value,
            Grabber = IsHoldingObjects ? _grabber : null,
        });
    }

    // accumulated mouse deflection (yaw, pitch radians) steering the laser while the desktop menu freezes the camera
    // same signs as the camera, mouse right = look right, mouse up = look up
    private float2 _menuAim;
    private const float MenuAimRadiansPerScreen = 1.5f;
    private const float MenuAimMaxRadians = 0.85f;

    private void UpdateDesktopMenuAim(bool active)
    {
        if (_laser == null)
            return;

        if (!active)
        {
            if (_menuAim != float2.Zero)
            {
                _menuAim = float2.Zero;
                _laser.SetDesktopAimOffset(float2.Zero);
            }
            return;
        }

        var mouse = Engine.Current?.InputInterface?.Mouse;
        if (mouse == null)
            return;

        var d = mouse.DirectDelta.Value;
        _menuAim = new float2(
            System.Math.Clamp(_menuAim.x - d.x * MenuAimRadiansPerScreen, -MenuAimMaxRadians, MenuAimMaxRadians),
            System.Math.Clamp(_menuAim.y - d.y * MenuAimRadiansPerScreen, -MenuAimMaxRadians, MenuAimMaxRadians));
        _laser.SetDesktopAimOffset(_menuAim);
    }

    private void ProcessMenuKey(InteractionBeam laser)
    {
        var input = Engine.Current?.InputInterface;
        if (input == null || (!input.IsVRActive && Side.Value != Chirality.Right)
            || input.IsHandClaimed(Side.Value) || DashOwnsThisHand())
        {
            return;
        }

        if (input.Actions?.Interaction(Side.Value).ContextMenu.Pressed == true)
        {
            if (TryCancelEyedropper())
                return;
            ToggleContextMenu(laser);
        }
        // the pad's back closes the radial menu like it backs out of the dash
        else if (!input.IsVRActive && input.Actions?.Menu.Back.Pressed == true && IsContextMenuOpenByThisHand())
        {
            FindContextMenu()?.Close();
        }
    }

    private UI.ContextMenuSystem? _contextMenu;

    private UI.ContextMenuSystem? FindContextMenu()
    {
        if (_contextMenu == null || _contextMenu.IsDestroyed)
            _contextMenu = Slot?.ActiveUserRoot is { Slot: not null } root ? root.ContextMenu : null;
        return _contextMenu;
    }

    private bool IsContextMenuOpenByThisHand()
    {
        // resolve dont read the cache, a confirm menu from elsewhere skips ToggleContextMenu, unfilled reads as no
        // menu
        // then the laser keeps world aim and the prompt cant be clicked -xlinka
        var menu = FindContextMenu();
        if (menu == null || menu.IsDestroyed || !menu.IsShown)
            return false;
        return menu.CurrentContext?.Side == Side.Value;
    }

    private void ProcessGrip(InteractionBeam laser, float delta)
    {
        // grip release must not drop the held object while the menu is open, or Destroy/Duplicate act on an empty hand
        // release edge runs after the menu closes
        if (IsContextMenuOpenByThisHand())
            return;

        // a grip the dash pointer owns goes to the dash like a press, a world panel behind it takes nothing -xlinka
        if (_gripHeld && !_prevGripHeld && DashOwnsThisHand())
        {
            _gripTakenElsewhere = true;
        }
        else if (_gripHeld && !_prevGripHeld)
        {
            var card = TryPullProxyFromUI(laser);
            if (card != null)
            {
                TryGrabCurrentTarget(laser, card);
            }
            else if (!TryTouchGrab())
            {
                TryGrabCurrentTarget(laser);
            }
        }
        else if (!_gripHeld && _prevGripHeld)
        {
            _gripTakenElsewhere = false;
            // releasing over a UI row that takes references consumes the card before the release puts anything back
            // in the world -xlinka
            TryDropProxyOnUI(laser);
            // the hand has moved this frame and the late write never comes, the load would leave with the hands whole turn -xlinka
            if (IsHoldingObjectsWithLaser && !_desktopCarryPaused && _grabber?.HolderSlot is { IsRemoved: false } holder)
            {
                WriteHolderPose(laser, holder, delta);
            }
            HandBackGripEquipped();
            if (!PassLoadToStretchingHand())
            {
                _grabber?.ReleaseAll();
            }
            ResetInteraction(releaseHeld: false);
        }

        _prevGripHeld = _gripHeld;
    }

    // handoff preserves scale and pose without release, throw or grab events because the load stays held - xlinka
    private bool PassLoadToStretchingHand()
    {
        if (_grabber == null || !_grabber.IsHoldingObjects || OtherHand() is not { } heir || !heir.StretchesOnBeam(_grabber))
        {
            return false;
        }

        var load = new List<IGrabbable>(_grabber.GrabbedObjects);
        var moves = new List<GrabMoveUndo?>(load.Count);
        foreach (var item in load)
        {
            moves.Add(item is Grabbable grabbable ? grabbable.TakeMoveUndo() : null);
        }
        foreach (var item in load)
        {
            _grabber.ReleaseQuietly(item);
        }
        _grabber.ReleaseAll();
        Haptics.Pulse(Slot?.ActiveUser, Side.Value, TouchHaptics.Light);
        heir.CarryOn(load, moves);
        return true;
    }

    // ends the beam on the held item and not at its free length
    private void MarkHeldSpot(InteractionBeam laser, bool carrying)
    {
        if (_grabber != null)
            _grabber.BeamLength = carrying ? _laserGrabDistance : 0f;
        if (carrying && IsScalingObjects)
        {
            laser.SetHoldMark(_stretchSpot, _stretchSpotLocal);
            return;
        }
        if (carrying && _grabber?.GrabbedObjects is { Count: > 0 } held && held[0] is Grabbable { HeldWithPhysics.Value: true } item
            && item.PullOf(_grabber) is { } pull)
        {
            laser.SetHoldMark(item.Slot, pull.Point.Value);
            return;
        }
        laser.SetHoldMark(null, _stretchSpotLocal);
    }

    private bool StretchesOnBeam(Grabber partner)
        => _isHoldingWithLaser && _gripHeld && _grabber is { } own && ReferenceEquals(own.ScaleReference, partner);

    // the move undo started at the first grab carries over so the whole two-hand carry is one step
    private void CarryOn(List<IGrabbable> load, List<GrabMoveUndo?> moves)
    {
        if (_grabber == null)
        {
            return;
        }

        _grabber.EndScaleReference();
        _stretchSpot = null;
        for (int i = 0; i < load.Count; i++)
        {
            var item = load[i];
            if (item is Component { IsDestroyed: false } && !item.IsGrabbed && _grabber.TryGrab(item, out var held, quiet: true)
                && held is Grabbable grabbable)
            {
                grabbable.CarryMoveUndo(moves[i]);
            }
        }
        if (_grabber.HolderSlot is { IsRemoved: false } holder)
        {
            RememberCarryPose(holder);
        }
    }

    private void TryGrabCurrentTarget(InteractionBeam laser, IGrabbable? pulled = null)
    {
        if (_grabber == null)
        {
            return;
        }

        // a UI row offering a reference card beats grabbing the panel, grip a member row to pull the card, grip the
        // frame to move the window -xlinka
        pulled ??= TryPullProxyFromUI(laser);
        var grabbable = pulled ?? FindBestGrabbable(_grabber, laser.CurrentTarget, laser.CurrentHitSlot);
        if (grabbable == null)
        {
            return;
        }

        var holder = _grabber.HolderSlot;
        if (holder == null)
        {
            return;
        }

        _holdSpace = laser.HoldSpace;
        _laserGrabDistance = MathF.Max(MinLaserHoldDistance, laser.MeasureHoldDistance(laser.CurrentHitPoint));
        _menuPushActive = false;
        _holderAxisOffset = 0f;
        _holderRotationOffset = floatQ.Identity;
        _originalTwistOffset = TwistAngle(laser);
        RotationMode.Value = BeamRotationMode.AxisY;

        holder.GlobalPosition = laser.CurrentHitPoint;
        holder.GlobalScale = float3.One;
        UpdateHolderRotation(laser, holder);

        if (!_grabber.TryGrab(grabbable, out var held) || held == null)
        {
            return;
        }

        if (pulled == null && IsCard(held))
        {
            ((Component)held).Slot.GlobalPosition = holder.GlobalPosition;
        }

        _isHoldingWithLaser = true;
        _stretchSpot = _grabber.IsScaling ? laser.CurrentHitSlot : null;
        if (_stretchSpot != null)
        {
            _stretchSpotLocal = _stretchSpot.GlobalPointToLocal(laser.CurrentHitPoint);
        }
        RememberCarryPose(holder);
        GrabCompanions(held);
    }

    private void GrabCompanions(IGrabbable grabbed)
    {
        if (_grabber == null || _grabber.IsScaling || ActiveToolItem.Target is not { IsDestroyed: false } tool || !tool.Enabled.Value
            || !tool.AllowsEquip(World?.LocalUser) || tool.GrabCompanions(_grabber, grabbed) is not { } companions)
        {
            return;
        }

        foreach (var companion in companions)
        {
            if (companion != null && !ReferenceEquals(companion, grabbed))
            {
                _grabber.TryGrab(companion);
            }
        }
    }

    // interactable hit test cant see labels or plain containers so resolve the exact row under the pointer -xlinka
    private IGrabbable? TryPullProxyFromUI(InteractionBeam laser)
    {
        // from a panel's back the grip takes the panel, never a card off a row on it
        if (_grabber == null || laser.CurrentTarget is not Helio.UI.Canvas canvas || canvas.Slot == null
            || !canvas.FacesRay(laser.CastDirection))
        {
            return null;
        }
        if (!canvas.TryResolveUISlot(laser.CastOrigin, laser.CastDirection, out var uiSlot, out var worldPoint) || uiSlot == null)
        {
            return null;
        }
        var source = FindUIBehavior<IGripSource>(uiSlot, canvas.Slot);
        return source?.TryCreateProxy(_grabber, CardStart(canvas.Slot, worldPoint, laser.CastOrigin));
    }

    // a card pulled off a panel starts in front of it, straight out toward the pointer so it still sits over the row
    // on the panels own plane it z-fights the panel to shit, rows drawn after it paint over it -xlinka
    private const float CardLift = 0.03f;

    private float3 CardStart(Slot panel, float3 point, float3 pointer)
    {
        var normal = panel.Forward;
        float toward = float3.Dot(pointer - point, normal);
        if (toward < 0f)
        {
            normal = -normal;
            toward = -toward;
        }
        float scale = Slot?.ActiveUserRoot?.GlobalScale ?? 1f;
        return point + normal * MathF.Min(CardLift * scale, toward * 0.5f);
    }

    private bool _cardTurnedDown;

    // a pulled card or value card, only useful on a field
    // an imported item standing for a clip is a normal object, letting go of it over a far panel just puts it down
    private bool CarriesCard()
    {
        if (_grabber == null)
        {
            return false;
        }
        var held = _grabber.GrabbedObjects;
        for (int i = 0; i < held.Count; i++)
        {
            if (IsCard(held[i]))
            {
                return true;
            }
        }
        return false;
    }

    private static bool IsCard(IGrabbable item) => item is Component { Slot: { } slot } && (slot.GetComponent<ReferenceGrip>() is { Temporary.Value: true } || slot.GetComponent<ValueGrip>() != null);

    // use the cursor cast ray rather than the hand origin under external cameras
    // pastLoad permits reaching the field behind the carried card - xlinka
    private bool TryDropProxyOnUI(InteractionBeam laser, bool pastLoad = false)
    {
        _cardTurnedDown = false;
        if (_grabber == null || !_grabber.IsHoldingObjects)
        {
            return false;
        }
        var canvas = laser.CurrentTarget as Helio.UI.Canvas;
        if ((canvas == null && pastLoad) || (laser.CurrentTarget is Component { Slot: { } hitSlot } && IsUnderHeld(hitSlot)))
        {
            canvas = laser.NearestPanelOnBeam();
            if (canvas?.Slot != null && IsUnderHeld(canvas.Slot))
            {
                canvas = null;
            }
        }
        if (canvas?.Slot == null || !canvas.FacesRay(laser.CastDirection))
        {
            return false;
        }
        if (!canvas.TryResolveUISlot(laser.CastOrigin, laser.CastDirection, out var uiSlot, out _) || uiSlot == null)
        {
            return false;
        }
        var receiver = FindUIBehavior<IGripReceiver>(uiSlot, canvas.Slot) ?? RowEditorAt(uiSlot, canvas.Slot);
        // snapshot the hold list, a receiver consumes its card by releasing and destroying it and mutates the
        // grabbers list mid-call -xlinka
        if (receiver == null)
        {
            return false;
        }
        var held = new List<IGrabbable>(_grabber.GrabbedObjects);
        bool card = CarriesCard();
        if (held.Count > 0 && receiver.TryReceiveProxy(held, _grabber))
        {
            return true;
        }
        _cardTurnedDown = card;
        return false;
    }

    // a member row counts as one field for a drop, label and chip sit beside the editor not in it
    private static IGripReceiver? RowEditorAt(Slot start, Slot canvasRoot)
        => FindUIBehavior<MemberStateTint>(start, canvasRoot)?.Slot.GetComponentInChildren<EditorRow>();

    // a panel that's part of something in this hand is the load, not a drop target
    private bool IsUnderHeld(Slot slot)
    {
        if (_grabber == null)
        {
            return false;
        }
        foreach (var item in _grabber.GrabbedObjects)
        {
            if (item is Component { Slot: { } heldSlot } && (ReferenceEquals(slot, heldSlot) || slot.IsDescendantOf(heldSlot)))
            {
                return true;
            }
        }
        return false;
    }

    private static T? FindUIBehavior<T>(Slot start, Slot canvasRoot) where T : class
    {
        for (var current = start; current != null; current = current.Parent)
        {
            foreach (var behavior in current.GetComponentsImplementing<T>())
            {
                if (behavior is Component component && component.Enabled.Value && !component.IsDestroyed)
                {
                    return behavior;
                }
            }
            if (ReferenceEquals(current, canvasRoot))
            {
                break;
            }
        }
        return null;
    }

    // a headset carries a load right up to the beams start inside the hands reach, a screen keeps it out a little -xlinka
    private static float MinLaserHoldDistance => Engine.Current?.InputInterface?.IsVRActive == true ? 0.001f : 0.05f;

    // touch grab reach, metres at unit user scale, roughly the hand's grab sphere
    private const float TouchGrabRadius = 0.07f;

    // pinch reaches less far and takes one thing, metres at unit user scale
    private const float PinchGrabRadius = 0.045f;

    private bool TryTouchGrab()
    {
        var input = Engine.Current?.InputInterface;
        var mode = EngineSettings.HandGrabMode;
        if (input == null || !input.IsVRActive || _grabber == null || mode == HandGrabMode.Off)
        {
            return false;
        }

        var handSlot = _grabber.Slot;
        var holder = _grabber.HolderSlot;
        if (handSlot == null || holder == null)
        {
            return false;
        }

        // pin the holder to the hand before grabbing so the object rides the controller directly
        // the grab keeps the object's world pose, which captures its offset from the hand -xlinka
        holder.LocalPosition.Value = float3.Zero;
        holder.LocalRotation.Value = floatQ.Identity;
        holder.LocalScale.Value = float3.One;

        float userScale = Slot?.ActiveUserRoot?.GlobalScale ?? 1f;
        float scale = userScale > 0.0001f ? userScale : 1f;

        IGrabbable? grabbed;
        bool took = mode == HandGrabMode.Pinch || (mode == HandGrabMode.Auto && HandOnItsSide())
            ? _grabber.TryGrabNearest(handSlot.GlobalPosition, PinchGrabRadius * scale, out grabbed)
            : _grabber.TryGrabNearby(handSlot.GlobalPosition, TouchGrabRadius * scale, out grabbed);
        if (!took || grabbed == null)
        {
            return false;
        }

        // touch-held objects follow through the hierarchy so the laser-hold path must not drive them -xlinka
        _isHoldingWithLaser = false;
        if (TryGripEquip(grabbed))
        {
            return true;
        }

        // second hand on the other hand's load became its scale reference, the object stays put
        // aligning it to this hand would yank it out of the first one's grip -xlinka
        if (!_grabber.IsScaling)
        {
            TryAlignGrabbed(grabbed);
        }
        GrabCompanions(grabbed);
        return true;
    }

    // on its side = the hands up lies across the bodys up, like turning a hand to pick a small thing off a table
    private bool HandOnItsSide()
    {
        var root = FindUserRootSlot();
        float3 up = root != null ? root.GlobalDirectionToLocal(Slot.Up) : Slot.Up;
        return up.Length > 0.0001f && MathF.Abs(up.Normalized.y) < 0.75f;
    }

    // a loose tool taken by an empty hand is in use while the grip lasts
    // the grab is released quietly first, no release events and no throw -xlinka
    private bool TryGripEquip(IGrabbable grabbed)
    {
        if (_grabber == null || _grabber.IsScaling || ActiveToolItem.Target != null || grabbed is not Grabbable grabbable)
            return false;
        var held = _grabber.GrabbedObjects;
        if (held.Count != 1 || !ReferenceEquals(held[0], grabbable))
            return false;
        var tool = grabbable.Slot?.GetComponent<ToolItem>();
        if (tool == null || tool.IsDestroyed || !tool.Enabled.Value || tool.IsEquipped || tool.BlockGripEquip.Value
            || !tool.AllowsEquip(World?.LocalUser))
            return false;

        var parent = grabbable.LastParentRef.Target;
        var undo = grabbable.TakeMoveUndo();
        _grabber.ReleaseQuietly(grabbable);
        EquipToolItem(tool, pulse: false);
        if (ReferenceEquals(ActiveToolItem.Target, tool))
        {
            _gripEquipped = tool;
            _gripEquipParent = parent;
            _gripEquipUndo = undo;
            _grabber.HoldExternally(tool.Slot);
        }
        return true;
    }

    private bool _handingBack;

    // the grip let go of a tool it took up, back into the hand as the object it was so the release after drops it
    // like anything held, throw receivers and all, under the parent it had before the grab
    private void HandBackGripEquipped()
    {
        var tool = _gripEquipped;
        var parent = _gripEquipParent;
        if (tool == null || tool.IsDestroyed || !ReferenceEquals(ActiveToolItem.Target, tool))
        {
            ForgetGripEquip();
            return;
        }
        var undo = _gripEquipUndo;
        _gripEquipUndo = null;
        _handingBack = true;
        try
        {
            EquipToolItem(null, pulse: false, popOff: false, putUnder: parent);
        }
        finally
        {
            _handingBack = false;
        }
        if (_grabber != null && tool.Slot?.GetComponent<Grabbable>() is { } grabbable && _grabber.TryGrab(grabbable, out _, quiet: true))
            grabbable.CarryMoveUndo(undo);
        _grabber?.HoldExternally(null);
    }

    private void ForgetGripEquip()
    {
        if (_gripEquipped == null)
            return;
        _gripEquipped = null;
        _gripEquipParent = null;
        _gripEquipUndo = null;
        if (!_handingBack)
            _grabber?.HoldExternally(null);
    }

    // snap a touch-grabbed object to its IGrabPoseSource pose (holder relative) if it has one
    // no alignment leaves the grab offset alone, same as the laser path
    private void TryAlignGrabbed(IGrabbable grabbed)
    {
        if (_grabber == null || grabbed is not Component component)
        {
            return;
        }

        var slot = component.Slot;
        if (slot == null || slot.IsRemoved)
        {
            return;
        }

        foreach (var alignable in slot.GetComponentsImplementing<IGrabPoseSource>())
        {
            if (alignable.GetGrabAlignmentPose(_grabber, out var pos, out var rot, out var scale))
            {
                // a physics held item is moved through its slot in the hand and follows that
                var pull = (grabbed as Grabbable)?.PullOf(_grabber);
                var place = pull?.Slot ?? slot;
                place.LocalPosition.Value = pos;
                place.LocalRotation.Value = rot;
                place.LocalScale.Value = scale;
                if (pull != null && _grabber.HolderSlot is { } holder)
                    pull.Point.Value = place.GlobalPointToLocal(holder.GlobalPosition);
                return;
            }
        }
    }

    private void ProcessLaserHold(InteractionBeam laser, float delta, bool menuOpen)
    {
        if (_grabber == null || !(_grabber.IsHoldingObjects || _grabber.IsScaling))
        {
            ResetInteraction(releaseHeld: false);
            return;
        }

        var holder = _grabber.HolderSlot;
        if (holder == null || holder.IsRemoved)
        {
            ResetInteraction(releaseHeld: false);
            return;
        }

        // F5 F6 and panel focus use different fucking distance units, convert the grip once on a switch -xlinka
        if (_holdSpace != laser.HoldSpace)
        {
            _holdSpace = laser.HoldSpace;
            _laserGrabDistance = MathF.Max(0.05f, laser.MeasureHoldDistance(holder.GlobalPosition));
            _menuPushActive = false;
        }

        _straightener.Step(holder, delta);

        // menu up, the stick is the wedge selector so slide twist and scale are off
        // the load still follows the hand, only its distance comes from the push -xlinka
        if (menuOpen)
        {
            SetDesktopInputSuppression(false);
        }
        else
        {
            ApplyHoldInputs(laser, holder, delta);
        }
        UpdateMenuPush(laser, holder, delta, menuOpen);
        _laserGrabDistance = Clamp(_laserGrabDistance, MinLaserHoldDistance, MathF.Max(laser.MaxDistance.Value, 0.05f));

        // write in the late pass, this tool runs at -1000, head, body yaw and hand slot at 0 so an early write steps
        // a throttled background world never reaches OnLateUpdate, write inline once the late write goes missing ffs -xlinka
        long frame = Engine.Current?.FrameCount ?? -1;
        _holdPoseFrame = frame;
        if (frame < 0 || _holdPoseWrittenFrame < frame - 2)
        {
            WriteHolderPose(laser, holder, delta);
        }
    }

    // full rule is on the fields. measured once at open, the load rides rigid on the holder after that and a wedge
    // pick only turns the hand a few degrees -xlinka
    private void UpdateMenuPush(InteractionBeam laser, Slot holder, float delta, bool menuOpen)
    {
        if (!menuOpen || _grabber == null || !_grabber.IsHoldingObjects)
        {
            _menuPushActive = false;
            return;
        }

        if (!_menuPushActive)
        {
            _menuPushActive = true;
            _menuPushFrom = _laserGrabDistance;
            float reach = MeasureHeldReach(laser, holder);
            _menuPushTo = MathF.Max(_laserGrabDistance, UI.ContextMenuSystem.OpenDistance + reach + MenuHoldClearance);
            if (_menuPushTo - _menuPushFrom < MenuPushMinimum)
            {
                _menuPushTo = _menuPushFrom;
            }
            _menuPushLerp = _menuPushTo > _menuPushFrom ? 0f : 1f;
        }

        if (_menuPushLerp >= 1f)
        {
            return;
        }

        _menuPushLerp = MathF.Min(1f, _menuPushLerp + delta / MenuPushDuration);
        float t = _menuPushLerp * _menuPushLerp * (3f - 2f * _menuPushLerp);
        _laserGrabDistance = _menuPushFrom + (_menuPushTo - _menuPushFrom) * t;
    }

    // reach of the held objects back from the holder toward the hand, along the beam
    // ring plane is normal to the beam so this is the only extent that can put geometry in front of it
    // renderer bounds, colliders when nothing renders, 0 when neither exists yet -xlinka
    private float MeasureHeldReach(InteractionBeam laser, Slot holder)
    {
        if (_grabber == null)
        {
            return 0f;
        }

        float3 direction = laser.RayDirection;
        if (direction.Length <= 0.0001f)
        {
            ResolveFallbackRay(laser, out _, out direction);
        }
        direction = direction.Normalized;
        float3 origin = holder.GlobalPosition;
        float reach = 0f;

        foreach (var grabbable in _grabber.GrabbedObjects)
        {
            var slot = (grabbable as Component)?.Slot;
            if (slot == null || slot.IsDestroyed)
            {
                continue;
            }
            if (!SlotBoundsHelper.TryComputeWorldBounds(slot, out var bounds))
            {
                continue;
            }

            for (int corner = 0; corner < 8; corner++)
            {
                var point = new float3(
                    (corner & 1) == 0 ? bounds.Min.x : bounds.Max.x,
                    (corner & 2) == 0 ? bounds.Min.y : bounds.Max.y,
                    (corner & 4) == 0 ? bounds.Min.z : bounds.Max.z);
                reach = MathF.Max(reach, float3.Dot(origin - point, direction));
            }
        }

        return float.IsNaN(reach) ? 0f : reach;
    }

    // paused holder still needs a pose write, its hand parent keeps moving under it
    // last carry pose kept in user-root space so menus can't steer it but walking still carries it -xlinka
    private void RememberCarryPose(Slot holder)
    {
        _carryPoseSpace = FindUserRootSlot();
        if (_carryPoseSpace == null || _carryPoseSpace.IsDestroyed)
            return;
        _carryPosition = _carryPoseSpace.GlobalPointToLocal(holder.GlobalPosition);
        _carryRotation = _carryPoseSpace.GlobalRotationToLocal(holder.GlobalRotation);
    }

    private bool TryCarryPose(out float3 position, out floatQ rotation)
    {
        position = default;
        rotation = floatQ.Identity;
        if (_carryPoseSpace == null || _carryPoseSpace.IsDestroyed)
            return false;
        position = _carryPoseSpace.LocalPointToGlobal(_carryPosition);
        rotation = _carryPoseSpace.LocalRotationToGlobal(_carryRotation);
        return true;
    }

    private void UpdateDesktopCarryPause()
    {
        var input = Engine.Current?.InputInterface;
        bool paused = input?.IsVRActive == false && IsHoldingObjectsWithLaser
            && (input.IsDashboardOpen || input.IsAnyUserspaceLaserActive || IsContextMenuOpenByThisHand());
        if ((paused || _desktopCarryPaused) && _grabber?.HolderSlot is { IsRemoved: false } holder
            && TryCarryPose(out var position, out var rotation))
        {
            holder.GlobalPosition = position;
            holder.GlobalRotation = rotation;
        }
        if (paused)
        {
            _carryResumeBlend = 0f;
            _resumeDesktopGrip = true;
        }
        _desktopCarryPaused = paused;
    }

    public override void OnLateUpdate(float delta)
    {
        base.OnLateUpdate(delta);

        if (World?.IsFocused != true || !IsUnderLocalUser)
            return;

        UpdateDesktopCarryPause();
        if (_desktopCarryPaused)
            return;

        long frame = Engine.Current?.FrameCount ?? -1;
        if (frame < 0 || _holdPoseFrame != frame || _laser == null || _grabber == null)
        {
            return;
        }

        var holder = _grabber.HolderSlot;
        if (holder == null || holder.IsRemoved)
        {
            return;
        }

        WriteHolderPose(_laser, holder, delta);
        _holdPoseWrittenFrame = frame;
    }

    // aim before placing, beam and carried object have to come off the same ray -xlinka
    private void WriteHolderPose(InteractionBeam laser, Slot holder, float delta)
    {
        laser.SetHoldDistance(_laserGrabDistance, seesPanels: CarriesCard());
        laser.RefreshHeldAim(delta);
        UpdateHolderPosition(laser, holder);
        UpdateHolderRotation(laser, holder);
        if (_carryResumeBlend < 1f && TryCarryPose(out var position, out var rotation))
        {
            // ease back to the world pointer after a menu, it may have moved across the screen -xlinka
            _carryResumeBlend = MathF.Min(1f, _carryResumeBlend + delta * 16f);
            holder.GlobalPosition = float3.Lerp(position, holder.GlobalPosition, _carryResumeBlend);
            holder.GlobalRotation = floatQ.Slerp(rotation, holder.GlobalRotation, _carryResumeBlend).Normalized;
        }
        RememberCarryPose(holder);
    }

    private void ApplyHoldInputs(InteractionBeam laser, Slot holder, float delta)
    {
        var input = Engine.Current?.InputInterface;
        if (input == null)
        {
            SetDesktopInputSuppression(false);
            return;
        }

        var hand = input.Actions?.Interaction(Side.Value);
        if (hand == null)
        {
            SetDesktopInputSuppression(false);
            return;
        }

        if (input.IsVRActive)
        {
            SetDesktopInputSuppression(false);
            if (!laser.HeldCardScrollActive)
                ApplyVrHoldInputs(hand, delta, holder);
            return;
        }

        bool freezeCursor = hand.HoldFreeze.Held;
        SetDesktopInputSuppression(freezeCursor);

        if (!laser.HeldCardScrollActive)
        {
            LaserCarry.ApplyWheel(hand, HoldScrollStep.Value, HoldScaleStep.Value, CanScaleHeldObjects(), ref _laserGrabDistance, out float wheelScale);
            if (wheelScale != 0f)
            {
                ScaleHolder(holder, wheelScale);
            }

            // pad d-pad pushes, pulls and with the modifier resizes at the headset sticks pace
            if (hand.HoldAxis.Value != float2.Zero)
            {
                ApplyVrHoldInputs(hand, delta, holder);
            }
        }

        if (!freezeCursor)
        {
            return;
        }

        // pad look stick turns the held object too. view radians / PI = mouse units (fraction of half a turn)
        float2 mouseDelta = hand.HoldLook.Value + input.StickLook.Delta / MathF.PI;
        if (mouseDelta == float2.Zero)
        {
            return;
        }

        if (hand.HoldModifier.Held)
        {
            // minus so a drag right turns the loads forward to the right, same as the headset stick -xlinka
            _holderAxisOffset -= mouseDelta.x * HoldRotationSensitivity.Value;
        }
        else
        {
            ApplyFreeformRotation(laser, new float3(
                -mouseDelta.y * HoldRotationSensitivity.Value,
                mouseDelta.x * HoldRotationSensitivity.Value,
                0f));
        }
    }

    private void ApplyVrHoldInputs(Input.Actions.InteractionActions hand, float delta, Slot holder)
    {
        LaserCarry.ApplyVrAxis(hand, delta, CanScaleHeldObjects(), ref _laserGrabDistance, ref _holderAxisOffset, out float scaleStep);
        if (scaleStep != 0f)
        {
            ScaleHolder(holder, scaleStep);
        }
    }

    private void UpdateHolderPosition(InteractionBeam laser, Slot holder)
    {
        if (laser.HoldSpace != InteractionBeam.HoldReference.Hand)
        {
            holder.GlobalPosition = laser.GetHoldPoint(_laserGrabDistance);
            return;
        }
        float3 origin = laser.RayOrigin;
        float3 direction = laser.RayDirection;
        if (direction.Length <= 0.0001f)
        {
            ResolveFallbackRay(laser, out origin, out direction);
        }

        holder.GlobalPosition = origin + direction.Normalized * _laserGrabDistance;
    }

    private void UpdateHolderRotation(InteractionBeam laser, Slot holder)
    {
        if (RotationMode.Value == BeamRotationMode.Free)
        {
            holder.GlobalRotation = Slot.GlobalRotation;
            return;
        }

        var root = FindUserRootSlot();
        var head = laser.FindHeadSlot();
        float3 rootUp = root?.Up ?? float3.Up;
        if (rootUp.Length <= 0.0001f)
        {
            rootUp = float3.Up;
        }
        rootUp = rootUp.Normalized;

        bool vr = Engine.Current?.InputInterface?.IsVRActive == true;
        // view heading this frame, levelled on the user's up. gives the side axis, and the facing on desktop. VR
        // facing comes off the hand below
        floatQ reference = GetHeadFacingRotation(laser, rootUp) ?? (head?.GlobalRotation ?? Slot.GlobalRotation);
        float3 rightAxis = reference * float3.Right;
        if (rightAxis.Length <= 0.0001f)
        {
            rightAxis = Slot.Right;
        }
        rightAxis = rightAxis.Normalized;

        floatQ facing;
        if (vr)
        {
            // facing comes off the hand every frame (see LaserCarry.UprightRotation)
            // wrist roll at half rate, a full controller twist is a half turn of the object -xlinka
            float3 headPos = head?.GlobalPosition ?? Slot.GlobalPosition;
            float angle = _holderAxisOffset + DeltaAngle(_originalTwistOffset, TwistAngle(laser)) * 0.5f;
            facing = LaserCarry.UprightRotation(RotationMode.Value, rootUp, headPos, holder.GlobalPosition,
                laser.RayDirection, rightAxis, reference * float3.Backward, angle);
        }
        else
        {
            // desktop laser hold turns with the view heading, about the users up only, so the load keeps the same
            // side to you and looking up or down never tips it
            // a fixed world heading leaves a panel edge on and skewed after a quarter turn -xlinka
            facing = LaserCarry.TurnedFacing(RotationMode.Value, reference * float3.Backward, rootUp, rightAxis, _holderAxisOffset);
        }

        holder.GlobalRotation = _holderRotationOffset * facing;
    }

    private void ApplyFreeformRotation(InteractionBeam laser, float3 rotation)
    {
        if (_grabber == null || rotation.Length <= 0.0001f)
        {
            return;
        }

        floatQ delta = floatQ.Euler(rotation);
        var holder = _grabber.HolderSlot;
        if (holder == null)
        {
            _holderRotationOffset = delta * _holderRotationOffset;
            return;
        }

        var slots = GetGrabbedSlots();
        if (slots.Count == 0)
        {
            _holderRotationOffset = delta * _holderRotationOffset;
            return;
        }

        floatQ viewRotation = GetHeadFacingRotation(laser, FindUserRootSlot()?.Up ?? float3.Up)
            ?? (laser.FindHeadSlot()?.GlobalRotation ?? Slot.GlobalRotation);
        floatQ inverseView = viewRotation.Inverse;
        foreach (var slot in slots)
        {
            floatQ globalRotation = viewRotation * (delta * (inverseView * slot.GlobalRotation));
            slot.GlobalRotation = globalRotation;
        }
    }

    // one press straightens. a second inside the window toggles upright/free and straightens again, so a load
    // switched to free still comes out level -xlinka
    private void ProcessAlignPress(InteractionBeam laser, bool toggles = true)
    {
        double now = World?.TotalTime ?? 0.0;
        if (toggles && now - _lastAlignPress < LaserCarry.DoublePressWindow)
        {
            _straightener.Clear();
            RotationMode.Value = RotationMode.Value == BeamRotationMode.AxisY
                ? BeamRotationMode.Free
                : BeamRotationMode.AxisY;
            PreserveHeldGlobalTransforms(() =>
            {
                if (_grabber?.HolderSlot != null)
                {
                    UpdateHolderRotation(laser, _grabber.HolderSlot);
                }
            });
            AlignHeldObjects(laser);
            _lastAlignPress = -1000.0;
            return;
        }

        AlignHeldObjects(laser);
        _lastAlignPress = now;
    }

    private void AlignHeldObjects(InteractionBeam laser)
    {
        // the holder rode the hand since the late pass levelled it, straighten against that and the load keeps this
        // frames wrist wobble forever. level it first -xlinka
        if (_grabber?.HolderSlot is { IsRemoved: false } holder)
            UpdateHolderRotation(laser, holder);
        float3 rootUp = FindUserRootSlot()?.Up ?? float3.Up;
        bool vr = Engine.Current?.InputInterface?.IsVRActive == true;
        foreach (var slot in GetGrabbedSlots())
        {
            // desktop only, align turns a panel to the eye and a VR carry already faces with the hand -xlinka
            if (!vr && TryAlignUiSlot(laser, slot, rootUp))
            {
                continue;
            }
            _straightener.Begin(slot, rootUp);
        }
    }

    private bool TryAlignUiSlot(InteractionBeam laser, Slot slot, float3 rootUp)
    {
        if (!IsPanel(slot))
        {
            return false;
        }

        var head = laser.FindHeadSlot();
        if (head == null || !LaserCarry.TryFaceRotation(head.GlobalPosition, head.GlobalRotation * float3.Backward, rootUp, slot.GlobalPosition, out var facing))
        {
            return false;
        }

        slot.GlobalRotation = facing;
        _straightener.Settled(slot);
        return true;
    }

    private static bool IsPanel(Slot slot)
        => slot.GetComponent<Helio.UI.Canvas>() != null || slot.GetComponent<Helio.UI.RectTransform>() != null;

    private void PreserveHeldGlobalTransforms(Action action)
    {
        var slots = GetGrabbedSlots();
        var positions = new List<float3>(slots.Count);
        var rotations = new List<floatQ>(slots.Count);
        foreach (var slot in slots)
        {
            positions.Add(slot.GlobalPosition);
            rotations.Add(slot.GlobalRotation);
        }

        action();

        for (int i = 0; i < slots.Count; i++)
        {
            if (slots[i].IsRemoved)
            {
                continue;
            }

            slots[i].GlobalPosition = positions[i];
            slots[i].GlobalRotation = rotations[i];
        }
    }

    public void ResetInteraction(bool releaseHeld)
    {
        if (releaseHeld)
        {
            _grabber?.ReleaseAll();
        }

        SetDesktopInputSuppression(false);
        SetScrollWheelCapture(false);
        _laser?.ArmRaySmoothing(false);
        _laser?.SetHoldDistance(null);
        _laser?.SetHoldMark(null, float3.Zero);
        _stretchSpot = null;
        _holdPoseFrame = long.MinValue;
        _holdPoseWrittenFrame = long.MinValue;
        _isHoldingWithLaser = false;
        _carryPoseSpace = null;
        _desktopCarryPaused = false;
        _resumeDesktopGrip = false;
        _carryResumeBlend = 1f;
        _carryOnClick = false;
        _straightener.Clear();
        _laserGrabDistance = 0f;
        _menuPushActive = false;
        _holderAxisOffset = 0f;
        _holderRotationOffset = floatQ.Identity;
        RotationMode.Value = BeamRotationMode.AxisY;
        _primaryHeld = false;
        _prevPrimaryHeld = false;
        _secondaryHeld = false;
        _prevSecondaryHeld = false;
        _activePrimaryToolItem = null;
        _activeSecondaryToolItem = null;
        _gripHeld = false;
        _prevGripHeld = false;
    }

    // slots to rotate and align. for a physics held item thats its slot in the hand
    private List<Slot> GetGrabbedSlots()
    {
        var slots = new List<Slot>();
        if (_grabber == null)
        {
            return slots;
        }

        foreach (var grabbable in _grabber.GrabbedObjects)
        {
            if (grabbable is Component component && component.Slot != null && !component.Slot.IsRemoved)
            {
                slots.Add(HeldPlace(component));
            }
        }
        return slots;
    }

    private Slot HeldPlace(Component held)
        => held is Grabbable { HeldWithPhysics.Value: true } item && _grabber != null ? item.PlaceIn(_grabber) : held.Slot;

    private static IGrabbable? FindBestGrabbable(Grabber grabber, IInteractionTarget? target, Slot? hitSlot)
    {
        if (hitSlot == null)
            return target is IGrabbable { HandGrabOnly: false } own && own is not Component { Enabled.Value: false } ? own : null;

        for (var current = hitSlot; current != null && !current.IsRemoved && !current.IsRootSlot; current = current.Parent)
        {
            if (!ReferenceEquals(current, hitSlot) && current.GetComponent<SearchStop>() != null)
            {
                break;
            }
            if (current.GetComponent<GrabGuard>() is { IsDestroyed: false } block && block.Enabled.Value)
            {
                return null;
            }

            foreach (var grabbable in current.GetComponentsImplementing<IGrabbable>())
            {
                if (grabbable.HandGrabOnly || grabbable is Component { Enabled.Value: false })
                {
                    continue;
                }
                if (grabbable.CanGrab(grabber) || grabber.IsScaleCandidate(grabbable))
                {
                    return grabbable;
                }
            }
        }

        return null;
    }

    private Slot? FindUserRootSlot() => Slot?.ActiveUserRoot?.Slot;

    private static floatQ FacingRotation(float3 forward, float3 up) => LaserCarry.FacingRotation(forward, up);

    // controller roll about the beam, root frame, radians
    private float TwistAngle(InteractionBeam laser)
    {
        if (_laserSlot == null || _laserSlot.IsDestroyed)
            return 0f;
        // off the controller not the smoothed ray, a lagging ray against a live up reads as roll -xlinka
        return LaserCarry.TwistAngle(FindUserRootSlot()?.Up ?? float3.Up, -_laserSlot.Forward, _laserSlot.Up);
    }

    private static float DeltaAngle(float from, float to) => LaserCarry.DeltaAngle(from, to);

    private static floatQ? GetHeadFacingRotation(InteractionBeam laser, float3 rootUp)
    {
        var input = Engine.Current?.InputInterface;
        floatQ? view = input?.DesktopExternalCameraAim == true ? input.DesktopCameraRotation : laser.FindHeadSlot()?.GlobalRotation;
        if (view is not { } rotation)
        {
            return null;
        }

        rootUp = rootUp.Length > 0.0001f ? rootUp.Normalized : float3.Up;
        float3 look = rotation * float3.Backward;
        float3 forward = LaserCarry.FlattenInRoot(rootUp, look);
        if (forward.Length <= 0.0001f)
        {
            forward = LaserCarry.FlattenInRoot(rootUp, rotation * (float3.Dot(look, rootUp) < 0f ? float3.Up : float3.Down));
        }
        if (forward.Length <= 0.0001f)
        {
            return null;
        }
        return FacingRotation(forward.Normalized, rootUp);
    }

    private void ResolveFallbackRay(InteractionBeam laser, out float3 origin, out float3 direction)
    {
        var input = Engine.Current?.InputInterface;
        if (input != null && !input.IsVRActive)
        {
            var head = laser.FindHeadSlot();
            origin = head?.GlobalPosition ?? Slot.GlobalPosition;
            direction = (head?.GlobalRotation ?? Slot.GlobalRotation) * float3.Backward;
        }
        else
        {
            origin = laser.Slot.GlobalPosition;
            direction = -laser.Slot.Forward;
        }

        if (direction.Length <= 0.0001f)
        {
            direction = float3.Backward;
        }
        direction = direction.Normalized;
    }

    private bool CanScaleHeldObjects() => _grabber?.CanScaleHeldObjects == true;

    private void ScaleHolder(Slot holder, float delta)
    {
        holder.GlobalScale = holder.GlobalScale * LaserCarry.ScaleFactor(delta);
    }

    private void SetDesktopInputSuppression(bool active)
    {
        if (_desktopInputSuppressed == active)
        {
            return;
        }

        _desktopInputSuppressed = active;
        if (active)
            _desktopSuppressedOn = OwnInputState();
        _desktopSuppressedOn?.SetDesktopInputSuppressed(this, active);
        // the free camera and panel focus point with a free cursor, it stays on the load while the mouse turns it or
        // the load rides off with the cursor
        Engine.Current?.InputInterface?.SetCursorPinned(this, active);
        if (!active)
            _desktopSuppressedOn = null;
    }

    private UserInputState? OwnInputState()
        => Slot?.ActiveUserRoot?.Slot?.GetComponent<UserInputState>() ?? UserInputState.ForFocusedLocalUser;

    private void SetScrollWheelCapture(bool active)
    {
        if (_scrollWheelCaptured == active)
        {
            return;
        }

        _scrollWheelCaptured = active;
        if (active)
            _wheelCapturedOn = OwnInputState();
        _wheelCapturedOn?.SetScrollWheelCaptured(this, active);
        if (!active)
            _wheelCapturedOn = null;
    }

    private void HoldCarryStick(bool carrying)
        => LaserCarry.HoldStickWhile(Engine.Current?.InputInterface?.Actions?.Interaction(Side.Value), carrying, ref _carryStickHeld);

    private Input.Actions.InputBindingMap? _interactionInput;

    private void BindInteractionInput()
    {
        var map = Engine.Current?.InputInterface?.Actions;
        if (ReferenceEquals(map, _interactionInput)) return;
        UnbindInteractionInput();
        _interactionInput = map;
        if (map == null) return;
        map.BeforeEvaluate += CaptureInteractionInput;
        map.PressAsked += TookPress;
    }

    private void UnbindInteractionInput()
    {
        if (_interactionInput == null) return;
        _interactionInput.BeforeEvaluate -= CaptureInteractionInput;
        _interactionInput.PressAsked -= TookPress;
    }

    private void CaptureInteractionInput()
    {
        var input = Engine.Current?.InputInterface;
        if (IsDestroyed || !Enabled.Value || !Slot.IsActive || !IsUnderLocalUser
            || World.Focus != World.WorldFocus.Focused || input == null)
            return;
        if (!input.IsVRActive)
        {
            HoldPadResizeButton(input);
            return;
        }
        HoldCarryStick(UsesCarryStick);
        if (UsesCarryStick)
            input.Actions?.RequestFreeHandTankControls(Side.Value);
        var map = input.Actions;
        var hand = map?.Interaction(Side.Value);
        if (map == null || hand == null)
            return;
        if (IsHoldingObjectsWithLaser)
            map.HoldActionControls(hand.HoldModifier, InputDeviceKind.VRController);
        if (input.IsHandClaimed(Side.Value))
        {
            map.HoldActionControls(hand.Primary, InputDeviceKind.VRController);
            map.HoldActionControls(hand.Secondary, InputDeviceKind.VRController);
            return;
        }
        if (DashOwnsThisHand())
            return;

        // the dev tool selects on the press a tool's secondary uses. a ring this hand opened leaves the tool in it, so
        // the free hand stays on tank controls - xlinka
        var tool = GetUsableToolItem();
        var dev = tool as DevToolItem;
        if (tool?.UsesSecondary == true || dev?.IsEquippedInHand(this) == true)
            map.RequestFreeHandTankControls(Side.Value);
        if (IsContextMenuOpenByThisHand())
            return;
        var selection = dev != null
            ? !IsHoldingObjects && !IsScalingObjects && OwnInputState()?.TriggerCaptured != true && dev.IsEquippedInHand(this)
                ? hand.Select : null
            : tool?.UsesSecondary == true ? hand.Secondary : null;
        if (selection != null)
            map.HoldActionControls(selection, InputDeviceKind.VRController);
    }

    // desktop pad LB + d-pad resizes a carried object but LB is also the blink aim
    // while carrying the resize buttons stay ours past the drop till released so a resize never aims an arc and hops on release
    private bool _padResizeHeld;

    private void HoldPadResizeButton(InputInterface input)
    {
        var map = input.Actions;
        var hand = map?.Interaction(Side.Value);
        if (map == null || hand == null || Side.Value != Chirality.Right)
        {
            _padResizeHeld = false;
            return;
        }
        if (IsHoldingObjectsWithLaser)
            _padResizeHeld = true;
        else if (_padResizeHeld && !hand.HoldModifier.Held)
            _padResizeHeld = false;
        if (!_padResizeHeld)
            return;
        foreach (var binding in hand.HoldModifier.Bindings)
        {
            if (binding.Control.Device == Input.Actions.InputDeviceKind.Gamepad)
                map.HoldControl(hand.Set, binding.Control);
        }
    }

    private bool UsesCarryStick => IsHoldingObjectsWithLaser
        || GetUsableToolItem() is DevToolItem { IsDraggingGizmo: true };

    private static float3 ProjectOnPlane(float3 vector, float3 normal) => LaserCarry.ProjectOnPlane(vector, normal);

    private static bool ReadPrimaryPressed(InteractionBeam laser)
    {
        var input = Engine.Current?.InputInterface;
        if (input == null)
        {
            return false;
        }

        return input.Actions?.Interaction(laser.ControllerSide.Value).Primary.Held == true;
    }

    private static bool ReadPrimaryDeepPressed(InteractionBeam laser)
        => Engine.Current?.InputInterface?.Actions?.Interaction(laser.ControllerSide.Value).Primary.DeepPressed == true;

    private static bool ReadPrimaryDeepHeld(InteractionBeam laser)
        => Engine.Current?.InputInterface?.Actions?.Interaction(laser.ControllerSide.Value).Primary.DeepHeld == true;

    private static bool ReadGripPressed(InteractionBeam laser)
    {
        var input = Engine.Current?.InputInterface;
        if (input == null)
        {
            return false;
        }

        return input.Actions?.Interaction(laser.ControllerSide.Value).Grab.Held == true;
    }

    private static bool ReadSecondaryPressed(InteractionBeam laser)
    {
        var input = Engine.Current?.InputInterface;
        if (input == null)
        {
            return false;
        }

        return input.Actions?.Interaction(laser.ControllerSide.Value).Secondary.Held == true;
    }

    private static float Clamp(float value, float min, float max)
    {
        if (value < min)
        {
            return min;
        }
        if (value > max)
        {
            return max;
        }
        return value;
    }
}
