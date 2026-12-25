// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Lumora.Core;
using Lumora.Core.Components;
using Lumora.Core.Input.Actions;
using Lumora.Core.Logging;
using Lumora.Core.Math;

namespace Lumora.Core.Input;

public class InputInterface : IDisposable
{
    private class UpdateBucket
    {
        public readonly List<IInputDriver> InputDrivers = new List<IInputDriver>();
        public readonly int Order;

        public UpdateBucket(int order)
        {
            Order = order;
        }
    }

    public const float DEFAULT_USER_HEIGHT = 1.75f;
    public const float EYE_HEAD_OFFSET = 0.125f;

    private Lumora.Core.Engine _engine = null!;
    private List<IInputDriver> _inputDrivers = new List<IInputDriver>();
    private List<UpdateBucket> _inputDriverUpdateBuckets = new List<UpdateBucket>();
    private List<IInputDevice> _inputDevices = new List<IInputDevice>();
    private bool _initialized = false;

    private ITrackedDevice[] _bodyNodes = null!;

    // inert stand-ins for nodes nothing tracks
    private ITrackedDevice[] _bodyNodePlaceholders = null!;

    private List<IInputUpdateReceiver> _inputReceivers = new List<IInputUpdateReceiver>();
    private readonly HashSet<IInputUpdateReceiver> _receiverSet = new(ReferenceEqualityComparer.Instance);
    private int _receiverRemovals;

    public TrackingSpace GlobalTrackingSpace { get; private set; } = new TrackingSpace();

    public Mouse Mouse { get; private set; } = null!;
    public Keyboard Keyboard { get; private set; } = null!;

    public Gamepad Gamepad { get; private set; } = null!;
    public PeripheralInput Peripherals { get; } = new();

    public Worn.WornDevices Worn { get; }

    // everything above the driver layer reads THIS, never a raw key or button. bindings are a user setting
    public InputBindingMap Actions { get; private set; } = null!;

    // pad look stick view turn and the pad's dash cursor
    // both step right after the action pass, both idle in a headset
    public StickLook StickLook { get; } = new StickLook();
    public PadCursor PadCursor { get; } = new PadCursor();
    public DesktopViewZoom ViewZoom { get; } = new DesktopViewZoom();

    // VR devices, legacy compatibility
    public VRController LeftController { get; private set; } = null!;
    public VRController RightController { get; private set; } = null!;
    public HeadDevice HeadDevice { get; private set; } = null!;
    // face/lip tracking, filled by a hardware hook. never null, untracked and all zero until then
    public MouthDevice MouthDevice { get; private set; } = null!;

    public HandDevice? LeftHand { get; private set; }
    public HandDevice? RightHand { get; private set; }
    public HandDevicePoseSource HandPoseSource { get; } = new HandDevicePoseSource();

    public HandDevice? GetHand(Chirality side)
        => side == Chirality.Left ? LeftHand : side == Chirality.Right ? RightHand : null;

    // synced from the VR drivers
    public bool VR_Active => IsVRActive;
    public float UserHeight { get; set; } = DEFAULT_USER_HEIGHT;

    public bool IsDashboardOpen { get; set; }

    // the hand the simple menu rides, None while it stands in front or is closed. that hand has no beam and its trigger
    // does nothing
    public Chirality MenuHand { get; set; }

    public bool IsPlatformDashboardOpen => _vrDrivers.Any(d => d.IsVRActive && d.IsPlatformDashboardOpen);

    public IClipboardText? ClipboardText { get; set; }

    // null where pictures cant go on the clipboard, Android
    public IClipboardImage? ClipboardImage { get; set; }

    // null without native file dialogs, see IFileDialogs
    public IFileDialogs? FileDialogs { get; set; }

    public IViewColorSampler? ViewColorSampler { get; set; }

    public IViewCapture? ViewCapture { get; set; }

    // the browser a confirmed link opens in, null where theres none to hand it to
    public IBrowserOpener? Browser { get; set; }

    // The capture renders the world without private UI. Keep the last completed
    // image for callers that cannot wait for the next render.
    private byte[]? _lastWorldView;
    private World? _lastWorldViewOwner;
    private int _lastWorldViewWidth;
    private int _lastWorldViewHeight;

    public bool TryCaptureWorldView(int width, int height, out byte[] jpeg, bool allowCached = true)
    {
        jpeg = System.Array.Empty<byte>();
        var world = Engine.Current?.WorldManager?.FocusedWorld;
        if (!ReferenceEquals(world, _lastWorldViewOwner))
        {
            _lastWorldViewOwner = world;
            _lastWorldView = null;
        }
        var capture = ViewCapture;
        if (capture == null)
            return false;
        if (capture.TryCapture(width, height, out var fresh) && fresh != null && fresh.Length > 0)
        {
            _lastWorldView = fresh;
            _lastWorldViewWidth = width;
            _lastWorldViewHeight = height;
            jpeg = fresh;
            return true;
        }
        if (!allowCached || _lastWorldView == null || _lastWorldView.Length == 0
            || _lastWorldViewWidth != width || _lastWorldViewHeight != height)
            return false;
        jpeg = _lastWorldView;
        return true;
    }

    public bool DesktopCursorRayValid { get; private set; }
    public float3 DesktopCursorRayOrigin { get; private set; }
    public float3 DesktopCursorRayDirection { get; private set; }

