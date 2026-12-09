// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Godot;
using Lumora.Core.Components;
using Lumora.Core.Input;
using Lumora.Core.Input.Actions;
using Lumora.Core.Math;
using Lumora.Source.Godot.Input.Drivers;
using Lumora.Source.Godot.UI;
using Lumora.Source.UI;

namespace Lumora.Source.Godot.Input;

// phone controls feed the shared action map so movement permissions, dash gates and tools match desktop/VR.
// a finger keeps its role until released or canceled
public partial class TouchControls : Control, IInputDriver
{
    [Flags]
    private enum ActionButton { None = 0, Use = 1, Grab = 2, Jump = 4, Crouch = 8, Run = 16, Tools = 32, Menu = 64, Camera = 128, Pointer = 256, Back = 512 }
    private enum FingerRole { Move, Look, Pointer, Scroll, Button }
    private readonly record struct Finger(FingerRole Role, ActionButton Button = ActionButton.None);
    private readonly record struct HitButton(ActionButton Action, Rect2 Rect);
    private readonly Dictionary<int, Finger> _fingers = new();
    private readonly List<HitButton> _buttons = new();
    private InputInterface? _input;
    private GodotMouseDriver? _mouse;
    private DesktopCameraController? _camera;
    private Font _font = null!;
    private bool _alive;
    private bool _focused = true;
    private bool _controllerActive;
    private ulong _padActivity;
    private bool _pointerMode;
    private bool _dashboard;
    private bool _oldQuitOnBack;
    private ActionButton _held;
    private ActionButton _pending;
    private ActionButton _toggles;
    private Vector2 _move;
    private Vector2 _stickCenter;
    private Vector2 _stickOffset;
    private float _unit = 1f;
    private float _stickRadius;
    private int _moveFinger = -1;
    private int _lookFinger = -1;
    private int _pointerFinger = -1;
    private object? _focusedWorld;
    private Vector2 _layoutSize;
    private int _pointerSettle;

    // a real mouse sends mouse events, a desktop mode one sends touches, so the event says what's in hand. the mouse
    // keeps the screen like on a computer until a finger lands, and presses the controls here as a finger no touch
    // index uses - xlinka
    private const int MouseFinger = -1;
    private bool _mouseActive;

    // tap clicks under the finger, drag looks. steps are aim the beam, press, release
    private const ulong TapMilliseconds = 250;
    private const float TapReach = 14f;
    private const int TapSteps = 6;
    private const int TapPressStep = 3;
    private int _tapStep;
    private ulong _lookStartedAt;
    private float _lookTravel;

    private readonly PhoneKeyboardLink _keyboard = new(new SystemKeyboard());
    private bool _pointerLifted;

    // an in-world field has nothing to lift it above the keyboard, so typed text shows on a strip over it
    private const float StripHeight = 44f;
    private const float StripPad = 12f;
    private const int StripFontSize = 18;
    private bool _stripShown;
    private float _stripBottom;
    private string _stripBefore = string.Empty;
    private string _stripAfter = string.Empty;
    private bool _stripIsHint;

    public static TouchControls? Instance { get; private set; }
    public bool ControllerActive => _controllerActive;
    public bool MouseActive => _alive && _focused && _mouseActive;
    public bool PointerActive => _alive && _focused && !_controllerActive && !_mouseActive && (_pointerMode || _tapStep > 0);
    public Vector2 PointerPosition { get; private set; }
    public int UpdateOrder => 100;

    public void Initialize(InputInterface input, GodotMouseDriver mouse, DesktopCameraController camera)
    {
        _input = input;
        _mouse = mouse;
        _camera = camera;
    }

    public void RegisterInputs(InputInterface inputInterface) => _input = inputInterface;

    public override void _Ready()
    {
        Instance = this;
        _alive = true;
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _font = GD.Load<Font>("res://Assets/Fonts/Lato/Lato-Semibold.ttf");
        _oldQuitOnBack = GetTree().QuitOnGoBack;
        GetTree().QuitOnGoBack = false;
        if (_mouse != null) _mouse.TouchEnabled = true;
        Resized += Reflow;
        Reflow();
    }

