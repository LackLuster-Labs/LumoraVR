// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Input;
using Lumora.Core.Math;
using Godot;
using Lumora.Source.UI;
using Lumora.Source.Godot.UI;

namespace Lumora.Source.Godot.Input.Drivers;

public class GodotMouseDriver : IMouseDriver, IInputDriver
{
    public bool TouchEnabled { get; set; }
    private Vector2 _touchPosition;
    private Vector2 _touchMotion;
    private bool _touchPrimary;

    public void AddTouchMotion(Vector2 motion) => _touchMotion += motion;
    public void SetTouchPointer(Vector2 position, bool pressed)
    {
        _touchPosition = position;
        _touchPrimary = pressed;
    }
    public void ClearTouchInput()
    {
        _touchMotion = Vector2.Zero;
        _touchPrimary = false;
        _smoothedDelta = float2.Zero;
    }

    // a phone's window always reads focused, so its touch layer passes the app's own focus in here - xlinka
    public bool AppFocused { get; set; } = true;

    // a press the phone's on screen controls took, it never reaches the view or the dash until the button comes up
    private bool _leftTaken;
    public void TakeLeftPress() => _leftTaken = true;

    // a mouse taking over from touch waits for its click like a window being clicked into - xlinka
    public void WaitForClick() => _waitForClick = true;

    // a phone keeps the mode it was last asked for even when it turned it down while a finger had the screen, so a
    // mouse coming back asks again by way of another mode. not more than a few times a second - xlinka
    private const ulong ReaskMilliseconds = 250;
    private bool _mouseSeen;
    private ulong _reaskedAt;

    public int UpdateOrder => 0;
    private float _pendingScrollDelta = 0f;
    private float _pendingHorizontalScrollDelta = 0f;
    private double _lastFrameTime = 0;
    private const float LookReferenceHeight = 1080f;

    // Accumulated motion, only cleared when consumed
    private Vector2 _pendingMotion = Vector2.Zero;
    private global::Godot.Input.MouseModeEnum _lastAppliedMouseMode = global::Godot.Input.MouseModeEnum.Visible;

    // captured mode can warp an unfocused cursor, release it on focus loss - xlinka
    // wait for and swallow the first click after startup or refocus - xlinka
    // focused gamescope and pad input capture immediately so the trackpad stays usable - xlinka
    private bool _waitForClick = !Lumora.Core.SteamDeckPlatform.IsGamescope;
    private bool _swallowClick;
    private bool _anyButtonBefore;

    // touch jumps the pointer and presses in one frame but the dash ray is last frames so hold the press one frame
    // a release inside that frame still clicks -xlinka
    private const float TouchJumpPixels = 16f;
    private Vector2 _pointerAt;
    private Vector2 _pointerAtFrameStart;
    private bool _deferPress;
    private int _deferredPressFrames;

    // reject impossible deltas from recapture/focus glitches, normal fast flicks still pass. pixels, before normalization
    private const float MaxReasonableMotionPerFrame = 2500f;
    private const float MaxReasonableMotionSq = MaxReasonableMotionPerFrame * MaxReasonableMotionPerFrame;

    // smoothing is read from InterfaceSettings.MouseSmoothing every frame so the slider applies live. 0 = raw, best
    // at high refresh rates
    private float2 _smoothedDelta = float2.Zero;

    // off the window by its leave signal or by the cursor against the window rect, whichever says so first. a held
    // button keeps the leave signal back on some desktops, the rect doesnt care
    // wayland never says where a window sits so only the signal works there - xlinka
    private readonly bool _windowPlaceUnknown = DisplayServer.GetName() == "Wayland";
    private bool _windowWatched;
    private bool _pointerOff;

    public GodotMouseDriver()
    {
        // raw events for lower latency, HandleInputEvent does the accumulating
        global::Godot.Input.UseAccumulatedInput = false;
    }

