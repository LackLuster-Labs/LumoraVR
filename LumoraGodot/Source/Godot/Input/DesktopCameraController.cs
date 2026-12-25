// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Godot;
using Lumora.Godot.Extensions;
using Lumora.Source.UI;
using Lumora.Source.Godot.UI;
using Lumora.Core.Components;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Input.Actions;
using Lumora.Core.Localization;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Source.Godot.Input;

public partial class DesktopCameraController : Node
{
    public enum CameraMode { FirstPerson, ThirdPerson, FreeCam }
    public enum FocusKind { None, Object, Panel }

    // THIRD PERSON
    private const float TpDefaultDistance = 2f;
    private const float TpMinDistance = 0.8f;
    private const float TpMaxDistance = 6f;
    private const float TpZoomPerNotch = 0.35f;
    private const float TpFallbackEyeHeight = 1.6f; // only until the rig's head body node resolves
    private const float TpSmoothRate = 10f;          // per second, toward the scrolled distance and shoulder
    private const float TpMinUserScale = 0.1f;
    private const float TpMaxUserScale = 10f;
    // above zero looks up, camera drops below the head -xlinka
    private const float TpDefaultPitch = -0.21f;
    private const float TpMinPitch = -1.40f;
    private const float TpMaxPitch = 1.05f;
    // shoulder offset is a share of the distance. rests a bit right so the head isnt on the crosshair, ctrl + right
    // drag moves it
    // a hand with something to act on pushes it out to at least TpInteractShoulder on its side, fast out, slow back
    private const float TpDefaultShoulder = 0.2f;
    private const float TpMaxShoulder = 0.85f;
    private const float TpInteractShoulder = 0.3f;
    private const float TpInteractInRate = 3f;
    private const float TpInteractOutRate = 0.6f;
    private const float TpInteractHoldSeconds = 2f;
    private const float TpPanDistancePerScreen = 3f;
    private const double TpResetTapSeconds = 0.3;

    // THIRD-PERSON CAMERA COLLISION
    // probe starts 5 cm off the head, user-scaled, so it starts outside the head geometry
    // standoff is 1 cm and at least the near plane, a wall inside the near plane isnt drawn -xlinka
    private const float TpCollisionRayStart = 0.05f;
    private const float TpCollisionStandoff = 0.01f;
    private const float TpCollisionReleaseRate = 8f;   // per second, easing back OUT once the way is clear

    // FREE CAM
    private const float FreeCamBaseSpeed = 5f;
    private const float FreeCamFastMult = 4f;
    // from first person the free cam starts this far behind the eyes and a bit above, so it opens on your own avatar
    private const float FreeCamPullBack = 1.5f;
    private const float FreeCamLift = 0.2f;
    private const float FreeCamZoomShare = 0.15f;    // of the distance to the pivot, per notch
    private const float FreeCamZoomStep = 0.5f;      // metres per notch with nothing to zoom toward
    private const float OrbitFallbackDistance = 2f;
    private const float LookReferenceHeight = 1080f;
    private const uint FreeCamIndicatorLayer = (uint)Lumora.Godot.Helpers.RenderHelper.FREECAM_INDICATOR_LAYER;
    private static readonly LocaleText FreeCamTag = "Camera.FreeCam.Tag".AsLocale("[freecam]");
    private static LocaleText FreeCamNamed(string name) => "Camera.FreeCam.Named".AsLocale("{0}\n[freecam]", name);

    // PANEL FOCUS
    private const float PanelZoomPerNotch = 1.12f;

    // touch drags arrive in pixels
    private static float TouchSensitivity => (Mathf.Pi / LookReferenceHeight) * InterfaceSettings.MouseSensitivity;

    // REFERENCES
    private Lumora.Core.Engine _engine = null!;
    private Lumora.Source.Godot.Bootstrap.HeadOutput _headOutput = null!;
    private Node3D _freeCamIndicator = null!;
    private Label3D _freeCamLabel = null!;

    // STATE
    public static CameraMode ActiveMode { get; private set; } = CameraMode.FirstPerson;
    public static FocusKind ActiveFocus { get; private set; } = FocusKind.None;

    private CameraMode _mode = CameraMode.FirstPerson;
    private Vector2 _pendingTouch;

    // third-person orbit, radians and metres
    private float _tpDistance = TpDefaultDistance;
    private float _tpSmoothDistance = TpDefaultDistance;
    private float _tpShoulder = TpDefaultShoulder;
    private float _tpSmoothShoulder = TpDefaultShoulder;
    private bool _tpSeeded;
    private float _tpOrbitYaw;
    private float _tpOrbitPitch = TpDefaultPitch;
    private float _tpInteract;
    private float _tpInteractHold;
    private float _tpLastInteractShift;
    private double _tpLastDragPress = double.NegativeInfinity;

    private UserRoot? _tpAnchorRoot;
    private Lumora.Core.Slot? _tpHeadSlot;

    private float _tpObstructionLimit = float.PositiveInfinity;
    private readonly List<Lumora.Core.Slot> _rayExclude = new(4);

    // right hand, cached once per user root
    private UserRoot? _handRoot;
    private HandTool? _rightHand;

    // flags are PER-WORLD so clear on the state written not the focused world, or a portal leaves old flags stuck,
    // piss easy to miss
    // only changes are written so a context menu holding mouse look off isnt undone -xlinka
    private UserInputState? _flaggedState;
    private bool _wroteExternal, _wroteFreeCam, _wroteLookOff;

    // flags stay till the camera lands, dropping the external flag at F5 hides the local head with the camera still
    // behind it
    // head drive reads the same flags for its mode -xlinka
    private bool _landing;
    private bool _landExternal, _landFreeCam, _landLookOff;