    public override void _ExitTree()
    {
        _alive = false;
        ResetTouches();
        _keyboard.Close();
        Drivers.GodotKeyboardDriver.TextSink = null;
        KeyboardLift.Share = 0f;
        if (_mouse != null)
        {
            _mouse.TouchEnabled = false;
            _mouse.AppFocused = true;
        }
        if (Instance == this) Instance = null;
        Resized -= Reflow;
        GetTree().QuitOnGoBack = _oldQuitOnBack;
    }

    public override void _Notification(int what)
    {
        if (what == NotificationApplicationFocusOut || what == NotificationApplicationPaused)
        {
            _focused = false;
            ResetTouches();
            if (_mouse != null) _mouse.AppFocused = false;
        }
        else if (what == NotificationApplicationFocusIn || what == NotificationApplicationResumed)
        {
            _focused = true;
            if (_mouse != null) _mouse.AppFocused = true;
        }
        else if (what == NotificationWMGoBackRequest && _alive)
        {
            ResetTouches();
            if (_keyboard.HasTarget) _pending |= ActionButton.Back;
            else if (_pointerMode && !_dashboard) _pending |= ActionButton.Tools;
            else _pending |= ActionButton.Menu;
        }
    }

    public override void _Process(double delta)
    {
        using var godotSideCost = global::Lumora.Godot.Hooks.GodotSideCost.Time("TouchControls");
        RefreshMode();
        var world = Lumora.Core.Engine.Current?.WorldManager?.FocusedWorld;
        if (!ReferenceEquals(world, _focusedWorld))
        {
            _focusedWorld = world;
            ResetTouches();
        }
        if (Size != _layoutSize) Reflow();
        UpdateKeyboard((float)delta);
    }

    // THE PHONE'S KEYBOARD
    // PhoneKeyboardLink picks the field, this drives the system keyboard. while a field is held every key goes to it,
    // none reach the game
    private void UpdateKeyboard(float delta)
    {
        _keyboard.Update(_pointerLifted || (_controllerActive && _input?.Actions?.Menu.Click.Pressed == true));
        _pointerLifted = false;
        Drivers.GodotKeyboardDriver.TextSink = _keyboard.HasTarget ? _takeKey ??= TakeKey : null;
        UpdateLift(delta);
    }

    private Action<InputEventKey>? _takeKey;

    private void UpdateLift(float delta)
    {
        int keyboard = _keyboard.HasTarget ? DisplayServer.VirtualKeyboardGetHeight() : 0;
        int window = DisplayServer.WindowGetSize().Y;
        float share = keyboard > 0 && window > 0 ? (float)keyboard / window : 0f;
        float target = 0f;
        bool strip = false;
        if (share > 0f)
        {
            if (_keyboard.TryFieldSpan(out float top, out float bottom))
                target = KeyboardLift.For(top, bottom, share);
            else
                strip = true;
        }
        KeyboardLift.Share = KeyboardLift.Ease(KeyboardLift.Share, target, delta);
        UpdateStrip(strip, share);
    }

    private void UpdateStrip(bool wanted, float keyboardShare)
    {
        float bottom = Size.Y * (1f - keyboardShare);
        string before = string.Empty;
        string after = string.Empty;
        bool hint = false;
        bool shown = wanted && _keyboard.TryStrip(out before, out after, out hint);
        if (shown == _stripShown && bottom == _stripBottom && hint == _stripIsHint && before == _stripBefore && after == _stripAfter)
            return;
        _stripShown = shown;
        _stripBottom = bottom;
        _stripIsHint = hint;
        _stripBefore = before;
        _stripAfter = after;
        QueueRedraw();
    }

    private sealed class SystemKeyboard : IPhoneKeyboard
    {
        public int HeightPixels => DisplayServer.VirtualKeyboardGetHeight();

        public void Show(string text, KeyboardFieldKind kind, int maxLength, int caret)
        {
            if (!DisplayServer.HasFeature(DisplayServer.Feature.VirtualKeyboard))
                return;
            var type = kind switch
            {
                KeyboardFieldKind.Password => DisplayServer.VirtualKeyboardType.Password,
                KeyboardFieldKind.Digits => DisplayServer.VirtualKeyboardType.Number,
                KeyboardFieldKind.Email => DisplayServer.VirtualKeyboardType.EmailAddress,
                KeyboardFieldKind.Multiline => DisplayServer.VirtualKeyboardType.Multiline,
                _ => DisplayServer.VirtualKeyboardType.Default,
            };
            // caret not a selection. give android a selection and it sends ONE Backspace for the next edit no matter
            // how much it replaced
            // and autocorrect comes out garbled, fucking android
            DisplayServer.VirtualKeyboardShow(text, null, type, maxLength, caret, -1);
        }

