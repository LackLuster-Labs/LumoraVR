// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;
using Lumora.Core.Input;
using Lumora.Core.Input.Worn;
using Lumora.Core.Math;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Components.UI;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components;

[ComponentCategory("Users")]
[DefaultUpdateOrder(-1000000)]
public class TrackedDeviceDriver : UserRootPart, IInputUpdateReceiver
{
    public readonly Sync<int> DeviceIndex = null!;

    [OldName("CorrespondingBodyNode")]
    public readonly Sync<BodyNode> Node = null!;

    // overrides DeviceIndex when set
    [OldName("AutoBodyNode")]
    public readonly Sync<BodyNode?> PreferredNode = null!;

    [OldName("AlwaysRenderModel")]
    public readonly Sync<bool> ShowModelAlways = null!;

    [OldName("ReferenceModel")]
    public readonly SyncRef<Slot> Model = null!;

    [OldName("BodyNodeRoot")]
    public readonly SyncRef<Slot> NodeRoot = null!;

    [OldName("ObjectSlot")]
    public readonly SyncRef<AvatarSocket> Socket = null!;

    public readonly Sync<bool> IsTracking = null!;

    public readonly Sync<bool> IsActive = null!;

    [OldName("CreateAvatarObjectSlot")]
    public readonly Sync<bool> CreateSocket = null!;

    private UserRoot _userRoot = null!;
    private bool _isRegistered;
    private StreamedTransform _streamDriver = null!;
    private bool _streamDriverChecked;
    private Slot? _offsetMiddleMan;
    private bool _offsetMiddleManChecked;

    // pure read, never writes a synced field so reading it remotely or from the inspector cant replicate anything
    // DeviceIndex and Node only get written from the update path
    public ITrackedDevice TrackedDevice
    {
        get
        {
            if (!IsUnderLocalUser)
                return null!;

            var input = Engine.Current?.InputInterface;
            if (input == null)
                return null!;

            if (PreferredNode.Value.HasValue)
            {
                var device = input.GetBodyNode(PreferredNode.Value.Value);
                if (device != null && device.CorrespondingBodyNode == PreferredNode.Value.Value)
                    return device;

                return null!;
            }

            if (DeviceIndex.Value >= 0 && DeviceIndex.Value < input.InputDeviceCount)
            {
                return (input.GetDevice(DeviceIndex.Value) as ITrackedDevice) ?? null!;
            }

            return null!;
        }
    }

    public new bool IsUnderLocalUser
    {
        get
        {
            if (_userRoot == null)
                FindUserRoot();
            return _userRoot?.ActiveUser == World?.LocalUser;
        }
    }

    public UserRoot LocalUserRoot
    {
        get
        {
            if (_userRoot == null)
                FindUserRoot();
            return _userRoot!;
        }
    }

    public override void OnAwake()
    {
        base.OnAwake();
        FindUserRoot();
    }

    public override void OnInit()
    {
        base.OnInit();
        DeviceIndex.Value = -1;
        Node.Value = BodyNode.NONE;
        CreateSocket.Value = true;
    }

    public override void OnStart()
    {
        base.OnStart();

        FindUserRoot();
        TryRegisterWithInput();
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);

        // SyncRef may resolve later on a client, keep trying
        if (!_isRegistered)
        {
            FindUserRoot();
            TryRegisterWithInput();
        }