    private Vector3 _freeCamPos;
    private float _freeCamYaw;
    private float _freeCamPitch;
    private CameraMode _freeCamReturn = CameraMode.FirstPerson;
    private bool _freeCamByFocus;
    private Vector3? _orbitPivot;
    private bool _orbitWasHeld;

    // object focus, free cam only. follows the objects position not its rotation and stops while a hand carries it so
    // dragging it doesnt drag the view
    private Lumora.Core.Slot? _focusTarget;
    private Vector3 _focusCenter;
    private Vector3 _focusLast;

    // panel focus sits over the current mode, which comes back on leaving
    private DesktopViewFraming.PanelFrame? _panel;
    private float _panelDistance;
    private Vector2 _panelPan;

    private bool _cursorFreed;
    private Vector2? _cursorRestore;
    private Vector2? _cursorWarp;

    private InputBindingMap? _flyKeysClaimedOn;

    public void Initialize(Lumora.Core.Engine engine, Lumora.Source.Godot.Bootstrap.HeadOutput headOutput)
    {
        _engine = engine;
        _headOutput = headOutput;
    }

    public override void _Ready()
    {
        CreateFreeCamIndicator();
    }

    // without this the camera stays stuck in an override pose and every F8 cycle leaks a fucking indicator into the tree -xlinka
    public override void _ExitTree()
    {
        _headOutput?.ClearPositionOverride();
        _headOutput?.ClearRotationOverride();
        _headOutput?.CancelViewTransition();
        _mode = CameraMode.FirstPerson;
        _panel = null;
        _focusTarget = null;
        _landing = false;
        ActiveMode = CameraMode.FirstPerson;
        ActiveFocus = FocusKind.None;
        SetCursorFree(false);
        ClaimFlyKeys(null);
        var input = Lumora.Core.Engine.Current?.InputInterface;
        if (input != null)
        {
            input.DesktopViewOnPanel = false;
            input.DesktopViewPanelDistance = 0f;
            input.DesktopFreeCamera = false;
        }
        ClearFlags();

        if (_freeCamIndicator != null && GodotObject.IsInstanceValid(_freeCamIndicator))
            _freeCamIndicator.QueueFree();
        _freeCamIndicator = null!;
        _freeCamLabel = null!;

        base._ExitTree();
    }

    private void CreateFreeCamIndicator()
    {
        try
        {
            _freeCamIndicator = new Node3D { Name = "FreeCamIndicator" };
            _freeCamIndicator.Visible = false;

            var mesh = new MeshInstance3D();
            mesh.Layers = FreeCamIndicatorLayer;
            mesh.Mesh = new SphereMesh { Radius = 0.18f, Height = 0.36f };
            var mat = new StandardMaterial3D
            {
                AlbedoColor     = new Color(0.55f, 0.55f, 1.0f),
                EmissionEnabled = true,
                Emission        = new Color(0.25f, 0.25f, 0.75f),
            };
            mesh.MaterialOverride = mat;
            _freeCamIndicator.AddChild(mesh);

            _freeCamLabel = new Label3D
            {
                Name        = "UsernameLabel",
                Text        = FreeCamTag.Resolve(),
                Billboard   = BaseMaterial3D.BillboardModeEnum.Enabled,
                NoDepthTest = true,
                PixelSize   = 0.004f,
                FontSize    = 28,
                Layers      = FreeCamIndicatorLayer,
                Position    = new Vector3(0f, 0.38f, 0f),
            };
            _freeCamIndicator.AddChild(_freeCamLabel);

            // Add directly to the scene-tree root so it has a world-space transform
            GetTree().Root.CallDeferred(Node.MethodName.AddChild, _freeCamIndicator);
        }
        catch (System.Exception ex)
        {
            LumoraLogger.Warn($"DesktopCameraController: FreeCam indicator disabled ({ex.Message})");
            _freeCamIndicator?.QueueFree();
            _freeCamIndicator = null!;
            _freeCamLabel = null!;
        }
    }

    // GODOT CALLBACKS

