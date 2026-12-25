// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core;
using Lumora.Core.Math;
using Lumora.Core.Input;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components;

[ComponentCategory("Users")]
[DefaultUpdateOrder(-600000)]
public class LocomotionController : Component
{
    public override void OnStart()
    {
        base.OnStart();
        if (UpdateOrder == 0)
            UpdateOrder = -600000;
    }

    // PARAMETERS

    // DirectDelta is normalized (1.0 = full screen height swipe). Pi = 180 degrees for a full swipe
    public float MouseSensitivity { get; set; } = MathF.PI;
    public float MaxPitch { get; set; } = 89.0f;

    // user allows being scaled (grab-scale, world zoom). the context menu shows it as a toggle at default scale
    public readonly Sync<bool> ScalingEnabled = new();

    // keeps the size they picked from their own grips, resize bind and undo. a world, host or script still resizes
    // them, its against accidents not a permission - xlinka
    public readonly Sync<bool> ScaleLocked = new();

    // their own resize input goes through only with scaling on and no lock
    public bool SelfScaleAllowed => ScalingEnabled.Value && !ScaleLocked.Value;

    // owner's active module, picked only on the owner's machine and written here for the others -xlinka
    [NonPersistent]
    public readonly SyncRef<LocomotionModule> CurrentModule = new();

    public override void OnInit()
    {
        base.OnInit();
        // off till the user turns it on from the context menu, a stray two-hand grip or ctrl+scroll resizes users who
        // never meant to. avatar size still applies -xlinka
        ScalingEnabled.Value = false;
    }

    // STATE

    private CharacterController _characterController = null!;
    private UserRoot _userRoot = null!;
    private UserInputState _inputState = null!;
    private DesktopHeadDrive _headDrive = null!;
    private readonly DesktopFreeLook _freeLook = new();
    private DesktopViewMode _viewMode = DesktopViewMode.FirstPerson;
    private Mouse _mouse = null!;
    private IKeyboardDriver _keyboardDriver = null!;
    private InputInterface _inputInterface = null!;
    private readonly System.Collections.Generic.List<LocomotionModule> _modules = new();
    private LocomotionModule _activeModule = null!;
    private bool _moduleSuspended;
    private LocomotionPermissions _permissions = null!;

    private float _pitch = 0.0f;
    private float _yaw = 0.0f;
    private float _crouchBlend = 1.0f;   // smoothed eye-height fraction (1 standing .. CrouchHeight/StandingHeight)
    private bool _mouseCaptured = false;
    private bool _userReleased;
    private bool _initialized = false;
    private bool _loggedMissingUserRoot = false;
    private bool _loggedActiveUserState = false;

    public UserInputState InputState => _inputState;

    // the free look key's turn on a first person screen view, zero otherwise. a posed head takes it too -xlinka
    public float FreeLookYaw => _viewMode == DesktopViewMode.FirstPerson ? _freeLook.Yaw : 0f;
    public float FreeLookPitch => _viewMode == DesktopViewMode.FirstPerson ? _freeLook.Pitch : 0f;

    // local body lifetime only and leaves look and pull controls active - xlinka
    public bool HeldStill { get; set; }
    public LocomotionModule ActiveModule => _activeModule;
    public System.Collections.Generic.IReadOnlyList<LocomotionModule> Modules => _modules;

    // installed locomotions live in a slot of this name on the root, beside the user's own
    public const string ModulesRootName = "Movement Modes";
    private double _nextModuleLook;

    // modules kept in registration order (Walk, Noclip, ...), switching is by list position, not priority
    public void RegisterModule(LocomotionModule module)
    {
        if (module == null || _modules.Contains(module))
            return;
        _modules.Add(module);
    }

    public void UnregisterModule(LocomotionModule module)
    {
        if (module == null) return;
        if (_activeModule == module)
        {
            if (!_moduleSuspended)
                _activeModule.DeactivateInternal();
            _activeModule = null!;
        }
        _modules.Remove(module);
    }

    // INITIALIZATION

    public override void OnAwake()
    {
        base.OnAwake();

        // no TryInitializeLocalUser() here, OnAwake is inside the allocation soft-block and each attach logs a RefID
        // warning
        // first OnUpdate calls it anyway, one frame later, outside the block -xlinka
        LumoraLogger.Debug($"LocomotionController: OnAwake started");
    }

    private void CaptureMouse()
    {
        _mouseCaptured = true;
        _inputState?.SetMouseCaptureRequested(true);
    }


    internal void SuspendInput()
    {
        if (_moduleSuspended || _activeModule == null)
            return;
        using var bypass = World?.DataModelPermissions?.EnterSystemBypass();
        _activeModule.DeactivateInternal();
        _moduleSuspended = true;
        _characterController?.SetMovementDirection(float3.Zero);
        _characterController?.SetSimulationEnabled(false);
        _characterController?.SetCrouching(false);
        _characterController?.SetSprinting(false);
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);

        // every open world has a local avatar but only the focused one gets input
        // suspend the module too so a pending blink/turn can't commit on return
        if (World?.IsFocused != true)
        {
            _freeLook.Lapse();
            SuspendInput();
            return;
        }

        // late-bind InputInterface, it may not exist during Awake
        if (_inputInterface == null && Lumora.Core.Engine.Current?.InputInterface != null)
        {
            _inputInterface = Lumora.Core.Engine.Current.InputInterface;
            _mouse = _inputInterface.Mouse;
            _keyboardDriver = _inputInterface.GetKeyboardDriver();
        }

        if (!TryInitializeLocalUser())
            return;

        if (_characterController == null || !(_userRoot?.IsLocalUserRoot ?? false))
            return;

        // bypass, root slot is host-allocated under the authority byte, User<->UserRoot link lags during join
        // without it local move and turn writes are silently denied right after joining ffs -xlinka
        using var permBypass = World?.DataModelPermissions?.EnterSystemBypass();

        if (_moduleSuspended)
        {
            _moduleSuspended = false;
            ResumeCharacter();
            if (_activeModule is { IsDestroyed: false })
                _activeModule.ActivateInternal(this);
        }