        // no waiting on focus, input frames skip background worlds and an avatar put on with no socket gets no IK -xlinka
        if (NodeRoot.Target == null && CreateSocket.Value && PreferredNode.Value.HasValue && IsUnderLocalUser
            && World.IsLocalAllocationReady)
        {
            using (World.EnterLocalUserAllocation())
                UpdateObjectSlot();
        }
    }

    private void TryRegisterWithInput()
    {
        if (_isRegistered)
            return;

        if (!IsUnderLocalUser)
            return;

        var input = Engine.Current?.InputInterface;
        if (input != null)
        {
            input.RegisterInputEventReceiver(this);
            _isRegistered = true;
            LumoraLogger.Debug($"TrackedDeviceDriver: Registered for input on '{Slot.SlotName.Value}' (node: {PreferredNode.Value})");
        }
    }

    public override void OnDestroy()
    {
        if (_isRegistered)
        {
            var input = Engine.Current?.InputInterface;
            input?.UnregisterInputEventReceiver(this);
            _isRegistered = false;
        }

        base.OnDestroy();
    }

    private void FindUserRoot()
    {
        _userRoot = Slot?.ActiveUserRoot!;
    }

    private void RemoveBodyNode()
    {
        var socket = Socket.Target;
        var freed = socket?.Equipped.Target?.Node ?? BodyNode.NONE;
        if (socket != null && socket.HasEquipped)
        {
            socket.Unequip(new System.Collections.Generic.HashSet<Avatar.IAvatarEquippable>());
        }
        NodeRoot.Target?.Destroy();
        if (NodeRoot.Target != null)
            NodeRoot.Target = null!;
        if (Socket.Target != null)
            Socket.Target = null!;
        if (freed != BodyNode.NONE)
            OfferFreedDriver(freed, socket!);
    }

    private void UpdateObjectSlot()
    {
        if (NodeRoot.Target == null)
        {
            // middleman touched this -lillypk
            var parent = Slot.FindChild("OffsetMiddleMan", recursive: false) ?? Slot;
            NodeRoot.Target = parent.AddSlot("BodyNode");

            var objectSlot = NodeRoot.Target.AttachComponent<AvatarSocket>();
            Socket.Target = objectSlot;

        }

        if (PreferredNode.Value.HasValue && Socket.Target != null)
        {
            Socket.Target.Node.Value = PreferredNode.Value.Value;
        }
    }

    private void UpdateBodyNode()
    {
        var device = TrackedDevice;
        if (CreateSocket.Value)
        {
            UpdateObjectSlot();
        }

        if (device != null && NodeRoot.Target != null)
        {
            // no tracking, offset must be identity or stale desktop writes stack another bloody head height under Head
            // a body tracker keeps its calibrated offset so an occluded puck doesnt flap synced writes - xlinka
            if (device.IsTracking)
            {
                SetIfChanged(NodeRoot.Target.LocalPosition, device.BodyNodePositionOffset);
                SetIfChanged(NodeRoot.Target.LocalRotation, device.BodyNodeRotationOffset);
            }
            else if (device is not ITracker)
            {
                SetIfChanged(NodeRoot.Target.LocalPosition, float3.Zero);
                SetIfChanged(NodeRoot.Target.LocalRotation, floatQ.Identity);
            }

            if (Socket.Target != null)
            {
                var socket = Socket.Target;
                var node = device.CorrespondingBodyNode;
                if (socket.Node.Value != node)
                {
                    // full socket refuses the re-offer and the outgoing parts pose driver stays, so empty it first
                    // freed driver goes to an empty socket waiting for that part, like two pucks swapping joints -xlinka
                    var freed = socket.Equipped.Target?.Node ?? BodyNode.NONE;
                    if (socket.HasEquipped)
                        socket.Unequip(new System.Collections.Generic.HashSet<Avatar.IAvatarEquippable>());
                    socket.Node.Value = node;
                    if (freed != BodyNode.NONE && freed != node)
                        OfferFreedDriver(freed, socket);
                }
                SetIfChanged(socket.IsTracking, IsTracking.Value);
                SetIfChanged(socket.IsActive, IsActive.Value);
            }
        }
    }

    // a plain write marks the field for sync even when unchanged, and this runs every input frame per tracked device
    private static void SetIfChanged<T>(Sync<T> field, T value)
    {
        if (!System.Collections.Generic.EqualityComparer<T>.Default.Equals(field.Value, value))
            field.Value = value;
    }

    private void OfferFreedDriver(BodyNode node, AvatarSocket except)
    {
        var root = LocalUserRoot;
        if (root == null)
            return;
        var waiting = new System.Collections.Generic.List<AvatarSocket>();
        root.GetRegisteredComponents(waiting, s => s != except && !s.IsDestroyed && !s.HasEquipped && s.Node.Value == node);
        if (waiting.Count > 0)
            waiting[0].OfferToWearer();
    }

    // tracked poses go into the parent frame before the transform stream publishes
    public void BeforeInputUpdate()
    {
        // tracking space belongs to the focused user, applied in another world it yanks that worlds head and controllers
        // over to the focused avatar, absolute mess
        // overlay rigs still need tracking for the dash and detached panels - xlinka
        if (World == null || World.Focus == World.WorldFocus.Background || !IsUnderLocalUser)
            return;

        var device = TrackedDevice;

        bool tracking = false;
        bool isActive = false;
        bool posed = false;
        float3 pos = float3.Zero;
        floatQ rot = floatQ.Identity;
        BodyNode node = PreferredNode.Value ?? BodyNode.NONE;

        if (device != null)
        {
            tracking = device.IsTracking;
            isActive = device.IsDeviceActive;
            posed = tracking;
            if (LetGo && device is ITracker tracker)
                tracking = BodyTrackerLive(tracker, ref posed);

            if (posed)
            {
                pos = device.RawPosition;
                rot = device.RawRotation;
                // body-node slots and extra trackers can have different parents, resolve both through the avatar
                // tracking space before writing local transforms
                if (device.TrackingSpace != null && Slot.Parent is { } parent)
                {
                    pos = parent.GlobalPointToLocal(device.Position);
                    rot = parent.GlobalRotationToLocal(device.Rotation);
                }
            }
            else
            {
                // not tracking so keep the authored pose, desktop height depends on it
                pos = Slot.LocalPosition.Value;
                rot = Slot.LocalRotation.Value;

                // zeroed head default, restore a sane desktop head height
                if (node == BodyNode.Head && pos.LengthSquared < 0.0001f)
                {
                    var input = Engine.Current?.InputInterface;
                    float height = input?.UserHeight ?? InputInterface.DEFAULT_USER_HEIGHT;
                    pos = new float3(0f, height, 0f);
                }
            }

            node = device.CorrespondingBodyNode;
            SetIfChanged(Node, node);

            // middleman touched this -lillypk

            // resolved index goes into the synced field here so the TrackedDevice getter stays read-only
            // only with PreferredNode, otherwise DeviceIndex is the authored input
            if (PreferredNode.Value.HasValue)
                SetIfChanged(DeviceIndex, device is InputDevice inputDev ? inputDev.DeviceIndex : -1);
        }
        else
        {
            // no device so keep the current pose, dont reset to zero
            pos = Slot.LocalPosition.Value;
            rot = Slot.LocalRotation.Value;
        }

        pos = ClampPosition(pos);
        rot = FilterRotation(rot);

        // rotation gate on components since 1-|dot| in float cant see a turn under 0.05 degrees and steps a slow hand
        // poses travel on transform streams so writing every frame costs nothing on the wire -xlinka
        const float POS_THRESHOLD_SQ = 0.0001f * 0.0001f; // 0.1mm squared
        const float ROT_THRESHOLD_SQ = 2e-9f; // about 0.005 degrees

        var currentPos = Slot.LocalPosition.Value;
        var currentRot = Slot.LocalRotation.Value;

        float posDeltaSq = (pos - currentPos).LengthSquared;
        float side = floatQ.Dot(rot, currentRot) < 0f ? -1f : 1f;
        float qx = rot.x - side * currentRot.x;
        float qy = rot.y - side * currentRot.y;
        float qz = rot.z - side * currentRot.z;
        float qw = rot.w - side * currentRot.w;
        float rotDeltaSq = qx * qx + qy * qy + qz * qz + qw * qw;

        // StreamedTransform on this slot is the transport, a synced write would send each pose twice
        // silent writes still fire change events, the Godot hook and stream sampling
        if (!_streamDriverChecked)
        {
            _streamDriver = Slot.GetComponent<StreamedTransform>()!;
            _streamDriverChecked = true;
        }
        bool streamed = _streamDriver != null && !_streamDriver.IsDestroyed;

        if (posDeltaSq > POS_THRESHOLD_SQ)
        {
            if (streamed)
                Slot.LocalPosition.SetValueSilently(pos, change: true);
            else
                Slot.LocalPosition.Value = pos;
        }
        if (rotDeltaSq > ROT_THRESHOLD_SQ)
        {
            if (streamed)
                Slot.LocalRotation.SetValueSilently(rot, change: true);
            else
                Slot.LocalRotation.Value = rot;
        }

        WriteOffsetMiddleMan(node, posed);

        SetIfChanged(IsTracking, tracking);
        SetIfChanged(IsActive, isActive);

        if (node != BodyNode.NONE)
        {
            UpdateBodyNode();
        }
        else
        {
            RemoveBodyNode();
        }

        if (Model.Target != null)
        {
            Model.Target.ActiveSelf.Value = ShouldShowReferenceModel(device!, tracking);
        }
    }

    // middleman touched this -lillypk
    private void WriteOffsetMiddleMan(BodyNode node, bool posed)
    {
        if (!_offsetMiddleManChecked)
        {
            _offsetMiddleMan = Slot.FindChild("OffsetMiddleMan", recursive: false);
            _offsetMiddleManChecked = true;
        }
        var middle = _offsetMiddleMan;
        if (middle == null || middle.IsDestroyed)
            return;

        float3 middlePosition = float3.Zero;
        floatQ middleRotation = floatQ.Identity;
        if (posed && node.IsController())
        {
            // both parts are local to this slot, which is in controller space: position shifts along
            // the controller's own axes, rotation postmultiplies in the same frame -lillypk
            var chirality = node.GetChirality();
            middlePosition = HandOffsetPose.Position(chirality);
            middleRotation = HandOffsetPose.Rotation(chirality);
        }
        middle.LocalPosition.SetValueSilently(middlePosition, change: true);
        middle.LocalRotation.SetValueSilently(middleRotation, change: true);
    }

    public void AfterInputUpdate()
    {
    }

    // a body puck the runtime only predicts, a pose but no fix, drives on for a second then lets go. held longer that
    // pose is just where the puck last was and the body stood on it for good. one that drops out for a few frames keeps
    // its last pose, no snapping off it and back. points worked out on the body have no fix to lose - xlinka
    // LUMORA_TRACKER_LETGO=0 at launch puts back a puck that drives for as long as the runtime lists a pose - xlinka
    private static readonly bool LetGo = System.Environment.GetEnvironmentVariable("LUMORA_TRACKER_LETGO") != "0";
    private const double PredictedFor = 1.0;  // s
    private const double DroppedFor = 0.25;   // s
    private double _fixAt = double.NegativeInfinity;
    private double _liveAt = double.NegativeInfinity;

    private bool BodyTrackerLive(ITracker tracker, ref bool posed)
    {
        double now = World.Time.TotalTime;
        if (posed)
        {
            if (tracker is not TrackerDevice { TrackingConfidence: < 1f } || TrackerFamilies.SendsBodyPoints(TrackerFamilies.Of(tracker.UniqueID)))
                _fixAt = now;
            if (now - _fixAt <= PredictedFor)
            {
                _liveAt = now;
                return true;
            }
            posed = false;
            _liveAt = double.NegativeInfinity;
        }
        return now - _liveAt <= DroppedFor;
    }

    private bool ShouldShowReferenceModel(ITrackedDevice device, bool isTracking)
    {
        if (ShowModelAlways.Value)
            return true;

        if (!isTracking)
            return false;

        return true;
    }

    private float3 ClampPosition(float3 pos)
    {
        const float MAX_DISTANCE = 10000f;

        if (float.IsNaN(pos.x) || float.IsInfinity(pos.x))
            pos.x = 0;
        if (float.IsNaN(pos.y) || float.IsInfinity(pos.y))
            pos.y = 0;
        if (float.IsNaN(pos.z) || float.IsInfinity(pos.z))
            pos.z = 0;

        pos.x = System.Math.Clamp(pos.x, -MAX_DISTANCE, MAX_DISTANCE);
        pos.y = System.Math.Clamp(pos.y, -MAX_DISTANCE, MAX_DISTANCE);
        pos.z = System.Math.Clamp(pos.z, -MAX_DISTANCE, MAX_DISTANCE);

        return pos;
    }

    private floatQ FilterRotation(floatQ rot)
    {
        if (float.IsNaN(rot.x) || float.IsInfinity(rot.x) ||
            float.IsNaN(rot.y) || float.IsInfinity(rot.y) ||
            float.IsNaN(rot.z) || float.IsInfinity(rot.z) ||
            float.IsNaN(rot.w) || float.IsInfinity(rot.w))
        {
            return floatQ.Identity;
        }
        return rot;
    }
}