    public override void _Process(double delta)
    {
        using var godotSideCost = global::Lumora.Godot.Hooks.GodotSideCost.Time("DesktopCameraController");
        float dt = (float)delta;
        var input = Lumora.Core.Engine.Current?.InputInterface;
        var camera = input?.Actions?.Camera;

        if (_cursorWarp is { } warp && global::Godot.Input.MouseMode != global::Godot.Input.MouseModeEnum.Captured)
        {
            _cursorWarp = null;
            if (DisplayServer.WindowIsFocused())
                GetViewport().WarpMouse(warp);
        }

        if (_landing && (_headOutput == null || !_headOutput.IsViewTransitioning))
            _landing = false;

        if (input != null && !input.IsVRActive && camera != null)
            HandleKeys(input, camera);
        if (_mode != CameraMode.FirstPerson)
            KeepWorldCameraRules();

        bool dash = DashboardToggle.IsDashboardVisible;
        bool held = UserInputState.FocusedDesktopInputSuppressed || UserInputState.FocusedViewHeld;
        bool frozen = dash || held;
        bool padHint = input?.Actions?.HintDevice == InputDeviceKind.Gamepad;
        bool drag = camera?.Drag.Held == true && !frozen;
        bool orbit = camera?.Orbit.Held == true && !frozen;

        // mouse delta in radians like first-person look, plus touch drag. zero while the dash or a menu has the pointer
        var mouseDelta = Vector2.Zero;
        if (!frozen && input?.Mouse != null)
        {
            var d = input.Mouse.DirectDelta.Value;
            mouseDelta = new Vector2(d.x, d.y);
        }
        // a zoomed lens turns slower by the same amount, drags that pan or move the shoulder keep the raw delta - xlinka
        float lens = input?.ViewZoom.LookScale ?? 1f;
        var look = frozen ? Vector2.Zero : (mouseDelta * Mathf.Pi + _pendingTouch * TouchSensitivity) * lens;
        _pendingTouch = Vector2.Zero;
        var stick = frozen ? Vector2.Zero : StickLook() * lens;

        if (_panel != null)
            UpdatePanelFocus(input, camera, mouseDelta, drag, frozen);
        else if (_mode == CameraMode.ThirdPerson)
            UpdateThirdPerson(dt, camera, mouseDelta, look, stick, drag, frozen);
        else if (_mode == CameraMode.FreeCam)
            UpdateFreeCam(dt, camera, look, stick, drag, orbit, frozen, padHint);

        bool pointsWithCursor = _panel != null || _mode == CameraMode.FreeCam;
        SetCursorFree(pointsWithCursor && !drag && !orbit && !padHint && input?.IsVRActive != true,
            heldLock: pointsWithCursor && (drag || orbit));
        ClaimFlyKeys(_mode == CameraMode.FreeCam && _panel == null && (drag || orbit) && input?.IsVRActive != true ? input?.Actions : null);

        if (input != null)
        {
            input.DesktopViewOnPanel = _panel != null;
            input.DesktopViewPanelDistance = _panel != null ? _panelDistance : 0f;
            input.DesktopFreeCamera = _mode == CameraMode.FreeCam;
        }
        ActiveMode = _mode;
        ActiveFocus = _panel != null ? FocusKind.Panel
            : _mode == CameraMode.FreeCam && _focusTarget != null ? FocusKind.Object
            : FocusKind.None;
        if (_freeCamIndicator != null)
            _freeCamIndicator.Visible = _mode == CameraMode.FreeCam && _panel == null;
        SyncFlags();
    }

    public void AddTouchMotion(Vector2 motion)
    {
        if (DashboardToggle.IsDashboardVisible || UserInputState.FocusedDesktopInputSuppressed || UserInputState.FocusedViewHeld) return;
        if (_mode != CameraMode.FirstPerson || _panel != null) _pendingTouch += motion;
    }

    // KEYS

    private void HandleKeys(Lumora.Core.Input.InputInterface input, CameraActions camera)
    {
        var world = Lumora.Core.Engine.Current?.WorldManager?.FocusedWorld;

        // a world can switch either camera off, the key just does nothing there
        if (camera.ThirdPerson.Pressed && (_mode == CameraMode.ThirdPerson || Lumora.Core.WorldCameraRules.AllowsThirdPerson(world)))
        {
            LeavePanel(transition: false);
            SwitchMode(_mode == CameraMode.ThirdPerson ? CameraMode.FirstPerson : CameraMode.ThirdPerson);
        }

        if (camera.FreeCam.Pressed && (_mode == CameraMode.FreeCam || Lumora.Core.WorldCameraRules.AllowsFreeCamera(world)))
        {
            LeavePanel(transition: false);
            if (_mode == CameraMode.FreeCam)
            {
                SwitchMode(_freeCamReturn);
            }
            else
            {
                _freeCamReturn = _mode;
                _freeCamByFocus = false;
                SwitchMode(CameraMode.FreeCam);
            }
        }

        // dash owns the pointer while open, the world laser's last hit is stale
        if (DashboardToggle.IsDashboardVisible)
            return;

        if (camera.Focus.Pressed)
            FocusObject();
        if (camera.Unfocus.Pressed)
            Unfocus();
        if (camera.FocusPanel.Pressed)
            FocusPanel(input);
    }

    // a world that turns a camera off mid session, or one walked into, puts the view back. free camera falls back to
    // third person only when that one is still allowed
    private void KeepWorldCameraRules()
    {
        var world = Lumora.Core.Engine.Current?.WorldManager?.FocusedWorld;
        if (_mode == CameraMode.FreeCam && !Lumora.Core.WorldCameraRules.AllowsFreeCamera(world))
        {
            _focusTarget = null;
            SwitchMode(_freeCamReturn == CameraMode.ThirdPerson && Lumora.Core.WorldCameraRules.AllowsThirdPerson(world)
                ? CameraMode.ThirdPerson : CameraMode.FirstPerson);
        }
        else if (_mode == CameraMode.ThirdPerson && !Lumora.Core.WorldCameraRules.AllowsThirdPerson(world))
        {
            SwitchMode(CameraMode.FirstPerson);
        }
    }

    // MODE SWITCHING

    private void SwitchMode(CameraMode newMode)
    {
        var prev = _mode;
        if (newMode == prev)
            return;

        _headOutput?.BeginViewTransition();

        if (newMode == CameraMode.FirstPerson)
        {
            _landing = true;
            _landExternal = _wroteExternal;
            _landFreeCam = _wroteFreeCam;
            _landLookOff = _wroteLookOff;
        }
        else
        {
            _landing = false;
        }

        if (prev == CameraMode.FreeCam)
        {
            _focusTarget = null;
            _orbitPivot = null;
        }

        _mode = newMode;
        ActiveMode = newMode;

        switch (newMode)
        {
            case CameraMode.FirstPerson:
                _headOutput?.ClearPositionOverride();
                _headOutput?.ClearRotationOverride();
                LumoraLogger.Debug("[DesktopCameraController] First-person");
                break;

            case CameraMode.ThirdPerson:
                _tpOrbitYaw = GetCharacterBodyYaw();
                _tpOrbitPitch = TpDefaultPitch;
                // snap distance on the first frame, no easing in from the last value. drop cached rig slots so a
                // world change can't pivot on a dead head
                _tpSeeded = false;
                _tpAnchorRoot = null;
                _tpHeadSlot = null;
                _tpObstructionLimit = float.PositiveInfinity;
                _tpInteract = 0f;
                _tpInteractHold = 0f;
                LumoraLogger.Debug("[DesktopCameraController] Third-person (mouse orbits, wheel = distance, ctrl + right drag = shoulder)");
                break;

            case CameraMode.FreeCam:
                SeedFreeCamFromActiveCamera(pullBack: prev == CameraMode.FirstPerson && !_freeCamByFocus);
                RefreshFreeCamLabel();
                LumoraLogger.Debug("[DesktopCameraController] Free-cam (free cursor; ctrl + right looks, alt + right orbits, WASD flies)");
                break;
        }
    }