    public void UpdateMouse(Mouse mouse)
    {
        if (mouse == null)
            return;

        bool focused = (DisplayServer.WindowIsFocused() || Lumora.Core.SteamDeckPlatform.IsGamescope) && AppFocused;
        bool rawLeft = global::Godot.Input.IsMouseButtonPressed(MouseButton.Left);
        if (_leftTaken && !rawLeft)
            _leftTaken = false;
        bool ownLeft = rawLeft && !_leftTaken;
        bool anyButton = ownLeft
            || global::Godot.Input.IsMouseButtonPressed(MouseButton.Right)
            || global::Godot.Input.IsMouseButtonPressed(MouseButton.Middle);
        bool clicked = anyButton && !_anyButtonBefore;
        _anyButtonBefore = anyButton;
        if (!focused)
            _waitForClick = true;
        // touch has no cursor to capture, waiting for a click that never comes leaves a phone's view dead
        else if (_waitForClick && (TouchEnabled || PadInUse()))
            _waitForClick = false;

        bool captureWanted = Lumora.Core.Components.UserInputState.FocusedMouseCaptureRequested;
        bool cursorFree = Lumora.Core.Engine.Current?.InputInterface?.CursorFree == true;
        var desiredMouseMode = global::Godot.Input.MouseModeEnum.Visible;
        if (!focused || TouchEnabled)
        {
            desiredMouseMode = global::Godot.Input.MouseModeEnum.Visible;
        }
        // dash first, hide the system cursor but keep motion, we draw our own cursor
        else if (DashboardToggle.IsDashboardVisible)
        {
            desiredMouseMode = global::Godot.Input.MouseModeEnum.Hidden;
            _waitForClick = false;
        }
        // something points with the cursor like an open context menu or a pointing camera, so it stays where put and
        // clicks go to the view like on the dash. the pointer's own reticle follows it, so the system arrow only shows
        // when the reticle is off, two cursors on one spot otherwise - xlinka
        // a pinned cursor is locked so it never wanders off or stops at the screen edge, the pointer keeps the spot it
        // was pinned on
        else if (cursorFree)
        {
            desiredMouseMode = Lumora.Core.Engine.Current?.InputInterface?.CursorPinned == true
                ? global::Godot.Input.MouseModeEnum.Captured
                : Lumora.Core.EngineSettings.ReticleStyle == Lumora.Core.EngineSettings.ReticleShape.Off
                    ? global::Godot.Input.MouseModeEnum.Visible
                    : global::Godot.Input.MouseModeEnum.Hidden;
            _waitForClick = false;
        }
        else if (captureWanted)
        {
            if (_waitForClick && clicked)
            {
                _waitForClick = false;
                _swallowClick = true;
            }
            if (!_waitForClick)
                desiredMouseMode = global::Godot.Input.MouseModeEnum.Captured;
        }
        if (_swallowClick && !anyButton)
            _swallowClick = false;
        bool withheld = !focused || (captureWanted && _waitForClick && !DashboardToggle.IsDashboardVisible);

        if (global::Godot.Input.MouseMode != desiredMouseMode)
        {
            ulong now = Time.GetTicksMsec();
            if (_mouseSeen && Lumora.Core.Engine.IsHandheld && now - _reaskedAt >= ReaskMilliseconds)
            {
                _reaskedAt = now;
                global::Godot.Input.MouseMode = desiredMouseMode == global::Godot.Input.MouseModeEnum.Visible
                    ? global::Godot.Input.MouseModeEnum.Hidden
                    : global::Godot.Input.MouseModeEnum.Visible;
            }
            global::Godot.Input.MouseMode = desiredMouseMode;
        }
        _mouseSeen = false;
        // a phone that hasn't taken the pointer yet leaves a free arrow that stops at the screen edge, so the view
        // waits for the capture instead of turning a bit and sticking
        if (Lumora.Core.Engine.IsHandheld && desiredMouseMode == global::Godot.Input.MouseModeEnum.Captured
            && global::Godot.Input.MouseMode != global::Godot.Input.MouseModeEnum.Captured)
            withheld = true;

        if (_lastAppliedMouseMode != desiredMouseMode)
        {
            // drop stale motion on capture/visibility changes or it jumps for a frame
            _pendingMotion = Vector2.Zero;
            _smoothedDelta = float2.Zero;
            _lastAppliedMouseMode = desiredMouseMode;
        }

        // own delta time, no access to Engine's delta here
        double currentTime = Time.GetTicksMsec() / 1000.0;
        float deltaTime = _lastFrameTime > 0 ? (float)(currentTime - _lastFrameTime) : 0.016f;
        _lastFrameTime = currentTime;

        bool left = ownLeft || (TouchEnabled && _touchPrimary);
        if (_deferPress)
        {
            _deferPress = false;
            _deferredPressFrames = 2;
        }
        if (_deferredPressFrames == 2)
        {
            left = false;
            _deferredPressFrames = 1;
        }
        else if (_deferredPressFrames == 1)
        {
            left = true;
            _deferredPressFrames = 0;
        }
        _pointerAtFrameStart = _pointerAt;
        mouse.LeftButton.UpdateState(!_swallowClick && left);
        mouse.RightButton.UpdateState(!_swallowClick && global::Godot.Input.IsMouseButtonPressed(MouseButton.Right));
        mouse.MiddleButton.UpdateState(!_swallowClick && global::Godot.Input.IsMouseButtonPressed(MouseButton.Middle));
        mouse.MouseButton4.UpdateState(global::Godot.Input.IsMouseButtonPressed(MouseButton.Xbutton1));
        mouse.MouseButton5.UpdateState(global::Godot.Input.IsMouseButtonPressed(MouseButton.Xbutton2));

        Vector2 mousePos = TouchEnabled ? _touchPosition : DisplayServer.MouseGetPosition();
        float2 position = new float2(mousePos.X, mousePos.Y);

        WatchWindow();
        Lumora.Core.Engine.Current?.InputInterface?.ReportCursorInWindow(TouchEnabled
            || global::Godot.Input.MouseMode == global::Godot.Input.MouseModeEnum.Captured
            || (!_pointerOff && OverWindow(mousePos)));

        mouse.DesktopPosition.UpdateValue(position, deltaTime);
        mouse.Position.UpdateValue(position, deltaTime);

        // raw motion from _Input, pixels
        Vector2 motion = _pendingMotion + (TouchEnabled ? _touchMotion : Vector2.Zero);
        _pendingMotion = Vector2.Zero;
        _touchMotion = Vector2.Zero;

        // clamp impossible spikes from alt-tab and recapture glitches
        if (motion.LengthSquared() > MaxReasonableMotionSq)
        {
            motion = motion.Normalized() * MaxReasonableMotionPerFrame;
        }

        float sensitivity = Lumora.Core.EngineSettings.MouseSensitivity;
        float2 normalizedDelta = new float2(
            motion.X / LookReferenceHeight,
            motion.Y / LookReferenceHeight) * sensitivity;

        float smoothFactor = Lumora.Core.EngineSettings.MouseSmoothing;
        if (smoothFactor > 0f)
        {
            _smoothedDelta = float2.Lerp(_smoothedDelta, normalizedDelta, 1f - smoothFactor);
        }
        else
        {
            _smoothedDelta = normalizedDelta;
        }

        // a free cursor, or one waiting for its click back in, doesn't turn the view
        float2 delta = DashboardToggle.IsDashboardVisible || withheld ? float2.Zero : _smoothedDelta;

        mouse.DirectDelta.UpdateValue(delta, deltaTime);

        float scrollDelta = _pendingScrollDelta;
        _pendingScrollDelta = 0f;
        mouse.ScrollWheelDelta.UpdateValue(scrollDelta, deltaTime);

        // wheel tilt or sideways trackpad swipe, right is positive
        float horizontalDelta = _pendingHorizontalScrollDelta;
        _pendingHorizontalScrollDelta = 0f;
        mouse.HorizontalScrollDelta.UpdateValue(horizontalDelta, deltaTime);
    }