    public void SetDesktopCursorRay(bool valid, float3 origin, float3 direction)
    {
        DesktopCursorRayValid = valid;
        DesktopCursorRayOrigin = origin;
        DesktopCursorRayDirection = direction;
    }

    private readonly HashSet<object> _cursorFreeOwners = new();

    public bool CursorFree
    {
        get
        {
            lock (_cursorFreeOwners)
            {
                if (_cursorFreeOwners.Count == 0)
                    return false;
            }
            return !IsVRActive;
        }
    }

    public void SetCursorFree(object owner, bool free)
    {
        lock (_cursorFreeOwners)
        {
            if (free)
                _cursorFreeOwners.Add(owner);
            else
                _cursorFreeOwners.Remove(owner);
        }
    }

    private readonly HashSet<object> _cursorPinOwners = new();

    // a free cursor held on its spot while the mouse turns something, the motion still comes through and the pointer
    // stays where it was
    public bool CursorPinned
    {
        get
        {
            lock (_cursorPinOwners)
            {
                if (_cursorPinOwners.Count == 0)
                    return false;
            }
            return CursorFree;
        }
    }

    public void SetCursorPinned(object owner, bool pinned)
    {
        lock (_cursorPinOwners)
        {
            if (pinned)
                _cursorPinOwners.Add(owner);
            else
                _cursorPinOwners.Remove(owner);
        }
    }

    private readonly bool[] _userspaceLaserActive = new bool[3];
    private readonly bool[] _userspaceLaserHasTarget = new bool[3];
    private readonly float[] _userspaceLaserHitDistance = { float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity };

    public void SetUserspaceLaserActive(Chirality side, bool active, bool hasTarget)
    {
        int i = (int)side;
        if (i < 0 || i >= _userspaceLaserActive.Length) return;
        _userspaceLaserActive[i] = active;
        _userspaceLaserHasTarget[i] = hasTarget;
    }

    // distance along the hand ray to this frame's userspace laser hit, +inf for no hit
    public void SetUserspaceLaserHit(Chirality side, float distance)
    {
        int i = (int)side;
        if (i < 0 || i >= _userspaceLaserHitDistance.Length) return;
        _userspaceLaserHitDistance[i] = SaneDistance(distance);
    }

    private static float SaneDistance(float distance)
    {
        if (float.IsNaN(distance) || distance < 0f)
            return float.PositiveInfinity;
        return distance;
    }

    // hand claimed for its buttons, eg a viewfinder or camera shutter
    // while claimed the tool and beam get no trigger or secondary, grip still works
    // one claim per hand, only the claiming owner releases it
    private readonly object?[] _handClaims = new object?[3];

    public void ClaimHand(Chirality side, object owner)
    {
        int i = (int)side;
        if (i >= 0 && i < _handClaims.Length)
            _handClaims[i] = owner;
    }

    public void ReleaseHand(Chirality side, object owner)
    {
        int i = (int)side;
        if (i >= 0 && i < _handClaims.Length && ReferenceEquals(_handClaims[i], owner))
            _handClaims[i] = null;
    }

    public bool IsHandClaimed(Chirality side)
    {
        int i = (int)side;
        return i >= 0 && i < _handClaims.Length && (_handClaims[i] != null || MenuHand == side && side != Chirality.None);
    }

    public bool IsUserspaceLaserActive(Chirality side)
    {
        int i = (int)side;
        return i >= 0 && i < _userspaceLaserActive.Length && _userspaceLaserActive[i];
    }

    public bool UserspaceLaserHasTarget(Chirality side)
    {
        int i = (int)side;
        return i >= 0 && i < _userspaceLaserHasTarget.Length && _userspaceLaserHasTarget[i];
    }

    public float UserspaceLaserHitDistance(Chirality side)
    {
        int i = (int)side;
        return i >= 0 && i < _userspaceLaserHitDistance.Length ? _userspaceLaserHitDistance[i] : float.PositiveInfinity;
    }

    public bool IsAnyUserspaceLaserActive => !IsVRActive && (_userspaceLaserActive[1] || _userspaceLaserActive[2]);

    public float DesktopCameraFovY { get; private set; } = 70f;
    public float DesktopViewportAspect { get; private set; } = 16f / 9f;
    public float3 DesktopCameraPosition { get; private set; }
    public floatQ DesktopCameraRotation { get; private set; } = floatQ.Identity;
    public bool DesktopCameraPoseValid { get; private set; }

    public void SetDesktopViewInfo(float fovYDegrees, float aspect, float3 cameraPosition, floatQ cameraRotation)
    {
        if (fovYDegrees > 1f)
            DesktopCameraFovY = fovYDegrees;
        if (aspect > 0.1f)
            DesktopViewportAspect = aspect;
        DesktopCameraPosition = cameraPosition;
        DesktopCameraRotation = cameraRotation;
        DesktopCameraPoseValid = true;
    }

    public bool DesktopCameraHasOverride { get; private set; }

    public void SetDesktopCameraOverride(bool hasOverride) => DesktopCameraHasOverride = hasOverride;

    // aim off the CAMERA while true, head is the avatars simulated head, neck-limited in orbit, still in free cam -xlinka
    public bool DesktopExternalCameraAim => !IsVRActive && DesktopCameraHasOverride && DesktopCameraPoseValid;

    // desktop view squared on a panel, points with the free cursor like the dash
    // no hand beam, it would cut across the panel from behind the view
    public bool DesktopViewOnPanel { get; set; }