    private void SyncFlags()
    {
        bool external, freeCam, lookOff;
        if (_landing)
        {
            external = _landExternal;
            freeCam = _landFreeCam;
            lookOff = _landLookOff;
        }
        else
        {
            external = _mode != CameraMode.FirstPerson || _panel != null;
            // focused panel holds the body still like free cam does
            freeCam = _mode == CameraMode.FreeCam || _panel != null;
            lookOff = _mode == CameraMode.ThirdPerson && _panel == null;
        }

        var state = UserInputState.ForFocusedLocalUser;
        if (!ReferenceEquals(state, _flaggedState))
        {
            ClearFlags();
            _flaggedState = state;
        }
        if (!IsAlive(state))
            return;

        if (external != _wroteExternal)
        {
            state.SetExternalCameraActive(external);
            _wroteExternal = external;
        }
        if (freeCam != _wroteFreeCam)
        {
            state.SetFreeCamActive(freeCam);
            _wroteFreeCam = freeCam;
        }
        if (lookOff != _wroteLookOff)
        {
            state.SetMouseLookSuppressed(lookOff);
            _wroteLookOff = lookOff;
        }
    }

    private void ClearFlags()
    {
        var state = IsAlive(_flaggedState) ? _flaggedState : null;
        if (state != null)
        {
            if (_wroteExternal) state.SetExternalCameraActive(false);
            if (_wroteFreeCam) state.SetFreeCamActive(false);
            if (_wroteLookOff) state.SetMouseLookSuppressed(false);
        }
        _flaggedState = null;
        _wroteExternal = _wroteFreeCam = _wroteLookOff = false;
    }

    private static bool IsAlive([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] UserInputState? state)
        => state != null && !state.IsDestroyed;

    // FREE CURSOR

    // cursor reappears where a held look released it, not mid-screen where the lock left it
    // the warp waits a frame for the platform to show the cursor, of course. leaving a mode that points with the
    // cursor forgets the spot
    private void SetCursorFree(bool free, bool heldLock = false)
    {
        if (free == _cursorFreed)
            return;
        _cursorFreed = free;
        var input = Lumora.Core.Engine.Current?.InputInterface;
        input?.SetCursorFree(this, free);
        if (!IsInsideTree())
            return;
        if (!free)
        {
            _cursorRestore = heldLock ? GetViewport().GetMousePosition() : null;
            _cursorWarp = null;
        }
        else if (_cursorRestore is { } at)
        {
            _cursorWarp = at;
            _cursorRestore = null;
        }
    }

    // looking holds ctrl or alt down and a chord owns its key while it does, so the fly keys are the cameras for the
    // look or ctrl + D duplicates what the hand carries instead of strafing right
    private void ClaimFlyKeys(InputBindingMap? map)
    {
        if (ReferenceEquals(map, _flyKeysClaimedOn))
            return;
        if (_flyKeysClaimedOn != null)
        {
            _flyKeysClaimedOn.Claim(_flyKeysClaimedOn.Camera.FlyMove, false);
            _flyKeysClaimedOn.Claim(_flyKeysClaimedOn.Camera.FlyVertical, false);
        }
        _flyKeysClaimedOn = map;
        if (map != null)
        {
            map.Claim(map.Camera.FlyMove, true);
            map.Claim(map.Camera.FlyVertical, true);
        }
    }

    // FOCUS

    private HandTool? RightHand()
    {
        var root = (_engine ?? Lumora.Core.Engine.Current)?.WorldManager?.FocusedWorld?.LocalUser?.Root;
        if (root == null || root.IsDestroyed || root.Slot == null)
            return null;
        if (!ReferenceEquals(root, _handRoot) || _rightHand == null || _rightHand.IsDestroyed)
        {
            _handRoot = root;
            _rightHand = null;
            foreach (var hand in Lumora.Core.OwnParts.Components<HandTool>(root.Slot))
            {
                if (hand.Side.Value == Lumora.Core.Input.Chirality.Right)
                {
                    _rightHand = hand;
                    break;
                }
            }
        }
        return _rightHand;
    }

    private Lumora.Core.Slot? PointerHit()
    {
        var laser = RightHand()?.Laser;
        if (laser == null || laser.IsDestroyed)
            return null;
        return laser.CurrentHitSlot ?? laser.CurrentColliderHitSlot;
    }

    private Vector3 ViewPosition() => _headOutput?.CameraPosition ?? Vector3.Zero;

    private void FocusObject()
    {
        var hit = PointerHit();
        if (hit == null || hit.IsUnderLocalUser)
            return;
        // focusing flies the free camera, so it goes with it when the world turns that off
        if (!Lumora.Core.WorldCameraRules.AllowsFreeCamera(Lumora.Core.Engine.Current?.WorldManager?.FocusedWorld))
            return;
        if (!DesktopViewFraming.TryFrameObject(hit, ViewPosition().ToLumora(), out var frame))
            return;

        LeavePanel(transition: false);
        if (_mode != CameraMode.FreeCam)
        {
            _freeCamReturn = _mode;
            _freeCamByFocus = true;
            SwitchMode(CameraMode.FreeCam);
        }
        else
        {
            _headOutput?.BeginViewTransition();
        }

        _focusTarget = frame.Target;
        _focusCenter = frame.Center.ToGodot();
        _focusLast = frame.Target.GlobalPosition.ToGodot();
        _orbitPivot = null;
        _freeCamPos = frame.ViewPosition.ToGodot();
        LookAtPoint(_focusCenter);
        LumoraLogger.Debug($"[DesktopCameraController] Focus on {frame.Target.Name} (radius {frame.Radius:0.00} m)");
    }

