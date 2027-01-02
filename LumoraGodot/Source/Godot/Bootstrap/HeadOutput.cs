// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Godot;
using Lumora.Core;
using Lumora.Godot.Extensions;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Source.Godot.Bootstrap;

public partial class HeadOutput : Node
{
    public enum OutputType
    {
        VR,

        Screen,

        // 360 equirectangular
        Screen360,

        Static
    }

    // CONFIGURATION
    [Export] public OutputType Type { get; set; } = OutputType.Screen;
    private static float ScreenFov => Lumora.Core.EngineSettings.FieldOfView;

    // head hiding is LocalViewOverride's job, LOCAL_HEAD_LAYER and the eyes-only twin. near scales with the user
    // ~1:800000 fits reversed-Z float depth, GL's 24-bit buffer goes coarse far out -xlinka
    public const float DefaultNearClip = 0.005f;
    public const float DefaultFarClip = 4096f;
    private const float MinNearClip = 0.001f;
    private const float MinFarClip = 0.5f;

    // only keeps the projection from collapsing, the avatar floor above applies before scale
    // Godot 4.8 puts an XR eyes near plane in world metres whatever the origins scale, of fucking course -xlinka
    private const float MinScaledNearClip = 0.0001f;

    // Godots stereo cull box uses a 1 cm near plane even when the eye planes are nearer - xlinka
    // keep this floor in world metres or the outer view gets clipped on small avatars - xlinka
    private const float HeadsetNearFloor = 0.0105f;

    public float NearClip { get; private set; } = DefaultNearClip;
    public float FarClip { get; private set; } = DefaultFarClip;

    // CAMERA REFERENCES
    private Camera3D _camera = null!;
    private Camera3D _desktopCamera = null!;
    private XRCamera3D _vrCamera = null!;
    private XROrigin3D _xrOrigin = null!;

    // STATE
    private bool _isVRActive = false;
    private Vector3 _overridePosition = Vector3.Zero;
    private Quaternion _overrideRotation = Quaternion.Identity;
    private bool _hasPositionOverride = false;
    private bool _hasRotationOverride = false;

    // re-pushed on camera change VR <-> screen cos the VR mirror stomps the desktop cameras planes and FOV -xlinka
    private Camera3D? _settingsCamera;
    private float _appliedNear;
    private float _appliedFar;

    private const float ViewTransitionSeconds = Lumora.Core.Components.DesktopHeadSimulation.TransitionSeconds;
    private bool _viewTransitionActive;
    private float _viewTransition = 1f;
    private Vector3 _viewFromOffset;
    private Quaternion _viewFromRotation = Quaternion.Identity;
    private bool _viewFromAnchored;

    public bool IsViewTransitioning => _viewTransitionActive;

    // last seen UserRoot.ViewOverride slot, set by something the local user holds or wears, and its world
    // entering and leaving it fades like a mode switch, a world change snaps since the old pose is in another space
    private Lumora.Core.Slot? _viewOverride;
    private World? _viewOverrideWorld;

    public Vector3 CameraPosition => _camera?.GlobalPosition ?? Vector3.Zero;

    public Quaternion CameraRotation => _camera?.GlobalTransform.Basis.GetRotationQuaternion() ?? Quaternion.Identity;

    public Camera3D? CurrentCamera => _camera;

    public void Initialize(Camera3D camera)
    {
        _desktopCamera = camera;
        _camera = _desktopCamera;
        ConfigureCamera(_desktopCamera, setFov: true);

        var xrInterface = XRServer.FindInterface("OpenXR");
        _isVRActive = xrInterface != null && xrInterface.IsInitialized();

        if (_isVRActive)
        {
            SetupVRCamera();
            UseVRCamera();
            Type = OutputType.VR;
        }
        else
        {
            UseDesktopCamera();
            Type = OutputType.Screen;
        }

        LumoraLogger.Debug($"HeadOutput: Initialized with type={Type}, FOV={ScreenFov}, isVR={_isVRActive}");
    }