    // fed from _Input, UpdateMouse drains it
    public void HandleInputEvent(InputEvent @event)
    {
        if (@event is InputEventMouse real && real.Device != InputEvent.DeviceIdEmulation)
            _mouseSeen = true;
        if (@event is InputEventMouseMotion mouseMotion)
        {
            _pendingMotion += mouseMotion.Relative;
            _pointerAt = mouseMotion.Position;
        }
        else if (@event is InputEventMouseButton mouseButton)
        {
            // presses only land over the window, so one makes up for an enter signal that never came. not the wheel,
            // that can go to the focused window wherever the cursor is
            if (mouseButton.Pressed && mouseButton.ButtonIndex is not (MouseButton.WheelUp or MouseButton.WheelDown
                    or MouseButton.WheelLeft or MouseButton.WheelRight))
                _pointerOff = false;
            if (mouseButton.ButtonIndex == MouseButton.Left)
            {
                if (mouseButton.Pressed && DashboardToggle.IsDashboardVisible
                    && (mouseButton.Position - _pointerAtFrameStart).Length() > TouchJumpPixels)
                    _deferPress = true;
                _pointerAt = mouseButton.Position;
            }
            else if (mouseButton.ButtonIndex == MouseButton.WheelUp)
            {
                _pendingScrollDelta += 1f;
            }
            else if (mouseButton.ButtonIndex == MouseButton.WheelDown)
            {
                _pendingScrollDelta -= 1f;
            }
            else if (mouseButton.ButtonIndex == MouseButton.WheelRight)
            {
                _pendingHorizontalScrollDelta += 1f;
            }
            else if (mouseButton.ButtonIndex == MouseButton.WheelLeft)
            {
                _pendingHorizontalScrollDelta -= 1f;
            }
        }
    }

    private void WatchWindow()
    {
        if (_windowWatched || global::Godot.Engine.GetMainLoop() is not SceneTree { Root: { } root })
            return;
        _windowWatched = true;
        root.MouseEntered += () => _pointerOff = false;
        root.MouseExited += () => _pointerOff = true;
    }

    private bool OverWindow(Vector2 screen)
    {
        if (_windowPlaceUnknown)
            return true;
        var at = DisplayServer.WindowGetPosition();
        var size = DisplayServer.WindowGetSize();
        return screen.X >= at.X && screen.Y >= at.Y && screen.X < at.X + size.X && screen.Y < at.Y + size.Y;
    }

    // any pad button down or stick pushed, last frame's reading since the pad driver runs after this one
    private static bool PadInUse()
    {
        var pad = Lumora.Core.Engine.Current?.InputInterface?.Gamepad;
        if (pad == null || !pad.IsConnected)
            return false;
        if (pad.LeftStick.Value.Length > 0.5f || pad.RightStick.Value.Length > 0.5f)
            return true;
        foreach (var id in Lumora.Core.Input.Actions.InputControlCatalog.ControlsFor(Lumora.Core.Input.Actions.InputDeviceKind.Gamepad))
        {
            if (pad.GetButton(id)?.Held == true)
                return true;
        }
        return false;
    }

    public void RegisterInputs(InputInterface inputInterface)
    {
        // mouse device is created by InputInterface
    }

    public void UpdateInputs(float deltaTime)
    {
        // InputInterface calls UpdateMouse() instead
    }
}