// one offset, two branches: wrist pose for the hand, OffsetMiddleMan for everything else under the
// controller. never on the controller slot itself, the laser would get it twice there.
// rotation postmultiplies (device frame, pitches about the wrist hinge) and position is
// device-local, turned by the device rotation where it lands. while a side is camera-tracked
// both offsets read zero above; the toggles are untouched so they resume on controller pickup -lillypk
internal static class HandOffsetPose
{
    public static bool HandTrackingActive(Chirality side)
        => Engine.Current?.InputInterface?.GetHand(side) is { Feed: HandFeed.RuntimeSkeleton, IsTracking: true, CameraHand: true };

    // sliders are xyz, the device frame is not (-Z fingers, +Y thumb): permute x/y/z into it.
    // right (y,x,-z), left (-y,x,-z) — sideways mirrors, up/forward same both sides -lillypk
    public static float3 Position(Chirality side)
        => HandTrackingActive(side) ? float3.Zero : ToDeviceLocal(SettingsScreen.HandOffsetPosition, side);

    public static float3 LaserPosition(Chirality side)
        => HandTrackingActive(side) ? float3.Zero : ToDeviceLocal(SettingsScreen.LaserOffsetPosition, side);

    public static floatQ Rotation(Chirality side)
        => HandTrackingActive(side) ? floatQ.Identity : ToRotation(SettingsScreen.HandOffsetRotationDegrees, side);