    // metres from the lens to that panels plane while it is focused, things spawned meanwhile land on it -xlinka
    public float DesktopViewPanelDistance { get; set; }

    // free camera measures carry distance from its lens, not the avatar's hand -xlinka
    public bool DesktopFreeCamera { get; set; }

    // built from the camera pose + projection the platform pushes each frame, follows whichever camera is rendering
    public bool TryGetDesktopViewRay(in float2 viewCoord, out float3 origin, out float3 direction)
    {
        origin = DesktopCameraPosition;
        direction = float3.Backward;
        if (!DesktopCameraPoseValid)
            return false;

        // camera looks down local -Z, image plane at z = -1
        // half extents = tan(fov/2) vertical, times aspect horizontal
        float tanHalfFov = MathF.Tan(DesktopCameraFovY * 0.5f * (MathF.PI / 180f));
        var local = new float3(
            viewCoord.x * tanHalfFov * DesktopViewportAspect,
            viewCoord.y * tanHalfFov,
            -1f);

        float3 world = DesktopCameraRotation * local;
        float length = world.Length;
        if (length <= 0.0001f)
            return false;

        direction = world / length;
        return true;
    }

    public float3 GlobalTrackingOffset { get; set; } = float3.Zero;
    public float3 CustomTrackingOffset { get; set; } = float3.Zero;

    public DisplayMetrics Display { get; } = new DisplayMetrics();

    public IVRDriver? ActiveVRDriver => _vrDrivers.FirstOrDefault(d => d.IsVRActive);

    private IKeyboardDriver _keyboardDriver = null!;
    private IMouseDriver _mouseDriver = null!;
    private IGamepadDriver _gamepadDriver = null!;
    private List<IVRDriver> _vrDrivers = new List<IVRDriver>();
    private HashSet<string> _loggedBodyNodeAssignments = new HashSet<string>();

    public int InputDeviceCount => _inputDevices.Count;

    public bool IsVRActive => _vrDrivers.Any(d => d.IsVRActive);

    public bool IsHeadsetFocused { get; private set; } = true;

    public void ReportHeadsetFocus(bool focused) => IsHeadsetFocused = focused;

    public bool IsWindowFocused { get; private set; } = true;

    public void ReportWindowFocus(bool focused) => IsWindowFocused = focused;

    // false once the desktop cursor is off the game window, a locked cursor always counts as on it
    public bool IsCursorInWindow { get; private set; } = true;

    public void ReportCursorInWindow(bool inside) => IsCursorInWindow = inside;

    public HeadOutputDevice CurrentHeadOutputDevice
    {
        get
        {
            if (_vrDrivers.Any(d => d.IsVRActive))
                return HeadOutputDevice.VR;
            return HeadOutputDevice.Screen;
        }
    }

    public bool SyncTrackingSpaceToFocusedLocalUser()
    {
        var user = _engine?.WorldManager?.FocusedWorld?.LocalUser;
        UserRoot root = user?.Root!;
        if (root == null || root.IsDestroyed || root.Slot == null)
        {
            // a focused user with no body has the headset origin and the dash on the world origin so the hands go there
            // too. left on the dead roots last pose every dash beam leaves from wherever that body was, far ones and all
            if (user != null)
            {
                GlobalTrackingSpace.Position = float3.Zero;
                GlobalTrackingSpace.Rotation = floatQ.Identity;
                GlobalTrackingSpace.Scale = 1f;
            }
            return false;
        }

        var space = root.TrackingSpaceSlot;
        if (!ReferenceEquals(GlobalTrackingSpace.Space, space))
            GlobalTrackingSpace.Space = space;
        return true;
    }

    public InputInterface()
    {
        Worn = new Worn.WornDevices(this);
    }

    public async Task InitializeAsync()
    {
        if (_initialized)
            return;

        _engine = Engine.Current;

        InitializeBodyNodes();

        Keyboard = new Keyboard();
        RegisterInputDevice(Keyboard, "Keyboard");

        LeftController = new VRController(VRControllerSide.Left);
        RightController = new VRController(VRControllerSide.Right);
        HeadDevice = new HeadDevice();
        MouthDevice = new MouthDevice();

        // pad device exists from the start. plugging one in mid-session flips IsConnected and its bindings go live,
        // nothing rebuilt or rebound
        Gamepad = new Gamepad();
        RegisterInputDevice(Gamepad, "Gamepad");

        Actions = new InputBindingMap(this);
        LoadBindingOverrides();

        _initialized = true;

        await Task.CompletedTask;
        Logger.Log("InputInterface: Initialized successfully");
    }

    private void InitializeBodyNodes()
    {
        _bodyNodes = new ITrackedDevice[(int)BodyNode.END];
        _bodyNodePlaceholders = new ITrackedDevice[(int)BodyNode.END];

        foreach (BodyNode bodyNode in Enum.GetValues(typeof(BodyNode)))
        {
            if (bodyNode == BodyNode.NONE || bodyNode == BodyNode.END)
                continue;

            int index = (int)bodyNode;
            if (index >= 0 && index < _bodyNodes.Length)
            {
                var trackedObject = new TrackedObject();
                trackedObject.Initialize(this, index, bodyNode.ToString());
                trackedObject.CorrespondingBodyNode = bodyNode;
                trackedObject.IsDeviceActive = false;
                _bodyNodes[index] = trackedObject;
                _bodyNodePlaceholders[index] = trackedObject;
            }
        }
    }

    #region Body Node Access