    private void Unfocus()
    {
        if (_panel != null)
        {
            LeavePanel(transition: true);
            return;
        }
        if (_mode != CameraMode.FreeCam)
            return;
        _focusTarget = null;
        if (_freeCamByFocus)
            SwitchMode(_freeCamReturn);
    }

    private void FocusPanel(Lumora.Core.Input.InputInterface input)
    {
        var hit = PointerHit();
        // framed for the unzoomed view, focusing a panel lets the zoom go - xlinka
        float fov = input.ViewZoom.Widen(input.DesktopCameraFovY);
        if (hit != null && DesktopViewFraming.TryFramePanel(hit, fov, input.DesktopViewportAspect, UserScale(), out var frame))
        {
            _headOutput?.BeginViewTransition();
            _panel = frame;
            _panelDistance = frame.Distance;
            _panelPan = Vector2.Zero;
            LumoraLogger.Debug($"[DesktopCameraController] Panel focus ({frame.Size.x:0.00} x {frame.Size.y:0.00} m at {frame.Distance:0.00} m)");
            return;
        }
        if (_panel != null)
            LeavePanel(transition: true);
    }

    private void LeavePanel(bool transition)
    {
        if (_panel == null)
            return;
        _panel = null;
        if (transition || _mode == CameraMode.FirstPerson)
            _headOutput?.BeginViewTransition();
        if (_mode == CameraMode.FirstPerson)
        {
            _headOutput?.ClearPositionOverride();
            _headOutput?.ClearRotationOverride();
            // hold the external flags until the view is back behind the eyes, same as any return to first person
            _landing = true;
            _landExternal = _wroteExternal;
            _landFreeCam = _wroteFreeCam;
            _landLookOff = _wroteLookOff;
        }
        else if (_mode == CameraMode.ThirdPerson)
        {
            _tpObstructionLimit = float.PositiveInfinity;
        }
    }

    // PANEL FOCUS

    private void UpdatePanelFocus(Lumora.Core.Input.InputInterface? input, CameraActions? camera, Vector2 mouseDelta, bool drag, bool frozen)
    {
        if (_headOutput == null || _panel == null)
            return;
        var frame = _panel.Value;
        if (frame.Space == null || frame.Space.IsDestroyed)
        {
            LeavePanel(transition: true);
            return;
        }

        float userScale = UserScale();
        if (!frozen && camera != null && !UserInputState.FocusedScrollWheelCaptured)
        {
            float zoom = camera.Zoom.Value;
            if (zoom != 0f)
            {
                _panelDistance = Mathf.Clamp(_panelDistance * Mathf.Pow(PanelZoomPerNotch, -zoom),
                    DesktopViewFraming.PanelZoomMin * userScale, DesktopViewFraming.PanelZoomMax * userScale);
            }
        }

        DesktopViewFraming.PanelPose(frame, _panelDistance, out var _, out var centerL, out var facingL, out var upL);
        var center = centerL.ToGodot();
        var facing = facingL.ToGodot();
        var up = upL.ToGodot();
        var basis = Basis.LookingAt(-facing, up);

        // ctrl + right drag pans across the panel, one view height per full screen of drag
        if (drag)
        {
            float fov = input?.DesktopCameraFovY ?? 70f;
            float viewHeight = 2f * _panelDistance * Mathf.Tan(Mathf.DegToRad(fov) * 0.5f);
            _panelPan += new Vector2(mouseDelta.X, -mouseDelta.Y) * viewHeight;
        }

        var position = center + basis.X * _panelPan.X + basis.Y * _panelPan.Y + facing * _panelDistance;
        _headOutput.SetPositionOverride(position);
        _headOutput.SetRotationOverride(basis.GetRotationQuaternion());
    }

    // THIRD-PERSON

    // the wheel is shared with held-object distance so a hand carrying something on its laser takes the notch and the
    // camera skips it
    // otherwise reeling an object in zooms the view too -xlinka
    private void UpdateOrbitZoom(CameraActions? camera)
    {
        if (camera == null)
            return;
        if (DashboardToggle.IsDashboardVisible || UserInputState.FocusedScrollWheelCaptured)
            return;

        float zoom = camera.OrbitZoom.Value;
        if (zoom != 0f)
            _tpDistance = Mathf.Clamp(_tpDistance - zoom * TpZoomPerNotch, TpMinDistance, TpMaxDistance);
    }