    // resolved via CurrentScene, HeadOutput is made at runtime, Owner == null, which breaks the bare-percent lookup,
    // cheers godot -xlinka
    private void SetupVRCamera()
    {
        if (!IsInsideTree())
        {
            LumoraLogger.Debug("HeadOutput: Deferring VR setup until added to scene tree");
            CallDeferred(MethodName.SetupVRCamera);
            return;
        }

        var sceneRoot = GetTree()?.CurrentScene;
        _xrOrigin = sceneRoot?.GetNodeOrNull<XROrigin3D>("%XROrigin3D")!;
        _vrCamera = sceneRoot?.GetNodeOrNull<XRCamera3D>("%XRCamera3D")!;

        if (_xrOrigin == null || _vrCamera == null)
        {
            LumoraLogger.Error("HeadOutput: %XROrigin3D / %XRCamera3D not found in scene. " +
                "Bootstrap.tscn must contain the XR SubViewport sub-tree.");
            return;
        }

        ConfigureCamera(_vrCamera, setFov: false);

        LumoraLogger.Debug("HeadOutput: VR camera bound to %XRCamera3D");
    }

    private void UseDesktopCamera()
    {
        if (_desktopCamera == null || !GodotObject.IsInstanceValid(_desktopCamera))
        {
            LumoraLogger.Warn("HeadOutput: Cannot use desktop camera - camera is missing or invalid.");
            return;
        }

        _camera = _desktopCamera;

        if (_vrCamera != null && GodotObject.IsInstanceValid(_vrCamera) && CamerasShareViewport(_desktopCamera, _vrCamera))
            _vrCamera.Current = false;

        _desktopCamera.MakeCurrent();
    }

    private void UseVRCamera()
    {
        if (_vrCamera == null || !GodotObject.IsInstanceValid(_vrCamera))
            SetupVRCamera();

        if (_vrCamera == null || !GodotObject.IsInstanceValid(_vrCamera))
        {
            LumoraLogger.Warn("HeadOutput: Cannot use VR camera - XRCamera3D is missing or invalid.");
            return;
        }

        _camera = _vrCamera;

        if (_desktopCamera != null && GodotObject.IsInstanceValid(_desktopCamera) && CamerasShareViewport(_desktopCamera, _vrCamera))
            _desktopCamera.Current = false;

        _vrCamera.MakeCurrent();
    }

    private static bool CamerasShareViewport(Camera3D a, Camera3D b)
    {
        if (a == null || b == null || !GodotObject.IsInstanceValid(a) || !GodotObject.IsInstanceValid(b))
            return false;

        return a.GetViewport() == b.GetViewport();
    }

    private void ConfigureCamera(Camera3D camera, bool setFov)
    {
        if (camera == null)
            return;

        camera.PhysicsInterpolationMode = Node.PhysicsInterpolationModeEnum.Off;
        camera.Near = NearClip;
        camera.Far = FarClip;

        if (setFov)
            camera.Fov = Mathf.Clamp(ScreenFov, 1f, 179f);
    }

    // once per frame after the engine update, from the focused world
    public void UpdatePositioning(Lumora.Core.Engine? engine)
    {
        if (_camera == null || engine == null)
            return;

        var focusedWorld = engine.WorldManager?.FocusedWorld;
        if (focusedWorld == null)
            return;

        ResolveClipPlanes(focusedWorld);
        UpdateCameraSettings();

        if (Type == OutputType.VR)
        {
            UpdateVRPositioning(focusedWorld);
        }
        else if (Type == OutputType.Screen)
        {
            UpdateScreenPositioning(focusedWorld);
        }
        // Screen360 and Static have no positioning path yet
    }

    // once per frame, local root scale + the AvatarRenderSettings the worn avatar registered on it
    // both are cached datamodel values so it costs a few null checks
    private void ResolveClipPlanes(World world)
    {
        float userScale = 1f;
        var root = world.LocalUser?.Root;
        if (root != null && !root.IsDestroyed && root.Slot != null)
        {
            float scale = root.Slot.GlobalScale.x;
            if (scale > 0f && float.IsFinite(scale))
                userScale = scale;
        }

        var settings = world.LocalUserRenderSettings;
        float near = Mathf.Max(MinNearClip, settings?.NearClip ?? DefaultNearClip) * userScale;
        float far = settings?.FarClip ?? DefaultFarClip;

        NearClip = Mathf.Max(Type == OutputType.VR ? HeadsetNearFloor : MinScaledNearClip, near);
        FarClip = Mathf.Max(MinFarClip, far);
        if (FarClip <= NearClip)
            FarClip = NearClip + 1f;
    }