        public void Hide()
        {
            if (DisplayServer.HasFeature(DisplayServer.Feature.VirtualKeyboard))
                DisplayServer.VirtualKeyboardHide();
        }
    }

    private void TakeKey(InputEventKey key)
    {
        if (!key.Pressed)
            return;
        long unicode = (long)key.Unicode;
        if (key.Keycode == global::Godot.Key.Backspace) _keyboard.TakeKey(PhoneKey.Backspace);
        else if (key.Keycode == global::Godot.Key.Delete) _keyboard.TakeKey(PhoneKey.Delete);
        else if (key.Keycode is global::Godot.Key.Enter or global::Godot.Key.KpEnter || unicode == '\n')
            _keyboard.TakeKey(key.ShiftPressed ? PhoneKey.ShiftEnter : PhoneKey.Enter);
        else if (key.Keycode == global::Godot.Key.Left) _keyboard.TakeKey(PhoneKey.Left);
        else if (key.Keycode == global::Godot.Key.Right) _keyboard.TakeKey(PhoneKey.Right);
        else _keyboard.TakeCharacter(unicode);
    }

    private void RefreshController()
    {
        if (_input?.GetGamepadDriver() is not GodotGamepadDriver driver || driver.ConnectedPadCount == 0)
        {
            SetControllerActive(false);
            return;
        }
        if (driver.ActivityVersion != _padActivity)
        {
            _padActivity = driver.ActivityVersion;
            SetControllerActive(true);
        }
    }

    private void SetControllerActive(bool active)
    {
        if (_controllerActive == active)
            return;
        ResetTouches();
        _controllerActive = active;
    }

    private void RefreshMode()
    {
        RefreshController();
        bool enabled = _alive && _focused && _input?.IsVRActive != true;
        Visible = enabled;
        if (_mouse != null) _mouse.TouchEnabled = enabled && !_mouseActive;
        if (!enabled)
        {
            ResetTouches();
            return;
        }
        bool dashboard = _input?.IsDashboardOpen == true || DashboardToggle.IsDashboardVisible;
        var state = UserInputState.ForFocusedLocalUser;
        // a focused field keeps the screen in pointer mode, touches go to the panel being typed on, not the view
        bool pointer = dashboard || state?.DesktopInputSuppressed == true || state?.ViewHeld == true
            || _keyboard.HasTarget
            || (state?.MouseLookSuppressed == true && !state.ExternalCameraActive);
        if (pointer != _pointerMode || dashboard != _dashboard)
        {
            ResetTouches();
            _pointerMode = pointer;
            _dashboard = dashboard;
            PointerPosition = Size * 0.5f;
            Reflow();
        }
    }

    private void Reflow()
    {
        ResetTouches();
        _layoutSize = Size;
        // logical viewport units, density and render resolution must not shrink touch targets
        _unit = Mathf.Clamp(Mathf.Min(Size.X / 800f, Size.Y / 450f), 0.65f, 2.5f);
        Rect2 safe = new(Vector2.Zero, Size);
        if (OS.HasFeature("android"))
        {
            var area = DisplayServer.GetDisplaySafeArea();
            var window = DisplayServer.WindowGetSize();
            if (window.X > 0 && window.Y > 0 && area.Size.X > 0 && area.Size.Y > 0)
            {
                Vector2 ratio = Size / new Vector2(window.X, window.Y);
                safe = safe.Intersection(new Rect2((Vector2)area.Position * ratio, (Vector2)area.Size * ratio));
            }
        }
        float pad = 20f * _unit;
        _stickRadius = 64f * _unit;
        _stickCenter = new Vector2(safe.Position.X + pad + _stickRadius, safe.End.Y - pad - _stickRadius);
        _buttons.Clear();
        var buttonSize = new Vector2(72f, 48f) * _unit;
        _buttons.Add(new HitButton(ActionButton.Menu, new Rect2(safe.End.X - pad - buttonSize.X, safe.Position.Y + pad, buttonSize.X, buttonSize.Y)));
        if (!_pointerMode)
        {
            _buttons.Add(new HitButton(ActionButton.Camera, new Rect2(safe.End.X - pad - buttonSize.X * 2f - 8f * _unit, safe.Position.Y + pad, buttonSize.X, buttonSize.Y)));
            ActionButton[] actions = { ActionButton.Use, ActionButton.Grab, ActionButton.Jump, ActionButton.Crouch, ActionButton.Run, ActionButton.Tools };
            for (int i = 0; i < actions.Length; i++)
            {
                var at = new Vector2(safe.End.X - pad - buttonSize.X * (2 - i % 2) - (i % 2 == 0 ? 8f * _unit : 0f),
                    safe.End.Y - pad - buttonSize.Y * (3 - i / 2) - (2 - i / 2) * 8f * _unit);
                _buttons.Add(new HitButton(actions[i], new Rect2(at, buttonSize)));
            }
        }
        QueueRedraw();
    }

