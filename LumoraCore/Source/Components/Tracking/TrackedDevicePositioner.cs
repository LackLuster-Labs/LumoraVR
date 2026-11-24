// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;
using Lumora.Core.Input;
using Lumora.Core.Math;
using Lumora.Core.Components.Avatar;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components;

[ComponentCategory("Users")]
[DefaultUpdateOrder(-1000000)] 
public class TrackedDevicePositioner : UserRootComponent, IInputUpdateReceiver
{
    public readonly Sync<int> DeviceIndex = null!;

    public readonly Sync<BodyNode> CorrespondingBodyNode = null!;

    // overrides DeviceIndex when set
    public readonly Sync<BodyNode?> AutoBodyNode = null!;

    public readonly Sync<bool> AlwaysRenderModel = null!;

    public readonly SyncRef<Slot> ReferenceModel = null!;

    public readonly SyncRef<Slot> BodyNodeRoot = null!;

    public readonly SyncRef<AvatarSocket> ObjectSlot = null!;

    public readonly Sync<bool> IsTracking = null!;

    public readonly Sync<bool> IsActive = null!;

    public readonly Sync<bool> CreateAvatarObjectSlot = null!;

    private UserRoot _userRoot = null!;
    private bool _isRegistered;
    private TransformStreamDriver _streamDriver = null!;
    private bool _streamDriverChecked;

    // pure read, never writes synced fields so property reads, remote or inspector, have no replication side effects
    // DeviceIndex/CorrespondingBodyNode are only written from the update path
    public ITrackedDevice TrackedDevice
    {
        get
        {
            if (!IsUnderLocalUser)
                return null!;

            var input = Engine.Current?.InputInterface;
            if (input == null)
                return null!;

            if (AutoBodyNode.Value.HasValue)
            {
                var device = input.GetBodyNode(AutoBodyNode.Value.Value);
                if (device != null && device.CorrespondingBodyNode == AutoBodyNode.Value.Value)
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
        CorrespondingBodyNode.Value = BodyNode.NONE;
        CreateAvatarObjectSlot.Value = true;
    }

    public override void OnStart()
    {
        base.OnStart();

        FindUserRoot();
        TryRegisterWithInput();
    }

    // handles late SyncRef resolution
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
        if (BodyNodeRoot.Target == null && CreateAvatarObjectSlot.Value && AutoBodyNode.Value.HasValue && IsUnderLocalUser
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
            LumoraLogger.Debug($"TrackedDevicePositioner: Registered for input on '{Slot.SlotName.Value}' (node: {AutoBodyNode.Value})");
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
        var socket = ObjectSlot.Target;
        var freed = socket?.Equipped.Target?.Node ?? BodyNode.NONE;
        if (socket != null && socket.HasEquipped)
        {
            socket.Dequip(new System.Collections.Generic.HashSet<Avatar.IAvatarEquippable>());
        }
        BodyNodeRoot.Target?.Destroy();
        if (BodyNodeRoot.Target != null)
            BodyNodeRoot.Target = null!;
        if (ObjectSlot.Target != null)
            ObjectSlot.Target = null!;
        if (freed != BodyNode.NONE)
            OfferFreedDriver(freed, socket!);
    }

    private void UpdateObjectSlot()
    {
        if (BodyNodeRoot.Target == null)
        {
            BodyNodeRoot.Target = Slot.AddSlot("BodyNode");

            var objectSlot = BodyNodeRoot.Target.AttachComponent<AvatarSocket>();
            ObjectSlot.Target = objectSlot;

        }

        if (AutoBodyNode.Value.HasValue && ObjectSlot.Target != null)
        {
            ObjectSlot.Target.Node.Value = AutoBodyNode.Value.Value;
        }
    }

    private void UpdateBodyNode()
    {
        var device = TrackedDevice;
        if (CreateAvatarObjectSlot.Value)
        {
            UpdateObjectSlot();
        }

        if (device != null && BodyNodeRoot.Target != null)
        {
            // no tracking, offset must be identity or stale desktop writes stack another bloody head height under
            // Head
            // a body tracker keeps its calibrated offset so an occluded puck doesnt flap synced writes
            if (device.IsTracking)
            {
                SetIfChanged(BodyNodeRoot.Target.LocalPosition, device.BodyNodePositionOffset);
                SetIfChanged(BodyNodeRoot.Target.LocalRotation, device.BodyNodeRotationOffset);
            }
            else if (device is not ITracker)
            {
                SetIfChanged(BodyNodeRoot.Target.LocalPosition, float3.Zero);
                SetIfChanged(BodyNodeRoot.Target.LocalRotation, floatQ.Identity);
            }

            if (ObjectSlot.Target != null)
            {
                var socket = ObjectSlot.Target;
                var node = device.CorrespondingBodyNode;
                if (socket.Node.Value != node)
                {
                    // full socket refuses the re-offer and the outgoing parts pose driver stays, so empty it first
                    // freed driver goes to an empty socket waiting for that part, like two pucks swapping joints -xlinka
                    var freed = socket.Equipped.Target?.Node ?? BodyNode.NONE;
                    if (socket.HasEquipped)
                        socket.Dequip(new System.Collections.Generic.HashSet<Avatar.IAvatarEquippable>());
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
        // tracking space belongs to the focused user. applied in another world it teleports that world's
        // head/controllers toward the focused avatar
        // overlay rigs still need tracking for the dash and detached panels
        if (World == null || World.Focus == World.WorldFocus.Background || !IsUnderLocalUser)
            return;

        var device = TrackedDevice;

        bool tracking = false;
        bool isActive = false;
        float3 pos = float3.Zero;
        floatQ rot = floatQ.Identity;
        BodyNode node = AutoBodyNode.Value ?? BodyNode.NONE;

        if (device != null)
        {
            tracking = device.IsTracking;
            isActive = device.IsDeviceActive;

            if (tracking)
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
            SetIfChanged(CorrespondingBodyNode, node);

            // resolved index goes into the synced field here so the TrackedDevice getter stays read-only
            // only with AutoBodyNode, otherwise DeviceIndex is the authored input
            if (AutoBodyNode.Value.HasValue)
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

        // TransformStreamDriver on this slot is the transport, synced writes send each pose twice
        // silent writes keep change events, Godot hook, stream sampling
        if (!_streamDriverChecked)
        {
            _streamDriver = Slot.GetComponent<TransformStreamDriver>()!;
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

        if (ReferenceModel.Target != null)
        {
            ReferenceModel.Target.ActiveSelf.Value = ShouldShowReferenceModel(device!, tracking);
        }
    }

    public void AfterInputUpdate()
    {
    }

    private bool ShouldShowReferenceModel(ITrackedDevice device, bool isTracking)
    {
        if (AlwaysRenderModel.Value)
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