        RefreshModules();
        EnsurePlatformModule();

        StepFreeLook(delta);
        HandleMouseLook(delta);

        // head/body rotation before movement so the basis uses the latest look
        UpdateHead();

        HandleDesktopScaling();
        MovementInputs.UpdateSprintToggle(_inputInterface!, delta);
        UpdateSlowWalk();

        if (HeldStill)
            _characterController?.SetMovementDirection(float3.Zero);
        else
            _activeModule?.OnModuleUpdate(delta);
        CatchFall();
        WatchHeldSticks(delta);
    }

    private void CatchFall()
    {
        var root = _userRoot?.Slot;
        if (root == null || World == null || !FallRespawn.MightBeBelow(World, root.GlobalPosition) || !TakesFallRespawn)
            return;
        var spawn = FallRespawn.SpawnPoint(World);
        if (!FallRespawn.IsBelow(World, root.GlobalPosition, spawn))
            return;
        LumoraLogger.Log($"LocomotionController: fell below the world at {root.GlobalPosition}, back to the spawn at {spawn}");
        FallRespawn.PutBack(_userRoot!, _characterController, spawn);
    }

    // only a body the world's pull acts on gets caught. a seat holds its sitter wherever it goes, noclip and a world
    // pull go where they're taken
    public bool TakesFallRespawn => _activeModule is { FallsWithWorld: true, IsDestroyed: false } && !_moduleSuspended
        && !SeatHoldsCharacter && Slot?.Parent?.GetComponent<Avatar.Seat>() == null && World?.IsUserspace != true;

    // Z toggles slow walk at 0.25 pace, sprint turns it off. lives here, not in a module, so it survives a walk/fly switch
    public const float SlowWalkPace = 0.25f;

    public bool SlowWalk { get; private set; }

    private bool _slowWalkHeld;

    private void UpdateSlowWalk()
    {
        bool held = MovementInputs.ReadSlowWalk(_inputInterface);
        if (held && !_slowWalkHeld)
            SlowWalk = !SlowWalk;
        _slowWalkHeld = held;
        if (SlowWalk && MovementInputs.ReadSprint(_inputInterface))
            SlowWalk = false;
    }

    private float _heldPush;
    private bool _heldReported;

    private void WatchHeldSticks(float delta)
    {
        var state = _inputState;
        if (state == null || _inputInterface == null || !(state.FreeCamActive || state.DesktopInputSuppressed))
        {
            _heldPush = 0f;
            _heldReported = false;
            return;
        }
        float turn = MathF.Abs(MovementInputs.ReadTurnAxis(_inputInterface));
        float move = MovementInputs.ReadMovementAxis(_inputInterface).Length;
        if (turn < 0.5f && move < 0.5f)
        {
            _heldPush = 0f;
            return;
        }
        _heldPush += delta;
        if (_heldPush < 1.5f || _heldReported)
            return;
        _heldReported = true;
        LumoraLogger.Log($"[Locomotion] stick pushed {_heldPush:0.0} s while locomotion is held off by: {state.DescribeHolds()}");
    }

    // desktop user scaling = ctrl + wheel. crouch is on C so ctrl is free as the scale modifier
    // outer bounds only, the real range comes from the role (DomainCaps) -xlinka
    private const float MinUserScale = 1e-6f;
    private const float MaxUserScale = 1e16f;

    public float ClampUserScale(float requested)
    {
        float scale = System.Math.Clamp(requested, MinUserScale, MaxUserScale);
        var permissions = World?.DataModelPermissions;
        return permissions == null ? scale : permissions.ClampScale(World!.LocalUser, scale);
    }

    private void HandleDesktopScaling()
    {
        if (_inputInterface == null || _inputInterface.IsVRActive)
            return;
        if (_inputInterface.IsDashboardOpen)
            return;
        if (!SelfScaleAllowed)
            return;
        // free cam zooms on the same ctrl + wheel, don't scale the body too
        if (_inputState?.FreeCamActive == true)
            return;

        float scroll = _inputInterface.Actions?.Locomotion.ScaleUser.Value ?? 0f;
        if (scroll == 0f)
            return;

        float factor = MathF.Pow(1.12f, scroll);
        // feet pinned so the scale and its undo land in the same spot
        var feet = _userRoot.FeetPosition;
        _userRoot.GlobalScale = ClampUserScale(_userRoot.GlobalScale * factor);
        _userRoot.ShiftBy(feet - _userRoot.FeetPosition);
    }

    private bool TryInitializeLocalUser()
    {
        if (_initialized)
            return true;

        if (_userRoot == null)
        {
            _userRoot = Slot.GetComponent<UserRoot>();
            if (_userRoot == null)
            {
                if (!_loggedMissingUserRoot)
                {
                    LumoraLogger.Warn("LocomotionController: No UserRoot found!");
                    _loggedMissingUserRoot = true;
                }
                return false;
            }
        }

        if (!_loggedActiveUserState)
        {
            LumoraLogger.Debug($"LocomotionController: UserRoot.ActiveUser={_userRoot.ActiveUser?.UserName?.Value ?? "(null)"}, World.LocalUser={World?.LocalUser?.UserName?.Value ?? "(null)"}");
            _loggedActiveUserState = true;
        }

        if (!_userRoot.IsLocalUserRoot)
            return false;

        _characterController = Slot.GetComponent<CharacterController>();
        if (_characterController == null)
        {
            LumoraLogger.Warn("LocomotionController: No CharacterController found!");
            return false;
        }

        _inputState = Slot.GetComponent<UserInputState>() ?? Slot.AttachComponent<UserInputState>();
        _headDrive = Slot.GetComponent<DesktopHeadDrive>() ?? Slot.AttachComponent<DesktopHeadDrive>();

        _inputInterface = Lumora.Core.Engine.Current?.InputInterface!;
        if (_inputInterface != null)
        {
            _mouse = _inputInterface.Mouse;
            _keyboardDriver = _inputInterface.GetKeyboardDriver();
            LumoraLogger.Debug($"LocomotionController: Input bound - Mouse={_mouse != null}, Keyboard={_keyboardDriver != null}");
        }
        else
        {
            LumoraLogger.Warn("[LocomotionController] No InputInterface found - will try late binding");
        }

        EnsureDefaultModules();
        ActivateDefaultModule();

        if (!IsVRActive())
            _inputState.SetMouseCaptureRequested(true);

        LumoraLogger.Debug($"LocomotionController: Initialized for user '{_userRoot.ActiveUser?.UserName?.Value}' (VR={IsVRActive()}, Module={_activeModule?.DisplayName})");
        _initialized = true;
        return true;
    }

    private void EnsureDefaultModules()
    {
        // attach order IS list order, default is the first usable entry. walk stays first or every user spawns into bloody blink
        if (FindOwnWalk(fly: false) == null)
            Slot.AttachComponent<PhysicalLocomotion>();
        if (FindOwnWalk(fly: true) == null)
        {
            var fly = Slot.AttachComponent<PhysicalLocomotion>();
            fly.Fly.Value = true;
            fly.AirSpeed.Value = DefaultFlySpeed;
        }
        Slot.GetOrAttachComponent<BlinkLocomotion>();
        Slot.GetOrAttachComponent<NoclipLocomotion>();
        Slot.GetOrAttachComponent<NullLocomotionModule>();

        _modules.Clear();
        CollectModules(_modules);
    }

    // metres a second, the default fly's own pace
    private const float DefaultFlySpeed = 10f;

    private PhysicalLocomotion? FindOwnWalk(bool fly)
    {
        foreach (var walk in Slot.GetComponents<PhysicalLocomotion>())
        {
            if (!walk.IsDestroyed && walk.Fly.Value == fly)
                return walk;
        }
        return null;
    }

    // the users own locomotions then the ones installed under the modules slot, in order
    // not the whole root, the avatar hangs there too and what it carries only counts once installed
    private void CollectModules(System.Collections.Generic.List<LocomotionModule> into)
    {
        foreach (var m in Slot.GetComponents<LocomotionModule>())
        {
            if (!m.IsDestroyed)
                into.Add(m);
        }
        if (Slot.FindChild(ModulesRootName) is { IsDestroyed: false } installed)
        {
            foreach (var m in installed.GetComponentsInChildren<LocomotionModule>())
            {
                if (!m.IsDestroyed && m.Enabled.Value)
                    into.Add(m);
            }
        }
    }

    // installed modules come and go, rescanned once a second. losing the active one falls back
    private void RefreshModules()
    {
        double now = World?.Time.TotalTime ?? 0.0;
        if (now < _nextModuleLook)
            return;
        _nextModuleLook = now + 1.0;
        var found = new System.Collections.Generic.List<LocomotionModule>();
        CollectModules(found);
        if (found.Count == _modules.Count && found.TrueForAll(_modules.Contains))
            return;
        _modules.Clear();
        _modules.AddRange(found);
        if (_activeModule != null && (_activeModule.IsDestroyed || !_modules.Contains(_activeModule)))
        {
            _activeModule = null!;
            ActivateDefaultModule();
        }
    }

    // only on this user's machine
    public int Install(Slot templates, bool clearExisting)
    {
        var copy = InstallCopy(templates, clearExisting);
        int count = 0;
        if (copy != null)
        {
            foreach (var _ in copy.GetComponentsInChildren<LocomotionModule>())
                count++;
        }
        return count;
    }

    public Slot? InstallCopy(Slot templates, bool clearExisting)
    {
        if (templates == null || templates.IsDestroyed || !(_userRoot?.IsLocalUserRoot ?? false))
            return null;
        using var engine = World?.DataModelPermissions?.EnterSystemBypass();
        var root = Slot.FindChildOrAdd(ModulesRootName);
        if (clearExisting)
        {
            var old = new System.Collections.Generic.List<Slot>(root.Children);
            foreach (var child in old)
                child.Destroy();
        }
        var copy = templates.Duplicate(root);
        _nextModuleLook = 0;
        RefreshModules();
        return copy;
    }

    public bool IsModuleUsable(LocomotionModule module) => module != null && !module.IsDestroyed && module.CanActivate() && Permissions.CanUseLocomotion(module);

    // same gate as ActivateModule so a denied module (noclip in a locked world) is never picked -xlinka
    private LocomotionModule? FirstUsableModule()
    {
        for (int i = 0; i < _modules.Count; i++)
        {
            if (IsModuleUsable(_modules[i]))
                return _modules[i];
        }
        return null;
    }

    private LocomotionModule? PreferredOrDefaultModule()
    {
        string preferred = EngineSettings.PreferredLocomotion;
        if (!string.IsNullOrEmpty(preferred))
        {
            for (int i = 0; i < _modules.Count; i++)
            {
                var module = _modules[i];
                if (string.Equals(module.DisplayName, preferred, StringComparison.OrdinalIgnoreCase) && IsModuleUsable(module))
                    return module;
            }
        }
        return FirstUsableModule();
    }

    // preferred module if set and usable, else the first usable one
    private void ActivateDefaultModule()
    {
        var pick = PreferredOrDefaultModule();
        if (pick != null && pick != _activeModule)
            ActivateModule(pick);
    }

    // selection is sticky, but if the current module becomes ineligible (permission revoked, VR dropped) fall back to
    // the first usable one
    // never overrides an eligible user choice
    private void EnsurePlatformModule()
    {
        if (_activeModule == null || !IsModuleUsable(_activeModule))
        {
            var pick = FirstUsableModule();
            if (pick != null && pick != _activeModule)
                ActivateModule(pick);
        }

        if (!IsVRActive() && !_mouseCaptured && !_userReleased)
            CaptureMouse();
    }

    private bool IsVRActive()
    {
        if (_inputInterface == null)
            return false;

        bool controllersTracked = _inputInterface.LeftController?.IsTracked == true || _inputInterface.RightController?.IsTracked == true;
        bool headTracked = _inputInterface.HeadDevice?.IsTracked == true;
        return _inputInterface.VR_Active && (controllersTracked || headTracked);
    }

    private void HandleMouseLook(float delta)
    {
        var actions = _inputInterface?.Actions;
        if (actions?.Locomotion.ToggleMouseCapture.Pressed == true && actions.Menu.ToggleDashboard.Pressed != true)
        {
            _mouseCaptured = !_mouseCaptured;
            _userReleased = !_mouseCaptured;
            _inputState?.SetMouseCaptureRequested(_mouseCaptured);
            Lumora.Core.Logging.Logger.Debug($"[LocomotionController] Mouse capture toggled: {_mouseCaptured}");
        }

        bool freeCam = _inputState?.FreeCamActive ?? false;
        bool lookSuppressed = _inputState?.MouseLookSuppressed ?? false;
        bool inputSuppressed = _inputState?.DesktopInputSuppressed ?? false;
        // free cursor users (context menu, chat box) hold the view still
        bool viewHeld = _inputState?.ViewHeld ?? false;

        if (freeCam || lookSuppressed || inputSuppressed || viewHeld)
            return;

        // pad look stick turns the view in mouse units, same clamp, captured or not since a stick has no cursor
        // reads zero in a headset
        float2 look = float2.Zero;
        if (_mouse != null && _mouseCaptured)
            look += _mouse.DirectDelta.Value * MouseSensitivity;
        if (_inputInterface != null)
            look += _inputInterface.StickLook.Delta;
        if (look == float2.Zero)
            return;
        // a zoomed lens turns slower by the same amount or the crosshair skates past what you zoomed in on - xlinka
        look *= _inputInterface?.ViewZoom.LookScale ?? 1f;

        float maxPitchRad = MaxPitch * (float)System.Math.PI / 180f;
        // free look turns the head and the view on their own, the body keeps its heading -xlinka
        if (_freeLook.Engaged)
        {
            _freeLook.Turn(look, _pitch, maxPitchRad);
            return;
        }
        _yaw -= look.x;
        _pitch -= look.y;
        _pitch = System.Math.Clamp(_pitch, -maxPitchRad, maxPitchRad);
    }

    // a screen only, the free camera and a focused panel already hold the body. the head drive carries it to every
    // machine so their avatars keep the root's heading too -xlinka
    private void StepFreeLook(float delta)
    {
        bool allowed = !IsVRActive() && _inputState?.FreeCamActive != true;
        _freeLook.Step(_inputInterface, allowed, _viewMode == DesktopViewMode.FirstPerson, delta);
        var drive = _headDrive;
        if (drive != null && !drive.IsDestroyed && drive.FreeLook.Value != _freeLook.Holds)
            drive.FreeLook.Value = _freeLook.Holds;
    }

    // third person is camera state, external camera not free-cam
    // keying off MouseLookSuppressed turns the avatar to the camera when a menu opens -xlinka
    private bool IsThirdPerson =>
        _inputState?.ExternalCameraActive == true && _inputState?.FreeCamActive != true;

    // THE HEAD
    // view and head are two poses, raw camera on the head snaps the fucking neck through 180 on an orbit spin -xlinka
    private void StepHeadDrive(float dt)
    {
        var drive = _headDrive;
        if (drive == null || drive.IsDestroyed)
        {
            drive = Slot.GetComponent<DesktopHeadDrive>() ?? Slot.AttachComponent<DesktopHeadDrive>();
            _headDrive = drive;
        }

        var mode = DesktopHeadDrive.ResolveMode(_inputState);
        if (mode != _viewMode)
        {
            // leaving an external view the head is the look again, the body swings round under it (root rotate pins
            // the head)
            // mouse resumes from the heads heading not the bodys
            if (mode == DesktopViewMode.FirstPerson)
            {
                // unless free look holds the body, then the head's turn is the free look's and eases back -xlinka
                if (_freeLook.Holds)
                {
                    _freeLook.Take(drive.HeadYaw - _yaw, drive.HeadPitch - _pitch);
                }
                else
                {
                    _yaw = drive.HeadYaw;
                    _pitch = drive.HeadPitch;
                }
            }
            else if (mode == DesktopViewMode.ThirdPerson)
            {
                _freeLook.Drop();
            }
            _viewMode = mode;
        }
        else if (mode == DesktopViewMode.ThirdPerson && _yaw != drive.FaceYaw)
        {
            drive.Simulation.ResetFace(_yaw);
        }

        var frame = new DesktopHeadSimulation.Frame
        {
            Mode = mode,
            Delta = dt,
            LookYaw = _yaw + _freeLook.Yaw,
            LookPitch = _pitch + _freeLook.Pitch,
            BodyYaw = _yaw,
            HoldFace = _freeLook.Engaged,
        };
        if (mode == DesktopViewMode.ThirdPerson)
        {
            var input = _inputInterface;
            if (input != null && input.DesktopCameraPoseValid)
                frame.ViewForward = StandBack * (input.DesktopCameraRotation * float3.Backward);
            frame.Movement = StandBack * ReadWorldMovement(dt);
            frame.HandReady = TryGetHandAim(out frame.HandAimDirection);
            frame.HandAimDirection = StandBack * frame.HandAimDirection;
        }
        drive.Step(frame);

        if (mode == DesktopViewMode.ThirdPerson)
        {
            _yaw = drive.FaceYaw;
            _pitch = drive.HeadPitch;
        }
    }

    // metres pushed this frame, world space, same axis and basis as the walk module so orbit checks match the feet
    private float3 ReadWorldMovement(float dt)
    {
        if (_inputInterface == null || _inputState == null)
            return float3.Zero;
        if (_inputState.FreeCamActive || _inputState.DesktopInputSuppressed || _inputState.MovementSuppressed)
            return float3.Zero;

        var axis = MovementInputs.ShapeMovement(MovementInputs.ReadMovementAxis(_inputInterface));
        if (axis.LengthSquared <= 1e-6f)
            return float3.Zero;

        GetMovementBasis(out var forward, out var right);
        float speed = (_characterController?.GetCurrentSpeed() ?? 0f) * (SlowWalk ? SlowWalkPace : 1f);
        return (forward * axis.y + right * axis.x) * (speed * dt);
    }

    // pointing hand's flattened direction from the head, only while its laser is over something actionable
    private bool TryGetHandAim(out float3 direction)
    {
        direction = float3.Zero;
        var controller = ResolveControllerSlot(ref _rightControllerSlot, Input.BodyNode.RightController);
        var laser = ResolveRightLaser(controller);
        var head = _userRoot?.HeadSlot;
        if (laser == null || head == null || head.IsDestroyed || !laser.IsActive || !laser.HasAimPoint)
            return false;

        float3 toTarget = laser.AimPoint - head.GlobalPosition;
        float3 up = _characterController?.Up ?? float3.Up;
        toTarget -= up * float3.Dot(toTarget, up);
        if (toTarget.LengthSquared <= 1e-6f)
            return false;
        direction = toTarget.Normalized;
        return true;
    }

    private const float POS_THRESHOLD_SQ = 0.0001f * 0.0001f;
    // microscopic on purpose, only skips a truly still frame
    // the camera reads the head slot, a 0.0001 gate (~1.6 deg) freezes the look till mouse motion piles past it then
    // jumps. that stepping IS the mouse-look jitter -xlinka
    private const float ROT_THRESHOLD = 0.0000001f;

    private StreamedTransform _rootStreamDriver = null!;

    // StreamedTransform on the root slot, the Root stream carries root rotation so turn writes must be SILENT or
    // it replicates over BOTH stream and delta
    // re-checks till found (attached during avatar build) then caches -xlinka
    private bool RootIsStreamed()
    {
        if (_rootStreamDriver == null || _rootStreamDriver.IsDestroyed)
            _rootStreamDriver = Slot?.GetComponent<StreamedTransform>()!;
        return _rootStreamDriver != null && !_rootStreamDriver.IsDestroyed;
    }

    // the root turn the screen look made this world update, radians about LookTurnUp, pivoting on the head. a panel
    // pinned to the user undoes only this, seats, teleports, respawns and turn keys still carry it round
    public float LookTurn { get; private set; }
    public float3 LookTurnUp { get; private set; } = float3.Up;
    public ulong LookTurnUpdate { get; private set; }

    // first person only, outside turns are already in the root by now so the rest of _yaw is the look. third person
    // turns the body to the way it walks, that's no look
    private void NoteLookTurn(floatQ before)
    {
        if (_viewMode != DesktopViewMode.FirstPerson || World == null)
            return;
        float turn = _yaw - Heading(StandBack * before);
        turn -= 2f * MathF.PI * MathF.Round(turn / (2f * MathF.PI));
        LookTurn = turn;
        LookTurnUp = Stand * float3.Up;
        LookTurnUpdate = World.Time.UpdateIndex;
    }

    private void SetRootRotation(floatQ rotation)
    {
        if (RootIsStreamed())
            Slot.SetGlobalRotationSilently(rotation); // root stream carries it, don't also delta it
        else
            Slot.GlobalRotation = rotation;
    }

    // pivot on the head like a stick turn, writing the rotation onto the root spins the rig about the root origin -xlinka
    private void SetRootRotationAroundHead(floatQ rotation)
    {
        if (_userRoot == null)
        {
            SetRootRotation(rotation);
            return;
        }
        _userRoot.RotateAroundHead((rotation * Slot.GlobalRotation.Inverse).Normalized);
    }

    private void UpdateHead()
    {
        if (_userRoot?.HeadSlot == null)
            return;

        bool headTracked = _inputInterface?.HeadDevice?.IsTracked == true;
        if (headTracked)
            return;

        float userHeight = _inputInterface?.UserHeight ?? InputInterface.DEFAULT_USER_HEIGHT;
        // crouch lowers the EYE POINT in root space, head target drops, floor stays, avatar squats -xlinka
        float crouchTarget = _characterController != null && _characterController.IsCrouching
            ? _characterController.CrouchHeight / System.MathF.Max(_characterController.StandingHeight, 0.1f)
            : 1f;
        float dt = World?.Time.Delta ?? (1f / 60f);
        _crouchBlend += (crouchTarget - _crouchBlend) * (1f - System.MathF.Exp(-10f * System.MathF.Max(dt, 1e-4f)));
        float headHeight = (userHeight - InputInterface.EYE_HEAD_OFFSET) * _crouchBlend;
        var newHeadPos = new float3(0, headHeight, 0);

        _characterController?.FollowRoot();
        AdoptOutsideTurn();

        // drive runs between mouse look and the body turn, needs this frames look and in third person the body turn
        // takes its heading from the drive
        StepHeadDrive(dt);

        var newBodyRot = Stand * floatQ.FromEuler(new float3(0, _yaw, 0));
        var currentBodyRot = Slot.GlobalRotation;
        float bodyDot = floatQ.Dot(newBodyRot, currentBodyRot);
        // a held turn leaves the root where it is, the head below still takes the look -xlinka
        if (1.0f - (bodyDot < 0 ? -bodyDot : bodyDot) > ROT_THRESHOLD && _inputState?.TurnHeld != true)
        {
            NoteLookTurn(currentBodyRot);
            SetRootRotationAroundHead(newBodyRot);
        }
        NoteRootTurn();

        // after the root turn so the head lands in the root's new frame
        _headDrive?.ApplyToHead(_userRoot.HeadSlot, newHeadPos, Stand);

        // write controller aim rather than grip-offset hand transforms
        // HandTool owns lifted-hand pose and IK owns arm weighting so they must not compete for the transform - xlinka
        float restPitch = -MathF.PI / 2f;

        var rightController = ResolveControllerSlot(ref _rightControllerSlot, Input.BodyNode.RightController);
        if (rightController != null)
        {
            float aimPitch = MathF.Min(MathF.Max(restPitch + _pitch, -MathF.PI / 2f), 0f);
            var targetRot = floatQ.Euler(-MathF.PI / 2f, aimPitch, 0f);
            var restPos = new float3(0.25f, 1.0f, 0f);

            if (!OfferRestToHandTool(ref _rightHandTool, rightController, restPos, targetRot))
            {
                SetIfChanged(rightController, rightController.LocalPosition, restPos);
                if (!TryAimHandAtLaserTarget(rightController, dt))
                    SetIfChanged(rightController, rightController.LocalRotation, targetRot);
            }
        }

        var leftController = ResolveControllerSlot(ref _leftControllerSlot, Input.BodyNode.LeftController);
        if (leftController != null)
        {
            var restPos = new float3(-0.25f, 1.0f, 0f);
            var restRot = floatQ.Euler(MathF.PI / 2f, restPitch, 0f);

            if (!OfferRestToHandTool(ref _leftHandTool, leftController, restPos, restRot))
            {
                SetIfChanged(leftController, leftController.LocalPosition, restPos);
                SetIfChanged(leftController, leftController.LocalRotation, restRot);
            }
        }
    }

    private Interaction.HandTool? _leftHandTool;
    private Interaction.HandTool? _rightHandTool;

    // offers the rest pose to the tool rig under this controller. true = that rig drives the node (tool held in
    // view), don't write it this frame
    private static bool OfferRestToHandTool(ref Interaction.HandTool? cache, Slot controller,
        in float3 restPosition, in floatQ restRotation)
    {
        if (cache == null || cache.IsDestroyed || !ReferenceEquals(cache.Slot?.Parent, controller))
            cache = controller.GetComponentInChildren<Interaction.HandTool>(includeSelf: false);

        // stopped tool rig cant release the node and its last value strands the hand, so disabled means take the node back -xlinka
        if (cache == null || cache.IsDestroyed || !cache.Enabled.Value || cache.Slot?.IsActive != true)
            return false;

        return cache.OfferRestPose(restPosition, restRotation);
    }

    private Slot? _leftControllerSlot;
    private Slot? _rightControllerSlot;
    private Interaction.InteractionBeam? _rightLaserCache;

    // 1/s ease of the pointing hand onto the view aim. beam lands where you look in a couple of frames, a mouse flick
    // doesn't snap the arm
    private const float HandAimSmoothing = 10f;

    private bool TryAimHandAtLaserTarget(Slot controller, float delta)
    {
        if (_inputState?.ExternalCameraActive != true)
            return false;

        var parent = controller.Parent;
        if (parent == null)
            return false;

        var laser = ResolveRightLaser(controller);
        var laserSlot = laser?.Slot;
        if (laser == null || laserSlot == null || !laser.HasAimPoint)
            return false;

        float3 toTarget = laser.AimPoint - laserSlot.GlobalPosition;
        if (toTarget.LengthSquared <= 1e-6f)
            return false;

        float3 wanted = parent.GlobalDirectionToLocal(toTarget.Normalized);
        float3 current = parent.GlobalDirectionToLocal(laserSlot.GlobalRotation * float3.Backward);
        if (wanted.LengthSquared <= 1e-6f || current.LengthSquared <= 1e-6f)
            return false;

        floatQ aimed = Avatar.IK.FabrikSolver.FromToRotation(current.Normalized, wanted.Normalized)
            * controller.LocalRotation.Value;
        float t = System.Math.Clamp(1f - MathF.Exp(-HandAimSmoothing * MathF.Max(delta, 0f)), 0f, 1f);
        SetIfChanged(controller, controller.LocalRotation, floatQ.Slerp(controller.LocalRotation.Value, aimed.Normalized, t));
        return true;
    }

    private Interaction.InteractionBeam? ResolveRightLaser(Slot? controller)
    {
        if (controller == null || controller.IsDestroyed)
            return null;
        if (_rightLaserCache == null || _rightLaserCache.IsDestroyed)
            _rightLaserCache = controller.GetComponentInChildren<Interaction.InteractionBeam>();
        return _rightLaserCache;
    }

    private Slot? ResolveControllerSlot(ref Slot? cache, Input.BodyNode node)
    {
        if (cache == null || cache.IsDestroyed)
            cache = _userRoot?.GetRegisteredComponent<TrackedDeviceDriver>(p => p.PreferredNode.Value == node)?.Slot;
        return cache;
    }

    // a streamed controller gets written silently since the stream is its transport. a plain write would send the
    // desktop hands a second time every frame, and a watcher holds a stream on a plain write. same rule as
    // TrackedDeviceDriver -xlinka
    private static bool Streamed(Slot slot) => slot.GetComponent<StreamedTransform>() is { IsDestroyed: false };

    private static void SetIfChanged(Slot slot, Sync<float3> field, in float3 value)
    {
        if ((field.Value - value).LengthSquared <= POS_THRESHOLD_SQ)
            return;
        if (Streamed(slot))
            field.SetValueSilently(value, change: true);
        else
            field.Value = value;
    }

    private static void SetIfChanged(Slot slot, Sync<floatQ> field, in floatQ value)
    {
        float dot = floatQ.Dot(field.Value, value);
        if (1.0f - (dot < 0 ? -dot : dot) <= ROT_THRESHOLD)
            return;
        if (Streamed(slot))
            field.SetValueSilently(value, change: true);
        else
            field.Value = value;
    }

    public void ApplySnapTurn(float deltaYaw)
    {
        if (_inputState?.TurnHeld == true)
            return;
        _yaw += deltaYaw;

        if (_userRoot != null)
            _userRoot.RotateYawAroundHead(deltaYaw);
        else
            SetRootRotation((floatQ.AxisAngle(_characterController?.Up ?? float3.Up, deltaYaw) * Slot.GlobalRotation).Normalized);
        NoteRootTurn();
    }

    // desktop look writes _yaw onto the root every frame so an outside pose lasts one frame unless it lands here too -xlinka
    public void SyncYawFromRoot()
    {
        float3 rootUp = Slot.GlobalRotation * float3.Up;
        _seatedStand = SeatHoldsCharacter && _characterController is { } body
            && float3.Dot(body.StandUp, float3.Up) < 0.9999f && float3.Dot(body.StandUp, rootUp) < 0.5f
            ? CharacterMotion.Swing(float3.Up, rootUp, float3.Forward)
            : null;
        _yaw = (StandBack * Slot.GlobalRotation).ToEuler().y;
        NoteRootTurn();
    }

    // a root turn this controller didnt write joins the look heading or the next body write undoes it
    // only the turn about up, a screen user stays upright
    // read in the frame gravity has turned the body to so that turn isnt taken for one of these -xlinka
    private floatQ _lastRootRotation = floatQ.Identity;
    private bool _rootTurnKnown;

    private void NoteRootTurn()
    {
        _lastRootRotation = StandBack * Slot.GlobalRotation;
        _rootTurnKnown = true;
    }

    private void AdoptOutsideTurn()
    {
        var now = StandBack * Slot.GlobalRotation;
        if (_rootTurnKnown)
        {
            float dot = floatQ.Dot(now, _lastRootRotation);
            if (1.0f - (dot < 0 ? -dot : dot) > ROT_THRESHOLD)
            {
                float turn = Heading(now) - Heading(_lastRootRotation);
                if (turn > MathF.PI)
                    turn -= 2f * MathF.PI;
                else if (turn < -MathF.PI)
                    turn += 2f * MathF.PI;
                if (float.IsFinite(turn))
                    _yaw += turn;
            }
        }
        _lastRootRotation = now;
        _rootTurnKnown = true;
    }

    // gravity-turned user in a seat built for another up, the seats up wins till release and the users turn waits in the body
    private floatQ? _seatedStand;

    public floatQ Stand => _seatedStand ?? _characterController?.Stand ?? floatQ.Identity;

    private floatQ StandBack => Stand.Inverse;

    // yaw of a rotation's forward (-Z) about up, same angle FromEuler takes
    private static float Heading(floatQ rotation)
    {
        var forward = rotation * float3.Backward;
        return MathF.Atan2(-forward.x, -forward.z);
    }

    // SPACES -xlinka
    private readonly System.Collections.Generic.List<Slot> _spaces = new();

    public void EnterSpace(Slot space)
    {
        if (space == null || space.IsDestroyed || Slot == null || ReferenceEquals(Slot.Parent, space)
            || ReferenceEquals(space, Slot) || space.IsDescendantOf(Slot))
            return;
        for (int i = 0; i < _spaces.Count; i++)
        {
            if (ReferenceEquals(_spaces[i], space))
                return;
        }
        _spaces.Add(Slot.Parent ?? World.RootSlot);
        HangFrom(space);
    }

    public void LeaveSpace(Slot space)
    {
        if (space == null || Slot == null)
            return;
        if (!ReferenceEquals(Slot.Parent, space))
        {
            for (int i = _spaces.Count - 1; i >= 0; i--)
            {
                if (ReferenceEquals(_spaces[i], space))
                    _spaces.RemoveAt(i);
            }
            return;
        }
        Slot? back = null;
        while (back == null && _spaces.Count > 0)
        {
            var last = _spaces[_spaces.Count - 1];
            _spaces.RemoveAt(_spaces.Count - 1);
            if (last is { IsDestroyed: false })
                back = last;
        }
        HangFrom(back ?? World.RootSlot);
    }

    private void HangFrom(Slot parent)
    {
        if (parent == null || parent.IsDestroyed)
            return;
        using (World?.DataModelPermissions?.EnterSystemBypass())
            Slot.SetParent(parent, preserveGlobalTransform: true);
    }

    public void GetMovementBasis(out float3 forward, out float3 right)
    {
        // free looking walks where the body faces, not where the head turned -xlinka
        if (_freeLook.Holds && _userRoot != null)
        {
            forward = Slot.GlobalRotation * float3.Backward;
        }
        else if (IsThirdPerson && _inputInterface?.DesktopCameraPoseValid == true)
        {
            forward = _inputInterface.DesktopCameraRotation * float3.Backward;
        }
        else if (_userRoot != null && _userRoot.HeadSlot != null)
        {
            forward = _userRoot.HeadFacingDirection;
        }
        else if (_inputInterface?.GetBodyNode(Input.BodyNode.Head) is ITrackedDevice headDevice && headDevice.IsTracking)
        {
            forward = headDevice.Rotation * float3.Backward;
        }
        else
        {
            // desktop fallback, use yaw
            floatQ yawRotation = Stand * floatQ.AxisAngle(float3.Up, _yaw);
            forward = yawRotation * float3.Backward;
        }

        // flatten onto the user's floor
        float3 up = _characterController?.Up ?? float3.Up;
        forward -= up * float3.Dot(forward, up);
        if (forward.LengthSquared < 1e-4f)
            forward = Stand * new float3(0, 0, -1); // Default forward is -Z
        forward = forward.Normalized;

        // forward x up = right (right-handed)
        right = float3.Cross(forward, up);
        if (right.LengthSquared < 1e-4f)
            right = float3.Right;
        right = right.Normalized;

        // hand-follow only steers forward, strafe stays on the head so a sideways push steps square to the view
        // whatever the hand does
        // a hand pointing at the floor has no heading once flattened, falls back to the head -xlinka
        if (TryGetHandMoveDirection(out var handForward))
        {
            handForward -= up * float3.Dot(handForward, up);
            if (handForward.LengthSquared >= 1e-4f)
                forward = handForward.Normalized;
        }
    }

    // fly and noclip, pitch kept. third person goes where the camera looks like walking does, the head there turns
    // to an open menu or the laser target and took the flight sideways with it - xlinka
    public float3 GetFlyLook()
    {
        // free looking flies the body's way too, first person keeps the pitch it had when the key went down -xlinka
        if (_freeLook.Holds)
        {
            float3 body = Stand * floatQ.Euler(_yaw, IsThirdPerson ? 0f : _pitch, 0f) * float3.Backward;
            return body.LengthSquared < 1e-6f ? float3.Backward : body.Normalized;
        }
        float3 look = IsThirdPerson && _inputInterface?.DesktopCameraPoseValid == true
            ? _inputInterface.DesktopCameraRotation * float3.Backward
            : _userRoot != null ? _userRoot.HeadFacingRotation * float3.Backward : float3.Backward;
        return look.LengthSquared < 1e-6f ? float3.Backward : look.Normalized;
    }

    // each walking stick steers with its own hand, two at once blend by how hard each pushes forward/back
    // strafe and turn don't count, so turning on the other stick while walking keeps the heading -xlinka
    public bool TryGetHandMoveDirection(out float3 direction)
    {
        direction = float3.Zero;
        if (EngineSettings.MovementDirection != MovementDirection.Hand || IsThirdPerson || !IsVRActive())
            return false;

        ReadMovePush(out float left, out float right);
        float3 sum = float3.Zero;
        if (left >= 0f && TryGetHandForward(Chirality.Left, out var leftForward))
            sum += leftForward * MathF.Max(left, MinMovePush);
        if (right >= 0f && TryGetHandForward(Chirality.Right, out var rightForward))
            sum += rightForward * MathF.Max(right, MinMovePush);
        if (sum.LengthSquared < 1e-6f)
            return false;
        direction = sum.Normalized;
        return true;
    }

    // a hand bound to walk but not pushing still counts, so there's a heading before the stick moves
    private const float MinMovePush = 1e-3f;

    private bool TryGetHandForward(Chirality side, out float3 direction)
    {
        direction = float3.Zero;
        var device = side == Chirality.Left ? _inputInterface?.LeftController : _inputInterface?.RightController;
        if (device?.IsTracked != true)
            return false;

        Slot? source = ResolveHandLaser(side)?.Slot;
        if (source == null || source.IsDestroyed)
            source = side == Chirality.Left ? _userRoot?.LeftHandSlot : _userRoot?.RightHandSlot;
        if (source == null || source.IsDestroyed)
            return false;

        direction = source.GlobalRotation * float3.Backward;
        if (direction.LengthSquared < 1e-6f)
            return false;
        direction = direction.Normalized;
        return true;
    }

    // each hand's forward/back push through Move's own bindings, -1 for a hand with none
    // read the way Move reads them so a stick that also turns or flies only counts the walk part
    private void ReadMovePush(out float left, out float right)
    {
        left = -1f;
        right = -1f;
        var map = _inputInterface?.Actions;
        if (map == null)
            return;

        if (map.TankControlHand != Chirality.None)
        {
            float push = MathF.Abs(map.Locomotion.Move.Value.y);
            if (map.TankControlHand == Chirality.Left) left = push;
            else right = push;
            return;
        }

        var bindings = map.Locomotion.Move.Bindings;
        for (int i = 0; i < bindings.Count; i++)
        {
            var binding = bindings[i];
            var control = binding.Control;
            if (control.Device != Input.Actions.InputDeviceKind.VRController)
                continue;
            if (control.Side != Chirality.Left && control.Side != Chirality.Right)
                continue;

            float push = 0f;
            var source = map.Resolve(control);
            if (source != null && binding.ModifiersSatisfied(source, c => map.Resolve(c)))
            {
                if (Input.Actions.InputControlCatalog.IsVectorControl(control))
                {
                    var value = source.ReadAnalog2D(control) * binding.Scale;
                    if (binding.Source == Input.Actions.BindingAxis.Auto && binding.Target == Input.Actions.BindingAxis.Auto)
                        push = MathF.Abs(value.y);
                    else if (binding.Target == Input.Actions.BindingAxis.Y)
                        push = MathF.Abs(binding.Source == Input.Actions.BindingAxis.Y ? value.y : value.x);
                }
                else if (binding.Target != Input.Actions.BindingAxis.X)
                {
                    float raw = source.ReadAnalog(control);
                    if (raw == 0f && source.ReadDigital(control))
                        raw = 1f;
                    push = MathF.Abs(raw * binding.Scale);
                }
            }
            if (control.Side == Chirality.Left)
                left = MathF.Max(left, push);
            else
                right = MathF.Max(right, push);
        }
    }

    private Interaction.InteractionBeam? _leftLaserCache;

    private Interaction.InteractionBeam? ResolveHandLaser(Chirality side)
    {
        Interaction.InteractionBeam? laser;
        if (side == Chirality.Right)
        {
            laser = ResolveRightLaser(ResolveControllerSlot(ref _rightControllerSlot, Input.BodyNode.RightController));
        }
        else
        {
            var controller = ResolveControllerSlot(ref _leftControllerSlot, Input.BodyNode.LeftController);
            if (controller == null || controller.IsDestroyed)
                return null;
            if (_leftLaserCache == null || _leftLaserCache.IsDestroyed)
                _leftLaserCache = controller.GetComponentInChildren<Interaction.InteractionBeam>();
            laser = _leftLaserCache;
        }

        if (laser == null || laser.IsDestroyed || !laser.Enabled.Value || laser.ControllerSide.Value != side)
            return null;
        return laser;
    }

    // World isnt set when the field initializer runs so bind lazily -xlinka
    private LocomotionPermissions Permissions => _permissions ??= new LocomotionPermissions(World);

    public void ActivateModule(LocomotionModule module)
    {
        if (module == null || !Permissions.CanUseLocomotion(module))
            return;
        if (ReferenceEquals(module, _activeModule))
            return;

        if (!_moduleSuspended)
            _activeModule?.DeactivateInternal();
        _activeModule = module;
        _moduleSuspended = World?.IsFocused != true;
        if (!_moduleSuspended)
            _activeModule.ActivateInternal(this);
        using (World?.DataModelPermissions?.EnterSystemBypass())
            CurrentModule.Target = module;
    }

    public CharacterController CharacterController => _characterController;

    // refocus or a module switch must not restore gravity under a rig still parented to the chair
    // or the user drops out of the pose while the seat counts it as seated -xlinka
    public bool SeatHoldsCharacter => _inputState?.IsMovementSuppressedBy<Avatar.Seat>() == true;

    public void ResumeCharacter()
    {
        if (!SeatHoldsCharacter)
            _characterController?.SetSimulationEnabled(true);
    }

    // noclip flight bypasses the character controller and moves the rig directly
    public UserRoot UserRoot => _userRoot;

    // CLEANUP

    public override void OnDestroy()
    {
        if (_mouseCaptured)
        {
            _inputState?.SetMouseCaptureRequested(false);
            _mouseCaptured = false;
        }

        _inputState?.SetDesktopInputSuppressed(this, false);

        base.OnDestroy();
    }
}