    public ITrackedDevice GetBodyNode(BodyNode node)
    {
        int index = (int)node;
        if (index < 0 || index >= _bodyNodes.Length)
            return null!;
        return _bodyNodes[index];
    }

    // zero placeholders only, zeroing a drivers device turns every finger and palm off a frame after assignment -xlinka
    private void UpdateBodyNodeAssignments()
    {
        for (int index = 1; index < _bodyNodes.Length; index++)
        {
            var placeholder = _bodyNodePlaceholders[index];
            if (placeholder is TrackedObject inert)
            {
                inert.IsDeviceActive = false;
                inert.IsTracking = false;
            }

            var current = _bodyNodes[index];
            // a remapped or disabled puck that's still tracking must not keep its old node
            if (!ReferenceEquals(current, placeholder) &&
                (current == null || !current.IsDeviceActive || !current.IsTracking
                 || (int)current.CorrespondingBodyNode != index))
            {
                _bodyNodes[index] = placeholder;
            }
        }

        foreach (var device in _inputDevices)
        {
            if (device is ITrackedDevice trackedDevice &&
                trackedDevice.CorrespondingBodyNode != BodyNode.NONE &&
                trackedDevice.IsDeviceActive &&
                trackedDevice.IsTracking)
            {
                int index = (int)trackedDevice.CorrespondingBodyNode;
                if (index >= 0 && index < _bodyNodes.Length)
                {
                    var existing = _bodyNodes[index];
                    if (existing == null ||
                        !existing.IsDeviceActive ||
                        !existing.IsTracking ||
                        existing.Priority < trackedDevice.Priority)
                    {
                        _bodyNodes[index] = trackedDevice;
                        var logKey = $"{device.Name}_{trackedDevice.CorrespondingBodyNode}";
                        if (!_loggedBodyNodeAssignments.Contains(logKey))
                        {
                            _loggedBodyNodeAssignments.Add(logKey);
                            Logger.Debug($"InputInterface: Assigned device '{device.Name}' to body node {trackedDevice.CorrespondingBodyNode}");
                        }
                    }
                }
            }
        }

        UpdateBodyNodeFromVRDevice(HeadDevice, BodyNode.Head);
        UpdateBodyNodeFromVRDevice(LeftController, BodyNode.LeftController);
        UpdateBodyNodeFromVRDevice(RightController, BodyNode.RightController);
    }

    private void UpdateBodyNodeFromVRDevice(IInputDevice device, BodyNode node)
    {
        if (device == null || !device.IsDeviceActive)
            return;

        int index = (int)node;
        if (index < 0 || index >= _bodyNodes.Length)
            return;

        if (_bodyNodes[index] is TrackedObject trackedObj)
        {
            if (device is HeadDevice head)
            {
                trackedObj.RawPosition = new float3(head.Position.X, head.Position.Y, head.Position.Z);
                trackedObj.RawRotation = new floatQ(head.Rotation.X, head.Rotation.Y, head.Rotation.Z, head.Rotation.W);
                trackedObj.IsTracking = head.IsTracked;
                trackedObj.IsDeviceActive = true;
                trackedObj.TrackingSpace = GlobalTrackingSpace;
            }
            else if (device is VRController controller)
            {
                trackedObj.RawPosition = new float3(controller.Position.X, controller.Position.Y, controller.Position.Z);
                trackedObj.RawRotation = new floatQ(controller.Rotation.X, controller.Rotation.Y, controller.Rotation.Z, controller.Rotation.W);
                trackedObj.IsTracking = controller.IsTracked;
                trackedObj.IsDeviceActive = true;
                trackedObj.TrackingSpace = GlobalTrackingSpace;

                var handNode = node == BodyNode.LeftController ? BodyNode.LeftHand : BodyNode.RightHand;
                int handIndex = (int)handNode;
                if (handIndex >= 0 && handIndex < _bodyNodes.Length && _bodyNodes[handIndex] is TrackedObject handObj)
                {
                    handObj.RawPosition = trackedObj.RawPosition;
                    handObj.RawRotation = trackedObj.RawRotation;
                    handObj.IsTracking = trackedObj.IsTracking;
                    handObj.IsDeviceActive = true;
                    handObj.TrackingSpace = GlobalTrackingSpace;
                }
            }
        }
    }

    #endregion

    #region Input Update Receivers

    public void RegisterInputEventReceiver(IInputUpdateReceiver receiver)
    {
        lock (_pendingLock)
        {
            if (_receiverSet.Add(receiver))
                _inputReceivers.Add(receiver);
        }
    }

    public void UnregisterInputEventReceiver(IInputUpdateReceiver receiver)
    {
        lock (_pendingLock)
        {
            if (_receiverSet.Remove(receiver))
            {
                _inputReceivers.Remove(receiver);
                _receiverRemovals++;
            }
            ForgetPending(receiver);
        }
    }

    // under the lock only once a removal has happened since the caller's check
    private bool StillRegistered(IInputUpdateReceiver receiver, int removalsSeen)
    {
        if (System.Threading.Volatile.Read(ref _receiverRemovals) == removalsSeen)
            return true;
        lock (_pendingLock)
            return _receiverSet.Contains(receiver);
    }

    #endregion

    #region Driver Registration

    private readonly List<IFaceSource> _faceSources = new();

    public void AddFaceSource(IFaceSource source)
    {
        if (!_faceSources.Contains(source))
            _faceSources.Add(source);
    }