    // pivot is re-read from the FOCUSED worlds local user root every frame so walking carries the camera
    // no static character body cos every worlds local-user hook writes it, last built wins and the pivot lands on a
    // body that never moves, total mess -xlinka
    private void UpdateThirdPerson(float dt, CameraActions? camera, Vector2 mouseDelta, Vector2 look, Vector2 stick, bool drag, bool frozen)
    {
        if (_headOutput == null) return;

        if (!frozen)
        {
            if (camera != null && camera.Drag.Pressed)
            {
                double now = Time.GetTicksMsec() / 1000.0;
                if (now - _tpLastDragPress < TpResetTapSeconds)
                {
                    _tpShoulder = TpDefaultShoulder;
                    _tpDistance = TpDefaultDistance;
                }
                _tpLastDragPress = now;
            }

            if (drag)
            {
                // ctrl + right drag, X moves the shoulder and Y the distance
                _tpShoulder = Mathf.Clamp(_tpShoulder + mouseDelta.X, -TpMaxShoulder, TpMaxShoulder);
                _tpDistance = Mathf.Clamp(_tpDistance + mouseDelta.Y * TpPanDistancePerScreen, TpMinDistance, TpMaxDistance);
            }
            else
            {
                _tpOrbitYaw -= look.X;
                _tpOrbitPitch -= look.Y;
            }
            _tpOrbitYaw -= stick.X;
            _tpOrbitPitch -= stick.Y;
            _tpOrbitPitch = Mathf.Clamp(_tpOrbitPitch, TpMinPitch, TpMaxPitch);
            UpdateOrbitZoom(camera);

            var hand = RightHand();
            bool ready = hand != null && (hand.IsHoldingObjects || hand.Laser?.IsActive == true);
            if (ready)
            {
                _tpInteractHold = TpInteractHoldSeconds;
                _tpInteract = Mathf.Min(_tpInteract + dt * TpInteractInRate, 1f);
            }
            else if (_tpInteractHold > 0f)
            {
                _tpInteractHold -= dt;
            }
            else
            {
                _tpInteract = Mathf.Max(_tpInteract - dt * TpInteractOutRate, 0f);
            }
        }

        // no rig yet, world loading or avatar mid-rebuild, so keep the last published pose. a fallback would snap the
        // view to world origin
        if (!TryGetOrbitPivot(out Vector3 pivot, out float userScale))
            return;

        float ease = Mathf.Clamp(dt * TpSmoothRate, 0f, 1f);
        if (!_tpSeeded)
        {
            _tpSmoothDistance = _tpDistance;
            _tpSmoothShoulder = _tpShoulder;
            _tpSeeded = true;
        }
        else
        {
            _tpSmoothDistance = Mathf.Lerp(_tpSmoothDistance, _tpDistance, ease);
            _tpSmoothShoulder = Mathf.Lerp(_tpSmoothShoulder, _tpShoulder, ease);
        }

        float distance = _tpSmoothDistance * userScale;
        float lateral = _tpSmoothShoulder * distance;
        float interactSide = TpInteractShoulder * distance;
        float userLateral = lateral;
        if (Mathf.Abs(lateral) < interactSide)
        {
            float side = Mathf.Abs(_tpSmoothShoulder) > 0.02f ? Mathf.Sign(_tpSmoothShoulder) : 1f;
            lateral = Mathf.Lerp(lateral, side * interactSide, SmootherStep(_tpInteract));
        }
        float shift = lateral - userLateral;
        if (!drag && Mathf.Abs(shift - _tpLastInteractShift) > 1e-5f)
            HoldAimThroughShift(pivot, lateral - (shift - _tpLastInteractShift), lateral);
        _tpLastInteractShift = shift;

        var yawQ = Quaternion.FromEuler(new Vector3(0f, _tpOrbitYaw, 0f));
        var pitchQ = Quaternion.FromEuler(new Vector3(_tpOrbitPitch, 0f, 0f));
        var orbit = StandFrame() * yawQ * pitchQ;
        Vector3 offset = orbit * (Vector3.Back * distance + Vector3.Right * lateral);
        float length = offset.Length();
        if (length < 1e-4f)
            return;
        Vector3 rayDir = offset / length;
        float reach = ResolveCameraDistance(pivot, rayDir, length, userScale, dt);

        // look along the orbit, not at the pivot. with the shoulder out the head sits off to one side and the
        // crosshair passes it
        _headOutput.SetPositionOverride(pivot + rayDir * reach);
        _headOutput.SetRotationOverride(orbit);
    }

    private void HoldAimThroughShift(Vector3 pivot, float lateralBefore, float lateralAfter)
    {
        var laser = RightHand()?.Laser;
        if (laser == null || laser.IsDestroyed || laser.CurrentTarget == null)
            return;
        var v = StandFrame().Inverse() * (laser.CurrentHitPoint.ToGodot() - pivot);
        float r = Mathf.Sqrt(v.X * v.X + v.Z * v.Z);
        if (r < 1e-3f)
            return;
        float beta = Mathf.Atan2(v.Z, v.X);
        float across = v.X * Mathf.Cos(_tpOrbitYaw) - v.Z * Mathf.Sin(_tpOrbitYaw);
        float want = across - lateralBefore + lateralAfter;
        if (Mathf.Abs(want) >= r * 0.98f)
            return;
        float a = Mathf.Acos(want / r);
        float first = Mathf.Wrap(a - beta - _tpOrbitYaw, -Mathf.Pi, Mathf.Pi);
        float second = Mathf.Wrap(-a - beta - _tpOrbitYaw, -Mathf.Pi, Mathf.Pi);
        _tpOrbitYaw += Mathf.Abs(first) < Mathf.Abs(second) ? first : second;
    }

    private float ResolveCameraDistance(Vector3 pivot, Vector3 rayDir, float freeDistance, float userScale, float delta)
    {
        float rayStart = TpCollisionRayStart * userScale;
        float limit = float.PositiveInfinity;

        if (TryProbe(pivot + rayDir * rayStart, rayDir, freeDistance - rayStart, out var point, out var normal))
        {
            float standoff = Mathf.Max(TpCollisionStandoff, _headOutput?.NearClip ?? 0f);
            Vector3 parked = point + normal * standoff;
            limit = Mathf.Max((parked - pivot).Dot(rayDir), rayStart);
        }

        if (limit <= _tpObstructionLimit || _tpObstructionLimit >= freeDistance)
        {
            _tpObstructionLimit = limit;
        }
        else
        {
            float target = Mathf.Min(limit, freeDistance);
            _tpObstructionLimit = Mathf.Lerp(_tpObstructionLimit, target, Mathf.Clamp(delta * TpCollisionReleaseRate, 0f, 1f));
            if (_tpObstructionLimit >= freeDistance - 0.001f)
                _tpObstructionLimit = limit;
        }

        return Mathf.Min(freeDistance, _tpObstructionLimit);
    }