    public override void _Input(InputEvent @event)
    {
        if (!_alive || _input == null) return;
        if (@event is InputEventMouse mouse && mouse.Device != InputEvent.DeviceIdEmulation)
            SetMouseActive(true);
        else if (@event is InputEventScreenTouch { Pressed: true, Canceled: false })
            SetMouseActive(false);
        RefreshMode();
        if (!Visible) return;
        if (@event is InputEventMouseButton button)
        {
            MouseOnControls(button);
            return;
        }
        if (@event is InputEventScreenTouch touch)
        {
            if (touch.Pressed && !touch.Canceled)
                SetControllerActive(false);
            if (touch.Canceled)
            {
                if (_fingers.TryGetValue(touch.Index, out var canceled))
                {
                    _pending &= ~(canceled.Button | (canceled.Role == FingerRole.Pointer ? ActionButton.Pointer : ActionButton.None));
                    _toggles &= ~canceled.Button;
                }
                ReleaseFinger(touch.Index);
                _mouse?.ClearTouchInput();
            }
            else if (!touch.Pressed)
            {
                if (touch.Index == _lookFinger && _lookTravel <= TapReach * _unit
                    && global::Godot.Time.GetTicksMsec() - _lookStartedAt <= TapMilliseconds)
                    BeginTap(touch.Position);
                if (touch.Index == _pointerFinger)
                    _pointerLifted = true;
                ReleaseFinger(touch.Index);
            }
            else BeginFinger(touch.Index, touch.Position);
            GetViewport().SetInputAsHandled();
        }
        else if (@event is InputEventScreenDrag drag && _fingers.TryGetValue(drag.Index, out var finger))
        {
            switch (finger.Role)
            {
                case FingerRole.Move: MoveStick(drag.Position); break;
                case FingerRole.Look:
                    _lookTravel += drag.Relative.Length();
                    AddLook(drag.Relative);
                    break;
                case FingerRole.Pointer: PointerPosition = drag.Position; break;
                case FingerRole.Scroll:
                    Lumora.Core.Components.UI.UserspaceDashboard.LocalInstance?.FeedAxis(new float2(0f, drag.Relative.Y / (40f * _unit)));
                    break;
            }
            GetViewport().SetInputAsHandled();
        }
    }

    private void SetMouseActive(bool active)
    {
        if (_mouseActive == active)
            return;
        ResetTouches();
        _mouseActive = active;
        if (active)
            _mouse?.WaitForClick();
    }

    // a free arrow presses the controls here like a finger, a captured one belongs to the view
    private void MouseOnControls(InputEventMouseButton button)
    {
        if (button.ButtonIndex != MouseButton.Left)
            return;
        bool captured = global::Godot.Input.MouseMode == global::Godot.Input.MouseModeEnum.Captured;
        if (button.Pressed)
        {
            if (captured || !PressButton(MouseFinger, button.Position))
                return;
            _mouse?.TakeLeftPress();
            GetViewport().SetInputAsHandled();
            return;
        }
        if (_fingers.ContainsKey(MouseFinger))
        {
            ReleaseFinger(MouseFinger);
            GetViewport().SetInputAsHandled();
        }
        else if (!captured)
            _pointerLifted = true;
    }

    private bool PressButton(int id, Vector2 position)
    {
        foreach (var button in _buttons)
        {
            if (!button.Rect.HasPoint(position)) continue;
            _fingers[id] = new Finger(FingerRole.Button, button.Action);
            if (button.Action is ActionButton.Grab or ActionButton.Crouch or ActionButton.Run)
                _toggles ^= button.Action;
            else
            {
                _held |= button.Action;
                _pending |= button.Action;
            }
            QueueRedraw();
            return true;
        }
        return false;
    }