    // null = this machine has no such source
    public IFaceSource? FaceSource(FaceSourceKind kind)
    {
        foreach (var source in _faceSources)
        {
            if (source.Kind == kind)
                return source;
        }
        return null;
    }

    public IBodyTrackingDriver? GetBodyTrackingDriver(BodyTrackingSource source)
    {
        foreach (var driver in _inputDrivers)
        {
            if (driver is IBodyTrackingDriver body && body.Source == source)
                return body;
        }
        return null;
    }

    public void RegisterInputDriver(IInputDriver driver)
    {
        _inputDrivers.Add(driver);
        if (driver is IFaceSource face)
            AddFaceSource(face);
        driver.RegisterInputs(this);

        UpdateBucket bucket = _inputDriverUpdateBuckets.FirstOrDefault(b => b.Order == driver.UpdateOrder)!;
        if (bucket == null)
        {
            bucket = new UpdateBucket(driver.UpdateOrder);
            _inputDriverUpdateBuckets.Add(bucket);
            _inputDriverUpdateBuckets.Sort((a, b) => a.Order.CompareTo(b.Order));
        }
        bucket.InputDrivers.Add(driver);

        Logger.Debug($"InputInterface: Registered driver with UpdateOrder {driver.UpdateOrder}");
    }

    public void RegisterKeyboardDriver(IKeyboardDriver keyboardDriver)
    {
        if (_keyboardDriver != null)
            throw new InvalidOperationException("Keyboard Driver is already registered");

        _keyboardDriver = keyboardDriver;
        Logger.Debug("InputInterface: Keyboard driver registered");
    }

    public void RegisterMouseDriver(IMouseDriver mouseDriver)
    {
        if (_mouseDriver != null)
            throw new InvalidOperationException("Mouse Driver already registered!");

        Mouse = new Mouse();
        RegisterInputDevice(Mouse, "Mouse");
        _mouseDriver = mouseDriver;

        Logger.Debug("InputInterface: Mouse driver registered");
    }

    // optional. without a driver the Gamepad never connects and pad bindings stay inert
    public void RegisterGamepadDriver(IGamepadDriver gamepadDriver)
    {
        if (_gamepadDriver != null)
            throw new InvalidOperationException("Gamepad Driver already registered!");

        _gamepadDriver = gamepadDriver;
        Logger.Debug("InputInterface: Gamepad driver registered");
    }

    public IGamepadDriver GetGamepadDriver() => _gamepadDriver;

    public event Action<IInputDevice>? InputDeviceAdded;

    public void RegisterInputDevice(IInputDevice device, string name)
    {
        int deviceIndex = _inputDevices.Count;
        _inputDevices.Add(device);
        device.Initialize(this, deviceIndex, name);

        Logger.Debug($"InputInterface: Registered device '{name}' (index {deviceIndex})");

        if (device is ITracker tracker)
        {
            try
            {
                if (TrackerMappingStore.TryApply(tracker))
                    Logger.Debug($"InputInterface: applied saved mapping to tracker '{name}'");
            }
            catch (Exception ex)
            {
                Logger.Error($"InputInterface: failed applying saved tracker mapping for '{name}': {ex.Message}");
            }
        }

        if (device is HandDevice hand)
        {
            if (hand.Side == Chirality.Left)
                LeftHand = hand;
            else if (hand.Side == Chirality.Right)
                RightHand = hand;
            HandPoseSource.Attach(hand);
        }

        InputDeviceAdded?.Invoke(device);
    }

    public T CreateDevice<T>(string name) where T : IInputDevice, new()
    {
        var device = new T();
        RegisterInputDevice(device, name);
        return device;
    }

    public void RegisterVRDriver(IVRDriver vrDriver)
    {
        if (!_vrDrivers.Contains(vrDriver))
        {
            _vrDrivers.Add(vrDriver);

            if (!_inputDevices.Contains(LeftController))
            {
                RegisterInputDevice(LeftController, "LeftController");
                RegisterInputDevice(RightController, "RightController");
                RegisterInputDevice(HeadDevice, "HeadDevice");
            }

            // VR drivers that are also input drivers create the TrackedObjects
            if (vrDriver is IInputDriver inputDriver)
            {
                RegisterInputDriver(inputDriver);
                Logger.Debug($"InputInterface: VR driver '{vrDriver.VRSystemName}' registered as IInputDriver");
            }
            else
            {
                Logger.Debug($"InputInterface: VR driver '{vrDriver.VRSystemName}' registered (legacy only)");
            }
        }
    }

    #endregion

    #region Update Loop

    public void ProcessInput(double deltaTime)
    {
        if (!_initialized)
            return;

        UpdateInputs((float)deltaTime);
    }

    // per-receiver cost by component type. receivers get QUEUED via RunSynchronously, never inline, so work runs in
    // World.Update's sync drain and shows as networking cost, ffs -xlinka
    private readonly Dictionary<Type, ReceiverCost> _receiverCosts = new();
    private readonly object _receiverCostLock = new();

    public static bool ProfileReceivers;

    private sealed class ReceiverCost
    {
        public double Ms;
        public int Count;
    }

    public readonly struct ReceiverProfileEntry
    {
        public readonly string Name;
        public readonly double Ms;
        public readonly int Count;
        public ReceiverProfileEntry(string name, double ms, int count) { Name = name; Ms = ms; Count = count; }
    }