    // clip planes and FOV, only written when the value or the camera object changed
    private void UpdateCameraSettings()
    {
        bool sameCamera = ReferenceEquals(_settingsCamera, _camera);

        if (!sameCamera || _appliedNear != NearClip)
        {
            _camera.Near = NearClip;
            _appliedNear = NearClip;
        }

        if (!sameCamera || _appliedFar != FarClip)
        {
            _camera.Far = FarClip;
            _appliedFar = FarClip;
        }

        _settingsCamera = _camera;
    }

    // the screen lens, set once at the top of each display frame before the world runs and never in the middle of one.
    // the cursor ray, the dash's pointer plane and the picture then share one lens a frame, and a field of view
    // written during the frame (dragging its slider) reaches all three together on the next. set after the world
    // frame instead, the next cast met a plane fitted one lens back and the slider chased its own value - xlinka
    public void SettleLens()
    {
        if (_camera == null || Type != OutputType.Screen)
            return;
        // the zoom key's lens, wide open unless it is on. read back off the camera, the VR mirror can stomp it - xlinka
        var zoom = Lumora.Core.Engine.Current?.InputInterface?.ViewZoom;
        zoom?.Advance();
        float fov = Mathf.Clamp(zoom?.Narrow(ScreenFov) ?? ScreenFov, 1f, 179f);
        if (_camera.Fov != fov)
            _camera.Fov = fov;
    }

    // XR camera and device poses share the avatar-adjusted tracking origin
    private void UpdateVRPositioning(World world)
    {
        if (world.LocalUser == null)
            return;

        // a root override puts the headset space on that slot, the head still turns the eyes
        // view override is screen only, see UserRoot.ViewOverride
        var localRoot = world.LocalUser.Root;
        var userRootSlot = localRoot?.ActiveRootOverride ?? localRoot?.TrackingSpaceSlot;
        if (_xrOrigin != null)
        {
            if (userRootSlot != null)
            {
                var originPosition = userRootSlot.GlobalPosition.ToGodot();
                // Put user scale in XR world scale so eye offsets scale with the head. Origin-node scale moves the view but not eye separation because the renderer orthonormalizes the camera. - xlinka
                // Non-finite or collapsed scale falls back to one. - xlinka
                float userScale = userRootSlot.GlobalScale.x;
                if (!float.IsFinite(userScale) || userScale <= 1e-5f)
                    userScale = 1f;
                SetWorldScale(userScale);
                _xrOrigin.GlobalTransform = new Transform3D(new Basis(userRootSlot.GlobalRotation.ToGodot()), originPosition);
            }
            else
            {
                SetWorldScale(1f);
                _xrOrigin.GlobalPosition = Vector3.Zero;
                _xrOrigin.GlobalRotation = Vector3.Zero;
            }
        }

        Lumora.Core.Engine.Current?.InputInterface?.SyncTrackingSpaceToFocusedLocalUser();
    }

    // the driver divides it back out of what it reads from xr nodes and the hmd, so tracking stays in real metres
    private static void SetWorldScale(float scale)
    {
        if (System.Math.Abs(XRServer.WorldScale - scale) > 1e-6)
            XRServer.WorldScale = scale;
    }