    private void BeginFinger(int id, Vector2 position)
    {
        ReleaseFinger(id);
        if (PressButton(id, position))
            return;
        if (_pointerMode)
        {
            if (_pointerFinger < 0)
            {
                _pointerFinger = id;
                PointerPosition = position;
                // finger moves and presses in the same frame but the hit comes from last frames ray so the press
                // waits for the ray to catch up
                // a quick tap still clicks
                _pointerSettle = 2;
                _held |= ActionButton.Pointer;
                _pending |= ActionButton.Pointer;
                _fingers[id] = new Finger(FingerRole.Pointer);
            }
            else
                _fingers[id] = new Finger(FingerRole.Scroll);
        }
        else if (_moveFinger < 0 && position.DistanceTo(_stickCenter) <= _stickRadius * 1.5f)
        {
            _moveFinger = id;
            _fingers[id] = new Finger(FingerRole.Move);
            MoveStick(position);
        }
        else if (_lookFinger < 0)
        {
            _lookFinger = id;
            _lookStartedAt = global::Godot.Time.GetTicksMsec();
            _lookTravel = 0f;
            _fingers[id] = new Finger(FingerRole.Look);
        }
    }

    private void ReleaseFinger(int id)
    {
        if (!_fingers.Remove(id, out var finger)) return;
        switch (finger.Role)
        {
            case FingerRole.Move: _moveFinger = -1; _move = _stickOffset = Vector2.Zero; break;
            case FingerRole.Look: _lookFinger = -1; break;
            case FingerRole.Pointer: _pointerFinger = -1; _held &= ~ActionButton.Pointer; break;
            case FingerRole.Button:
                bool another = false;
                foreach (var active in _fingers.Values) another |= active.Button == finger.Button;
                if (!another) _held &= ~finger.Button;
                break;
        }
        QueueRedraw();
    }

    private void BeginTap(Vector2 position)
    {
        PointerPosition = position;
        _tapStep = TapSteps;
        _input?.SetCursorFree(this, true);
    }

    private void MoveStick(Vector2 position)
    {
        _stickOffset = (position - _stickCenter).LimitLength(_stickRadius);
        _move = new Vector2(_stickOffset.X, -_stickOffset.Y) / _stickRadius;
        QueueRedraw();
    }

    private void AddLook(Vector2 relative)
    {
        // match the camera's 1080 reference height, independent of phone density/stretch
        var motion = relative * (1080f / Mathf.Max(Size.Y, 1f));
        _mouse?.AddTouchMotion(motion);
        _camera?.AddTouchMotion(motion);
    }

    public void ResetTouches()
    {
        _fingers.Clear();
        _moveFinger = _lookFinger = _pointerFinger = -1;
        _move = _stickOffset = Vector2.Zero;
        _held = _pending = _toggles = ActionButton.None;
        _pointerSettle = 0;
        if (_tapStep > 0)
        {
            _tapStep = 0;
            _input?.SetCursorFree(this, false);
        }
        _mouse?.ClearTouchInput();
        if (IsInsideTree()) QueueRedraw();
    }

    public void UpdateInputs(float deltaTime)
    {
        if (!_alive || !_focused || _input == null || _input.IsVRActive) return;
        RefreshController();
        var actions = _input.Actions;
        if (actions == null) return;
        var buttons = _held | _pending | _toggles;
        _pending = ActionButton.None;
        if (_pointerSettle > 0 && (buttons & ActionButton.Pointer) != 0)
        {
            _pointerSettle--;
            _pending |= ActionButton.Pointer;
            buttons &= ~ActionButton.Pointer;
        }
        bool tapPress = _tapStep == TapPressStep;
        if (_tapStep > 0 && --_tapStep == 0)
            _input.SetCursorFree(this, false);
        bool Has(ActionButton button) => (buttons & button) != 0;
        static void Press(DigitalAction action, bool held) { if (held) action.ExternalInput = true; }
        if (!_pointerMode && !_controllerActive)
        {
            actions.Locomotion.Move.ExternalInput = (actions.Locomotion.Move.ExternalInput ?? float2.Zero) + new float2(_move.X, _move.Y);
            actions.Camera.FlyMove.ExternalInput = new float2(_move.X, _move.Y);
            Press(actions.Locomotion.Jump, Has(ActionButton.Jump));
            Press(actions.Locomotion.Crouch, Has(ActionButton.Crouch));
            Press(actions.Locomotion.Sprint, Has(ActionButton.Run));
            actions.Locomotion.Fly.ExternalInput = (Has(ActionButton.Jump) ? 1f : 0f) - (Has(ActionButton.Crouch) ? 1f : 0f);
            Press(actions.Right.Grab, Has(ActionButton.Grab));
            Press(actions.Camera.ThirdPerson, Has(ActionButton.Camera));
        }
        Press(actions.Right.Primary, Has(ActionButton.Use) || Has(ActionButton.Pointer) || tapPress);
        Press(actions.Right.ContextMenu, Has(ActionButton.Tools));
        Press(actions.Menu.ToggleDashboard, Has(ActionButton.Menu));
        Press(actions.Menu.Back, Has(ActionButton.Back));
        _mouse?.SetTouchPointer(PointerPosition, (_pointerMode && Has(ActionButton.Pointer)) || tapPress);
    }