    public void CollectReceiverProfile(List<ReceiverProfileEntry> into)
    {
        lock (_receiverCostLock)
        {
            foreach (var pair in _receiverCosts)
            {
                if (pair.Value.Count > 0)
                    into.Add(new ReceiverProfileEntry(pair.Key.Name + " (input)", pair.Value.Ms, pair.Value.Count));
            }
        }
    }

    // zeroed when callbacks are QUEUED, read after the world drains the queue, same frame
    // Engine.Update runs ProcessInput before WorldManager.Update
    private void ResetReceiverProfile()
    {
        lock (_receiverCostLock)
        {
            foreach (var bucket in _receiverCosts.Values)
            {
                bucket.Ms = 0;
                bucket.Count = 0;
            }
        }
    }

    private void RecordReceiverCost(IInputUpdateReceiver receiver, long ticks)
    {
        var type = receiver.GetType();
        double ms = ticks * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        lock (_receiverCostLock)
        {
            if (!_receiverCosts.TryGetValue(type, out var bucket))
            {
                bucket = new ReceiverCost();
                _receiverCosts[type] = bucket;
            }
            bucket.Ms += ms;
            bucket.Count++;
        }
    }

    public void UpdateInputs(float deltaTime)
    {
        if (ProfileReceivers)
            ResetReceiverProfile();

        SyncTrackingSpaceToFocusedLocalUser();

        foreach (var bucket in _inputDriverUpdateBuckets)
        {
            foreach (var driver in bucket.InputDrivers)
            {
                driver.UpdateInputs(deltaTime);
            }
        }

        if (_mouseDriver != null && Mouse != null)
        {
            _mouseDriver.UpdateMouse(Mouse);
        }

        if (_keyboardDriver != null && Keyboard != null)
        {
            _keyboardDriver.UpdateKeyboard(Keyboard);
        }

        foreach (var vrDriver in _vrDrivers)
        {
            vrDriver.UpdateVRDevices(LeftController, RightController, HeadDevice);
        }

        if (_gamepadDriver != null && Gamepad != null)
        {
            _gamepadDriver.UpdateGamepad(Gamepad, deltaTime);
        }

        // grip/trigger hysteresis, deep trigger edges and menu charge step here once, after every driver wrote raw
        // values
        // VR driver is registered on two interfaces and writes twice a frame ffs, so the edges cant live in it -xlinka
        LeftController?.Advance(deltaTime, RightController);
        RightController?.Advance(deltaTime, LeftController);

        UpdateBodyNodeAssignments();

        // actions resolve AFTER devices have this frames hardware, BEFORE any read, receivers and components match
        UpdateActionGates();
        Actions?.Evaluate(deltaTime);
        Lumora.Core.Components.Interaction.DesktopAutoscroll.Step(this, deltaTime);
        StepPadLook(deltaTime);
        ViewZoom.Step(this);
        RespawnOnKey();
        Management.WorldKeys.Step(Actions);
        Audio.MicTalk.Step(Actions);
        Worn.Step(deltaTime);

        // TrackedDeviceDriver updates slots in the before pass
        DispatchInputReceivers(before: true);

        DispatchInputReceivers(before: false);
    }

    // lives here not on the body, a broken body is when the respawn key is needed -xlinka
    private void RespawnOnKey()
    {
        if (Actions?.Locomotion.Respawn.Pressed != true)
            return;
        var world = Engine.Current?.WorldManager?.FocusedWorld;
        if (world == null || world.IsDestroyed || world.IsUserspace || world.LocalUser == null)
            return;
        world.RunSynchronously(world.RequestLocalRespawn);
    }

    private void UpdateActionGates()
    {
        var actions = Actions;
        if (actions == null)
            return;

        actions.TextFocusHeld = Helio.UI.TextInput.Focused != null || Lumora.Core.Components.UI.DashWindowPanel.TakesKeys
            || Lumora.Core.Components.UI.UserspaceDashboard.LocalInstance?.KeyScreen is Lumora.Core.Components.UI.IDashboardKeyInput { HasFieldFocus: true };

        actions.Menu.Set.Asserting = IsDashboardOpen;
    }

    private void StepPadLook(float deltaTime)
    {
        var actions = Actions;
        if (actions == null)
            return;
        bool screen = !IsVRActive;
        StickLook.Step(screen ? actions.Locomotion.Look.Value : float2.Zero, deltaTime, EngineSettings.StickLookSpeed, EngineSettings.InvertStickLook);

        var mouse = Mouse;
        bool moved = mouse != null && mouse.Position.Delta != float2.Zero;
        var at = new float2(0.5f, 0.5f);
        if (mouse != null && Display.Known)
        {
            var window = Display.Window;
            var origin = Display.WindowPosition;
            at = new float2((mouse.Position.Value.x - origin.x) / window.x, (mouse.Position.Value.y - origin.y) / window.y);
        }
        PadCursor.Step(screen && IsDashboardOpen, actions.Menu.Point.Value, deltaTime, DesktopViewportAspect, moved, at);
    }

    private void LoadBindingOverrides()
    {
        try
        {
            // an override migrated to this map's keys is saved back right away, the old form is only read once
            if (InputBindingStore.Apply(Actions, Settings.ReadValue<string>(InputBindingStore.SettingsKey, string.Empty)))
                SaveBindingOverrides();
            Actions.Vehicles.Load();
        }
        catch (Exception ex)
        {
            Logger.Warn($"InputInterface: failed to load control bindings, using defaults: {ex.Message}");
        }
    }