    // ray against the focused worlds solid bodies, skipping the local rig, grabbable props and hung images
    // the physics hook already skips bodies it cant resolve to a slot in this world, which keeps every character body out
    private bool TryProbe(Vector3 origin, Vector3 direction, float length, out Vector3 point, out Vector3 normal)
    {
        point = default;
        normal = default;
        var root = (_engine ?? Lumora.Core.Engine.Current)?.WorldManager?.FocusedWorld?.LocalUser?.Root;
        var physics = root?.World?.Physics;
        var rootSlot = root?.Slot;
        if (physics == null || rootSlot == null || length <= 0f)
            return false;

        _rayExclude.Clear();
        _rayExclude.Add(rootSlot);
        var from = origin.ToLumora();
        var dir = direction.ToLumora();
        for (int pass = 0; pass < 4; pass++)
        {
            if (!physics.Raycast(from, dir, length, _rayExclude, out var hit))
                return false;
            if (hit.Slot != null && (hit.Slot.GetComponent<Grabbable>() != null
                || hit.Slot.GetComponent<Lumora.Core.Assets.ImageProvider>() != null))
            {
                _rayExclude.Add(hit.Slot);
                continue;
            }
            point = hit.Point.ToGodot();
            normal = hit.Normal.ToGodot();
            return true;
        }
        return false;
    }

    private bool TryGetOrbitPivot(out Vector3 pivot, out float userScale)
    {
        pivot = Vector3.Zero;
        userScale = 1f;

        // Engine.Current as a backstop, an unset _engine returns no rig forever, view frozen with no error, lovely
        var engine = _engine ?? Lumora.Core.Engine.Current;
        var userRoot = engine?.WorldManager?.FocusedWorld?.LocalUser?.Root;
        if (userRoot == null || userRoot.IsDestroyed || userRoot.Slot == null)
        {
            _tpAnchorRoot = null;
            _tpHeadSlot = null;
            return false;
        }

        if (!ReferenceEquals(userRoot, _tpAnchorRoot) || _tpHeadSlot == null || _tpHeadSlot.IsDestroyed)
        {
            _tpAnchorRoot = userRoot;
            _tpHeadSlot = userRoot.HeadSlot;
        }

        var head = userRoot.GetRegisteredComponent<Lumora.Core.Components.Avatar.AvatarEquipManager>()?.AvatarHead ?? _tpHeadSlot;
        var pivotPos = (head != null && !head.IsDestroyed)
            ? head.GlobalPosition
            : userRoot.Slot.GlobalPosition + new Lumora.Core.Math.float3(0f, TpFallbackEyeHeight, 0f);

        pivot = pivotPos.ToGodot();
        userScale = UserScale();
        return true;
    }

    private float UserScale()
    {
        var root = (_engine ?? Lumora.Core.Engine.Current)?.WorldManager?.FocusedWorld?.LocalUser?.Root;
        float scale = root?.Slot?.LocalScaleToGlobal(1f) ?? 1f;
        return float.IsFinite(scale) ? Mathf.Clamp(scale, TpMinUserScale, TpMaxUserScale) : 1f;
    }

    private float GetCharacterBodyYaw()
    {
        var slot = (_engine ?? Lumora.Core.Engine.Current)?.WorldManager?.FocusedWorld?.LocalUser?.Root?.Slot;
        if (slot == null) return 0f;
        var rot = slot.GlobalRotation;
        return (StandFrame().Inverse() * new Quaternion(rot.x, rot.y, rot.z, rot.w)).GetEuler().Y;
    }

    // local user's gravity-tilted frame. yaw and pitch go about their up so the orbit stays level to them
    private Quaternion StandFrame()
    {
        var stand = (_engine ?? Lumora.Core.Engine.Current)?.WorldManager?.FocusedWorld?.LocalUser?.Root?.Slot
            ?.GetComponent<Lumora.Core.Components.LocomotionController>()?.Stand ?? Lumora.Core.Math.floatQ.Identity;
        return new Quaternion(stand.x, stand.y, stand.z, stand.w);
    }

    // FREE CAM

    private void SeedFreeCamFromActiveCamera(bool pullBack)
    {
        var active = Lumora.Source.Godot.Bootstrap.XRModeManager.Instance?.CurrentCamera;
        if (active == null)
            return;
        _freeCamPos = active.GlobalPosition;
        var euler = active.GlobalTransform.Basis.GetEuler();
        _freeCamPitch = euler.X;
        _freeCamYaw = euler.Y;
        if (!pullBack)
            return;

        // back out behind the eyes, stopping short of any wall
        var basis = active.GlobalTransform.Basis;
        Vector3 back = basis.Z.Normalized() * FreeCamPullBack * UserScale() + Vector3.Up * FreeCamLift * UserScale();
        float length = back.Length();
        if (length < 1e-4f)
            return;
        Vector3 dir = back / length;
        if (TryProbe(_freeCamPos, dir, length, out var point, out var normal))
            back = dir * Mathf.Max((point + normal * 0.1f - _freeCamPos).Dot(dir), 0f);
        _freeCamPos += back;
    }

    private void RefreshFreeCamLabel()
    {
        if (_freeCamLabel == null) return;
        var name = _engine?.WorldManager?.FocusedWorld?.LocalUser?.UserName?.Value;
        _freeCamLabel.Text = (string.IsNullOrEmpty(name) ? FreeCamTag : FreeCamNamed(name)).Resolve();
    }