    private void DrawStrip(Color ink, Color accent)
    {
        float height = StripHeight * _unit;
        float pad = StripPad * _unit;
        int fontSize = Mathf.RoundToInt(StripFontSize * _unit);
        DrawRect(new Rect2(0f, _stripBottom - height, Size.X, height), new Color(0.075f, 0.071f, 0.11f, 0.96f));
        // keep the typing end visible when the text is wider than the screen
        string before = _stripBefore;
        float room = Size.X - pad * 2f;
        while (before.Length > 0 && _font.GetStringSize(before, fontSize: fontSize).X > room)
            before = before.Substring(char.IsSurrogatePair(before, 0) ? 2 : 1);
        float baseline = _stripBottom - height * 0.5f + _font.GetAscent(fontSize) * 0.35f;
        float x = pad;
        if (before.Length > 0)
        {
            DrawString(_font, new Vector2(x, baseline), before, fontSize: fontSize, modulate: ink);
            x += _font.GetStringSize(before, fontSize: fontSize).X;
        }
        if (!_stripIsHint)
            DrawLine(new Vector2(x, _stripBottom - height * 0.8f), new Vector2(x, _stripBottom - height * 0.2f), accent, Mathf.Max(1f, 1.5f * _unit));
        if (_stripAfter.Length > 0)
            DrawString(_font, new Vector2(x, baseline), _stripAfter, fontSize: fontSize, modulate: _stripIsHint ? new Color(ink, 0.45f) : ink);
    }

    public override void _Draw()
    {
        if (_font == null) return;
        var accent = LoadingScreen.ThemeColor(Lumora.Core.Components.UI.DashTheme.Accent);
        var ink = new Color(1f, 1f, 1f, 0.82f);
        var fill = new Color(0.075f, 0.071f, 0.11f, 0.48f);
        if (_stripShown)
            DrawStrip(ink, accent);
        if (!_pointerMode)
        {
            if (!_controllerActive)
            {
                DrawCircle(_stickCenter, _stickRadius, fill);
                DrawArc(_stickCenter, _stickRadius, 0f, Mathf.Tau, 64, new Color(ink, 0.3f), 1.5f * _unit, true);
                DrawCircle(_stickCenter + _stickOffset * 0.65f, 23f * _unit, new Color(accent, 0.6f));
            }
            DrawCircle(Size * 0.5f, 2f * _unit, ink);
        }
        if (_controllerActive)
            return;
        int fontSize = Mathf.RoundToInt(14f * _unit);
        foreach (var button in _buttons)
        {
            bool pressed = ((_held | _toggles) & button.Action) != 0;
            DrawRect(button.Rect, pressed ? new Color(accent, 0.65f) : fill);
            DrawRect(button.Rect, new Color(ink, pressed ? 0.7f : 0.22f), false, _unit);
            string label = button.Action == ActionButton.Menu ? (_dashboard ? "Close" : "Menu") : button.Action.ToString();
            var textSize = _font.GetStringSize(label, fontSize: fontSize);
            DrawString(_font, button.Rect.GetCenter() + new Vector2(-textSize.X * 0.5f, _font.GetAscent(fontSize) * 0.35f), label, fontSize: fontSize, modulate: ink);
        }
    }
}