    public static floatQ LaserRotation(Chirality side)
        => HandTrackingActive(side) ? floatQ.Identity : ToRotation(SettingsScreen.LaserOffsetRotationDegrees, side);

    private static float3 ToDeviceLocal(float3 s, Chirality side)
        => side == Chirality.Right
            ? new float3(s.y, s.x, -s.z)
            : new float3(-s.y, s.x, -s.z);

    private static floatQ ToRotation(Lumora.Core.Math.float3 degrees, Chirality side)
    {
        if (degrees == float3.Zero)
            return floatQ.Identity;
        if (side == Chirality.Right)
        {
            degrees.y = -degrees.y;
            degrees.z = -degrees.z;
        }
        const float degToRad = System.MathF.PI / 180f;
        return floatQ.Euler(degrees.y * degToRad, degrees.x * degToRad, degrees.z * degToRad);
    }

    public static void Apply(Chirality side, ref float3 position, ref floatQ rotation)
    {
        var offset = Position(side);
        var offsetRotation = Rotation(side);
        if (offset == float3.Zero && offsetRotation == floatQ.Identity)
            return;

        // local: turned by the wrist rotation as it stands, before the rotation offset goes on -lillypk
        position += rotation * offset;
        if (offsetRotation != floatQ.Identity)
            rotation = (rotation * offsetRotation).Normalized;
    }
}