    // for when the stored overrides got replaced under the map, settings file restored
    // reset to stock first so an action the new set doesnt touch drops the old override
    public void ReloadBindingOverrides()
    {
        if (Actions == null)
            return;
        Actions.ResetAllToDefaults();
        LoadBindingOverrides();
    }

    // saved on change not on exit like other settings, a rebind of the menu key is a trap with no preview till quit -xlinka
    public void SaveBindingOverrides()
    {
        try
        {
            if (Actions != null)
                Settings.WriteValue(InputBindingStore.SettingsKey, InputBindingStore.Serialize(Actions));
        }
        catch (Exception ex)
        {
            Logger.Warn($"InputInterface: failed to save control bindings: {ex.Message}");
        }
    }

    private void DispatchInputReceivers(bool before)
    {
        // snapshot, receivers can unregister or die in teardown. dispatch in update order not registration
        // positioners at -1000000 write body-node slots before pose nodes at -7500, nested pose nodes parent-first
        var snapshot = _dispatching ? new List<IInputUpdateReceiver>() : _dispatchSnapshot;
        bool outermost = !_dispatching;
        _dispatching = true;
        try
        {
            int removals;
            lock (_pendingLock)
            {
                snapshot.Clear();
                snapshot.AddRange(_inputReceivers);
                removals = _receiverRemovals;
            }
            snapshot.Sort(ByUpdateOrder);
            foreach (var receiver in snapshot)
            {
                if (!StillRegistered(receiver, removals))
                    continue;
                if (ShouldPruneInputReceiver(receiver))
                {
                    UnregisterInputEventReceiver(receiver);
                    continue;
                }

                InvokeInputReceiver(receiver, before);

                if (ShouldPruneInputReceiver(receiver))
                {
                    UnregisterInputEventReceiver(receiver);
                }
            }
            QueueFilledBatches();
        }
        finally
        {
            if (outermost)
            {
                snapshot.Clear();
                _dispatching = false;
            }
        }
    }

    private static readonly Comparison<IInputUpdateReceiver> ByUpdateOrder = (a, b) =>
    {
        int orderA = (a as Component)?.UpdateOrder ?? 0;
        int orderB = (b as Component)?.UpdateOrder ?? 0;
        return orderA.CompareTo(orderB);
    };

    private readonly List<IInputUpdateReceiver> _dispatchSnapshot = new();
    private bool _dispatching;

    private static bool ShouldPruneInputReceiver(IInputUpdateReceiver receiver)
    {
        if (receiver == null)
            return true;

        if (receiver is IWorldElement worldElement)
        {
            var world = worldElement.World;
            return worldElement.IsDestroyed ||
                   world == null ||
                   world.IsDisposed ||
                   world.IsDestroyed ||
                   world.ReferenceController == null;
        }

        return false;
    }

    // own-body writes bypass perms, allocation and UserRoot ownership arent wired yet during state replay, else
    // denied every frame, flooding the log. remote bodies are validated separately on the host -xlinka
    private void InvokeNow(IInputUpdateReceiver receiver, bool before)
    {
        var permissions = (receiver as IWorldElement)?.World?.DataModelPermissions;
        using var bypass = permissions?.EnterSystemBypass();
        InvokeCallback(receiver, before);
    }

    private void InvokeCallback(IInputUpdateReceiver receiver, bool before)
    {
        try
        {
            if (ProfileReceivers)
            {
                long start = System.Diagnostics.Stopwatch.GetTimestamp();
                if (before)
                    receiver.BeforeInputUpdate();
                else
                    receiver.AfterInputUpdate();
                RecordReceiverCost(receiver, System.Diagnostics.Stopwatch.GetTimestamp() - start);
            }
            else if (before)
            {
                receiver.BeforeInputUpdate();
            }
            else
            {
                receiver.AfterInputUpdate();
            }
        }
        catch (Exception ex)
        {
            Logger.Error($"InputInterface: Error in {(before ? "BeforeInputUpdate" : "AfterInputUpdate")}: {ex.Message}");
        }
    }

    private void InvokeInputReceiver(IInputUpdateReceiver receiver, bool before)
    {
        // these callbacks write Sync state, so queue them on the world's sync queue
        // writes then run under the world's implementer lock, no cross-thread lock violations
        if (receiver is IWorldElement worldElement &&
            worldElement.World != null &&
            !worldElement.World.IsDisposed &&
            !worldElement.World.IsDestroyed &&
            worldElement.World.State == World.WorldState.Running)
        {
            var world = worldElement.World;
            var batches = before ? _beforeBatches : _afterBatches;
            lock (_pendingLock)
            {
                if (!batches.TryGetValue(world, out var batch))
                {
                    batch = new ReceiverBatch(this, world, before);
                    batches[world] = batch;
                }
                // still queued from an earlier frame, it runs once with what it holds
                if (batch.Queued)
                    return;
                if (!batch.Filled)
                {
                    batch.Filled = true;
                    _filledBatches.Add(batch);
                }
                if (batch.Members.Add(receiver))
                    batch.Receivers.Add(receiver);
            }
            return;
        }

        InvokeNow(receiver, before);
    }

    // one call per world and phase, a background world at 10 Hz would run every backed-up call in one update -xlinka
    private sealed class ReceiverBatch
    {
        public readonly InputInterface Owner;
        public readonly World World;
        public readonly bool Before;
        public readonly Action Run;
        public List<IInputUpdateReceiver> Receivers = new();
        public List<IInputUpdateReceiver> Running = new();
        public readonly HashSet<IInputUpdateReceiver> Members = new(ReferenceEqualityComparer.Instance);
        public bool Filled;
        public bool Queued;