    private void UpdateScreenPositioning(World world)
    {
        var userRoot = world.LocalUser?.Root;
        bool hasHead = userRoot != null && !userRoot.IsDestroyed && userRoot.Slot != null;
        Vector3 headPosition = hasHead ? userRoot!.HeadPosition.ToGodot() : new Vector3(0, 1.6f, 0);

        Vector3 targetPosition = _hasPositionOverride ? _overridePosition : headPosition;
        Quaternion targetRotation = _hasRotationOverride
            ? _overrideRotation
            : hasHead ? userRoot!.HeadRotation.ToGodot() : _camera.GlobalTransform.Basis.GetRotationQuaternion();

        var viewOverride = hasHead ? userRoot!.ActiveViewOverride : null;
        if (!ReferenceEquals(viewOverride, _viewOverride))
        {
            if (ReferenceEquals(world, _viewOverrideWorld))
                BeginViewTransition();
            _viewOverride = viewOverride;
        }
        _viewOverrideWorld = world;
        if (viewOverride != null)
        {
            targetPosition = viewOverride.GlobalPosition.ToGodot();
            targetRotation = viewOverride.GlobalRotation.ToGodot().Normalized();
        }

        if (_viewTransitionActive)
        {
            // zero delta, node outside a tree, would park the camera off the head forever
            float dt = (float)GetProcessDeltaTime();
            if (!(dt > 0f)) dt = 1f / 60f;
            _viewTransition = Mathf.Min(_viewTransition + dt / ViewTransitionSeconds, 1f);
            float blend = SmootherStep(_viewTransition);
            Vector3 fromPosition = _viewFromAnchored ? headPosition + _viewFromOffset : _viewFromOffset;
            targetPosition = fromPosition.Lerp(targetPosition, blend);
            targetRotation = _viewFromRotation.Slerp(targetRotation, blend).Normalized();
            if (_viewTransition >= 1f)
                _viewTransitionActive = false;
        }

        Lumora.Core.Engine.Current?.InputInterface?.SetDesktopCameraOverride(
            _hasPositionOverride || _hasRotationOverride || _viewTransitionActive || viewOverride != null);

        // NaN pose or zero-length rotation gives the camera a NaN basis and a fucking black frame so keep the
        // previous pose -xlinka
        if (!targetPosition.IsFinite() || !IsUsableRotation(targetRotation))
            return;
        _camera.GlobalTransform = new Transform3D(new Basis(targetRotation), targetPosition);
    }

    // call at the mode switch, before the new mode's first override
    private static bool IsUsableRotation(in Quaternion rotation)
        => float.IsFinite(rotation.X) && float.IsFinite(rotation.Y) && float.IsFinite(rotation.Z)
            && float.IsFinite(rotation.W) && rotation.LengthSquared() > 1e-8f;
    public void BeginViewTransition()
    {
        if (_camera == null || Type != OutputType.Screen)
            return;

        var fromPosition = _camera.GlobalPosition;
        _viewFromRotation = _camera.GlobalTransform.Basis.GetRotationQuaternion().Normalized();

        var userRoot = Lumora.Core.Engine.Current?.WorldManager?.FocusedWorld?.LocalUser?.Root;
        if (userRoot != null && !userRoot.IsDestroyed && userRoot.Slot != null)
        {
            _viewFromOffset = fromPosition - userRoot.HeadPosition.ToGodot();
            _viewFromAnchored = true;
        }
        else
        {
            _viewFromOffset = fromPosition;
            _viewFromAnchored = false;
        }

        _viewTransition = 0f;
        _viewTransitionActive = true;
    }

    public void CancelViewTransition()
    {
        _viewTransitionActive = false;
        _viewTransition = 1f;
    }

    private static float SmootherStep(float t)
    {
        t = Mathf.Clamp(t, 0f, 1f);
        return t * t * t * (t * (t * 6f - 15f) + 10f);
    }

    public void SetPositionOverride(Vector3 position)
    {
        _overridePosition = position;
        _hasPositionOverride = true;
    }

    public void ClearPositionOverride()
    {
        _hasPositionOverride = false;
    }

    public void SetRotationOverride(Quaternion rotation)
    {
        _overrideRotation = rotation;
        _hasRotationOverride = true;
    }

    public void ClearRotationOverride()
    {
        _hasRotationOverride = false;
    }

    // XRModeManager calls this when VR active state changes at runtime
    public void NotifyVRActiveChanged(bool isActive)
    {
        _isVRActive = isActive;

        if (isActive)
        {
            UseVRCamera();
        }
        else
        {
            UseDesktopCamera();
        }

        LumoraLogger.Debug($"HeadOutput: VR active state -> {isActive}");
    }

    // switching to VR, call NotifyVRActiveChanged first so _isVRActive is current when this runs, easy to fuck up
    public void SwitchOutputType(OutputType newType)
    {
        if (Type == newType)
            return;

        LumoraLogger.Debug($"HeadOutput: Switching from {Type} to {newType}");

        if (newType == OutputType.VR && !_isVRActive)
        {
            LumoraLogger.Warn("HeadOutput: Cannot switch to VR - XR interface is not active. Staying in Screen mode.");
            return;
        }

        if (newType == OutputType.VR)
            UseVRCamera();
        else if (newType == OutputType.Screen)
            UseDesktopCamera();

        Type = newType;
    }

    public new void Dispose()
    {
        _camera = null!;
        _desktopCamera = null!;
        _vrCamera = null!;
        _xrOrigin = null!;
        _settingsCamera = null;
    }
}