    // pad look stick in radians this frame, same sense as the mouse. zero while desktop input or the view is held
    private static Vector2 StickLook()
    {
        if (UserInputState.FocusedDesktopInputSuppressed || UserInputState.FocusedViewHeld)
            return Vector2.Zero;
        var look = Lumora.Core.Engine.Current?.InputInterface?.StickLook.Delta ?? default;
        return new Vector2(look.x, look.y);
    }

    private Quaternion FreeCamRotation()
        => Quaternion.FromEuler(new Vector3(0f, _freeCamYaw, 0f)) * Quaternion.FromEuler(new Vector3(_freeCamPitch, 0f, 0f));

    private void LookAtPoint(Vector3 point)
    {
        var dir = point - _freeCamPos;
        if (dir.LengthSquared() < 1e-8f)
            return;
        dir = dir.Normalized();
        _freeCamYaw = Mathf.Atan2(-dir.X, -dir.Z);
        _freeCamPitch = Mathf.Clamp(Mathf.Asin(Mathf.Clamp(dir.Y, -1f, 1f)), -Mathf.Pi * 0.499f, Mathf.Pi * 0.499f);
    }

    private void UpdateFreeCam(float dt, CameraActions? camera, Vector2 look, Vector2 stick, bool drag, bool orbit, bool frozen, bool padHint)
    {
        if (_headOutput == null) return;

        // follow the focused object unless a hand is carrying it
        if (_focusTarget != null)
        {
            if (_focusTarget.IsDestroyed)
            {
                _focusTarget = null;
            }
            else
            {
                var now = _focusTarget.GlobalPosition.ToGodot();
                if (!IsCarried(_focusTarget))
                {
                    var moved = now - _focusLast;
                    _freeCamPos += moved;
                    _focusCenter += moved;
                }
                _focusLast = now;
            }
        }

        if (!frozen)
        {
            var oldRotation = FreeCamRotation();
            if (orbit && !_orbitWasHeld)
                _orbitPivot = _focusTarget != null ? _focusCenter : OrbitPivotUnderPointer(oldRotation);

            // mouse looks only while locked, held ctrl + right or no free cursor for a pad user
            bool mouseLooks = drag || orbit || padHint;
            if (mouseLooks)
            {
                _freeCamYaw -= look.X;
                _freeCamPitch -= look.Y;
            }
            _freeCamYaw -= stick.X;
            _freeCamPitch -= stick.Y;
            _freeCamPitch = Mathf.Clamp(_freeCamPitch, -Mathf.Pi * 0.499f, Mathf.Pi * 0.499f);

            // orbiting a pivot rotates the position by the same turn as the view
            if (orbit && _orbitPivot is { } pivot)
            {
                var turn = FreeCamRotation() * oldRotation.Inverse();
                _freeCamPos = pivot + turn * (_freeCamPos - pivot);
            }

            if ((drag || orbit) && camera != null && !UserInputState.FocusedScrollWheelCaptured)
            {
                float zoom = camera.Zoom.Value + camera.OrbitZoom.Value;
                if (zoom != 0f)
                {
                    Vector3? toward = orbit ? _orbitPivot : _focusTarget != null ? _focusCenter : null;
                    if (toward is { } point)
                    {
                        var away = _freeCamPos - point;
                        float scale = Mathf.Pow(1f - FreeCamZoomShare, zoom);
                        _freeCamPos = point + away * scale;
                    }
                    else
                    {
                        _freeCamPos += FreeCamRotation() * Vector3.Forward * zoom * FreeCamZoomStep;
                    }
                }
            }

            float speed = camera?.FlyFast.Held == true ? FreeCamBaseSpeed * FreeCamFastMult : FreeCamBaseSpeed;
            var move = Vector3.Zero;
            if (camera != null)
            {
                // move action is +Y forward, camera local forward is -Z
                var plane = camera.FlyMove.Value;
                move.X = plane.x;
                move.Z = -plane.y;
                move.Y = camera.FlyVertical.Value;
            }
            // keys are normalized on diagonals, a half-pushed stick flies at half speed
            if (move.LengthSquared() > 0.001f)
                _freeCamPos += (FreeCamRotation() * (move.LengthSquared() > 1f ? move.Normalized() : move)) * speed * dt;
        }
        _orbitWasHeld = orbit;

        _headOutput.SetPositionOverride(_freeCamPos);
        _headOutput.SetRotationOverride(FreeCamRotation());

        if (_freeCamIndicator != null && _freeCamIndicator.IsInsideTree())
            _freeCamIndicator.GlobalPosition = _freeCamPos;
    }

    // alt + right orbit pivot with nothing focused, the laser hit or else a couple of metres ahead
    private Vector3 OrbitPivotUnderPointer(Quaternion rotation)
    {
        var laser = RightHand()?.Laser;
        if (laser != null && !laser.IsDestroyed && (laser.CurrentHitSlot != null || laser.CurrentColliderHitSlot != null))
            return (laser.CurrentHitSlot != null ? laser.CurrentHitPoint : laser.CurrentColliderHitPoint).ToGodot();
        return _freeCamPos + rotation * Vector3.Forward * OrbitFallbackDistance * UserScale();
    }

    private static bool IsCarried(Lumora.Core.Slot target)
    {
        foreach (var grabbable in target.GetComponentsInChildren<Grabbable>())
        {
            if (grabbable.IsGrabbed)
                return true;
        }
        return false;
    }

    private static float SmootherStep(float t)
    {
        t = Mathf.Clamp(t, 0f, 1f);
        return t * t * t * (t * (t * 6f - 15f) + 10f);
    }
}