        public ReceiverBatch(InputInterface owner, World world, bool before)
        {
            Owner = owner;
            World = world;
            Before = before;
            Run = Execute;
        }

        private void Execute() => Owner.RunBatch(this);
    }

    private readonly Dictionary<World, ReceiverBatch> _beforeBatches = new();
    private readonly Dictionary<World, ReceiverBatch> _afterBatches = new();
    private readonly List<ReceiverBatch> _filledBatches = new();
    private readonly List<ReceiverBatch> _queueing = new();
    private readonly List<World> _goneWorlds = new();
    private readonly object _pendingLock = new();

    private void QueueFilledBatches()
    {
        lock (_pendingLock)
        {
            foreach (var batch in _filledBatches)
            {
                batch.Filled = false;
                batch.Queued = true;
            }
            _queueing.AddRange(_filledBatches);
            _filledBatches.Clear();
            DropGoneWorlds(_beforeBatches);
            DropGoneWorlds(_afterBatches);
        }
        foreach (var batch in _queueing)
            batch.World.RunSynchronously(batch.Run);
        _queueing.Clear();
    }

    // a world disposed with its batch still queued never drains it
    private void DropGoneWorlds(Dictionary<World, ReceiverBatch> batches)
    {
        foreach (var world in batches.Keys)
        {
            if (world.IsDisposed || world.IsDestroyed)
                _goneWorlds.Add(world);
        }
        foreach (var world in _goneWorlds)
            batches.Remove(world);
        _goneWorlds.Clear();
    }

    private void RunBatch(ReceiverBatch batch)
    {
        // swapped under the lock, the next dispatch fills a list nothing reads
        int removals;
        lock (_pendingLock)
        {
            batch.Queued = false;
            (batch.Running, batch.Receivers) = (batch.Receivers, batch.Running);
            batch.Members.Clear();
            removals = _receiverRemovals;
        }
        try
        {
            if (batch.World.IsDisposed || batch.World.IsDestroyed)
                return;
            using var bypass = batch.World.DataModelPermissions?.EnterSystemBypass();
            foreach (var receiver in batch.Running)
            {
                // unregistering in an earlier callback cancels the rest of this batch
                // never hold the registry lock while running world code
                if (!StillRegistered(receiver, removals) || ShouldPruneInputReceiver(receiver))
                    continue;
                InvokeCallback(receiver, batch.Before);
            }
        }
        finally
        {
            batch.Running.Clear();
        }
    }

    // removed receivers drop out of batches that haven't started
    private void ForgetPending(IInputUpdateReceiver receiver)
    {
        lock (_pendingLock)
        {
            foreach (var batch in _beforeBatches.Values)
            {
                if (batch.Members.Remove(receiver))
                    batch.Receivers.Remove(receiver);
            }
            foreach (var batch in _afterBatches.Values)
            {
                if (batch.Members.Remove(receiver))
                    batch.Receivers.Remove(receiver);
            }
        }
    }

    #endregion

    #region Device Access

    public IInputDevice GetDevice(int index)
    {
        if (index < 0 || index >= _inputDevices.Count)
            return null!;
        return _inputDevices[index];
    }

    public T GetDevice<T>(string name) where T : class, IInputDevice
    {
        return (_inputDevices.FirstOrDefault(d => d.Name == name) as T) ?? null!;
    }

    public T GetDevice<T>(Predicate<T> predicate = null!) where T : class, IInputDevice
    {
        foreach (var device in _inputDevices)
        {
            if (device is T typedDevice && (predicate == null || predicate(typedDevice)))
            {
                return typedDevice;
            }
        }
        return null!;
    }

    public void GetDevices<T>(List<T> list, Predicate<T> predicate = null!) where T : class, IInputDevice
    {
        foreach (var device in _inputDevices)
        {
            if (device is T typedDevice && (predicate == null || predicate(typedDevice)))
            {
                list.Add(typedDevice);
            }
        }
    }

    public IKeyboardDriver GetKeyboardDriver() => _keyboardDriver;
    public IMouseDriver GetMouseDriver() => _mouseDriver;

    #endregion

    #region Disposal

    public void Dispose()
    {
        if (!_initialized)
            return;

        lock (_pendingLock)
        {
            _inputReceivers.Clear();
            _receiverSet.Clear();
            _receiverRemovals++;
            _beforeBatches.Clear();
            _afterBatches.Clear();
            _filledBatches.Clear();
        }

        _inputDrivers.Clear();
        _faceSources.Clear();
        _inputDriverUpdateBuckets.Clear();
        _vrDrivers.Clear();

        _inputDevices.Clear();

        _bodyNodes = null!;
        _bodyNodePlaceholders = null!;
        LeftHand = null;
        RightHand = null;

        _keyboardDriver = null!;
        _mouseDriver = null!;
        _gamepadDriver = null!;
        ClipboardText = null;
        ClipboardImage = null;
        FileDialogs = null;
        ViewColorSampler = null;
        ViewCapture = null;
        Browser = null;
        Actions = null!;
        Mouse = null!;
        Keyboard = null!;
        Gamepad = null!;
        Peripherals.Clear();
        LeftController = null!;
        RightController = null!;
        HeadDevice = null!;
        MouthDevice = null!;

        _initialized = false;
        Logger.Log("InputInterface: Disposed");
    }

    #endregion
}
