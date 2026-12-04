// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Core.Input.Actions;

// runs before input receivers, so an action read in an update sees this frame's hardware -xlinka
public sealed class InputBindingMap
{
    // bump when shipped defaults change enough that stored overrides go stale
    public const int MapVersion = 6;

    // interaction sits ABOVE the menu, the dash uses the same laser as the world so blocking interaction makes the
    // menu unclickable
    private const int PriorityLocomotion = 0;
    private const int PriorityTools = 50;
    private const int PriorityMenu = 100;
    private const int PriorityVoice = 120;
    private const int PriorityEditing = 130;
    private const int PriorityCamera = 140;
    private const int PriorityInteraction = 150;

    private readonly List<InputActionSet> _sets = new();
    private readonly Dictionary<string, InputAction> _actionsByPath = new(StringComparer.Ordinal);

    // every lower set reads a held control as untouched. hold lapses the pass after its taken, re-take every frame -xlinka
    private readonly Dictionary<ControlRef, (int Priority, long Pass)> _holds = new();
    private long _pass;
    private int _tankHandsBusy;
    private bool _tankReady;
    public Chirality TankControlHand { get; private set; }
    private readonly InputBinding _tankMoveLeft = new(ControlRef.VR(Chirality.Left, InputControlCatalog.VRStick), BindingAxis.Y, BindingAxis.Y);
    private readonly InputBinding _tankMoveRight = new(ControlRef.VR(Chirality.Right, InputControlCatalog.VRStick), BindingAxis.Y, BindingAxis.Y);
    private readonly InputBinding _tankTurnLeft = new(ControlRef.VR(Chirality.Left, InputControlCatalog.VRStick), BindingAxis.X);
    private readonly InputBinding _tankTurnRight = new(ControlRef.VR(Chirality.Right, InputControlCatalog.VRStick), BindingAxis.X);

    internal void RequestFreeHandTankControls(Chirality busyHand)
    {
        if (busyHand == Chirality.Left) _tankHandsBusy |= 1;
        if (busyHand == Chirality.Right) _tankHandsBusy |= 2;
    }

    // both hands holding with their laser or using a tool, neither stick walks, turns or flies with the setting on
    public bool BusyHandsStill { get; private set; }

    private void UpdateTankControls()
    {
        BusyHandsStill = EngineSettings.StillWithBothHandsBusy && _tankHandsBusy == 3;
        var hand = EngineSettings.FreeHandTankControls ? _tankHandsBusy switch
        {
            1 when _vrRight.IsAvailable => Chirality.Right,
            2 when _vrLeft.IsAvailable => Chirality.Left,
            _ => Chirality.None,
        } : Chirality.None;
        if (hand != TankControlHand)
            _tankReady = false;
        TankControlHand = hand;
        if (hand != Chirality.None && !_tankReady)
        {
            var control = ControlRef.VR(hand, InputControlCatalog.VRStick);
            _tankReady = Resolve(control)!.ReadAnalog2D(control).Length < 0.2f;
        }
    }

    // controls held by a made chord this pass, modifiers and its own control down
    private readonly HashSet<ControlRef> _chordControls = new();

    // what asserting blocking sets take this pass, by the highest taker's priority. rebuilt every pass, gone the pass
    // the owner stops asserting
    private readonly Dictionary<ControlRef, int> _takenControls = new();
    private readonly Dictionary<InputDeviceKind, int> _takenDevices = new();

    // a press a set above took while it was down. digital actions below read it released until it comes up, or the
    // B that shut the dash crouches and the Escape lets the mouse go a pass later. analog ones dont wait, W still
    // walks the moment the dash closes -xlinka
    private readonly Dictionary<ControlRef, int> _waitForUp = new();
    private readonly List<ControlRef> _upAgain = new();

    // an action whose feature is on owns its controls outright, every other action in every set reads them untouched
    // and chords on them too, so the zoomed view's wheel never also scales you or scrolls a panel - xlinka
    private readonly HashSet<InputAction> _claimers = new();
    private readonly Dictionary<ControlRef, InputAction> _claimed = new();

    // tools and carrying hands reserve controls before locomotion evaluates - xlinka
    // world updates can run slower than input, so a live grab can't rely on last update's one-pass hold
    internal event Action? BeforeEvaluate;

    private readonly KeyboardSource _keyboard;
    private readonly MouseSource _mouse;
    private readonly GamepadSource _gamepad;
    private readonly VRControllerSource _vrLeft;
    private readonly VRControllerSource _vrRight;

    public LocomotionActions Locomotion { get; }
    public InteractionActions Left { get; }
    public InteractionActions Right { get; }
    public MenuActions Menu { get; }
    public CameraActions Camera { get; }
    public EditingActions Editing { get; }
    public VoiceActions Voice { get; }
    public ToolActions Tools { get; }

    public IReadOnlyList<InputActionSet> Sets => _sets;

    // true while a focused text field eats keystrokes
    public bool TextFocusHeld
    {
        get => _keyboard.TextFocusHeld;
        set => _keyboard.TextFocusHeld = value;
    }

    // for the controls screen readout
    public ControlRef LastActivatedControl { get; private set; }
    public InputBinding? LastActivatedBinding { get; private set; }

    // Deck, Steam makes the right trackpad a mouse and its keyboard key presses ffs, a mouse button never counts
    // neither does a key that doesnt type, back grip sending F5, or anything typed with Steam's keyboard up -xlinka
    public InputDeviceKind HintDevice { get; private set; } = SteamDeckPlatform.IsSteamDeck ? InputDeviceKind.Gamepad : InputDeviceKind.Keyboard;

    public bool SteamKeyboardShown { get; set; }

    // false headless or before init
    public bool HasEvaluated { get; private set; }

    public InputBindingMap(InputInterface input)
    {
        _keyboard = new KeyboardSource(input);
        _mouse = new MouseSource(input);
        _gamepad = new GamepadSource(input);
        _vrLeft = new VRControllerSource(input, Chirality.Left);
        _vrRight = new VRControllerSource(input, Chirality.Right);

        Locomotion = new LocomotionActions(CreateSet("Locomotion", "Locomotion", PriorityLocomotion, Chirality.None, blocksLower: false));
        // the open dash types its search off the keyboard and scrolls off the wheel, so both are its while it's up
        // the headset sticks and any pad control it has no use for still walk and turn -xlinka
        Menu = new MenuActions(CreateSet("Menu", "Menu", PriorityMenu, Chirality.None, blocksLower: true,
            InputDeviceKind.Keyboard, InputDeviceKind.Mouse));
        // voice shortcuts stay live over the dash, focused fields take the keyboard through TextFocusHeld - xlinka
        Voice = new VoiceActions(CreateSet("Voice", "Voice", PriorityVoice, Chirality.None, blocksLower: false));
        Editing = new EditingActions(CreateSet("Editing", "Editing", PriorityEditing, Chirality.None, blocksLower: false));
        // under the menu, the open dash keeps the number row for itself
        Tools = new ToolActions(CreateSet("Tools", "Tools", PriorityTools, Chirality.None, blocksLower: false));
        Camera = new CameraActions(CreateSet("Camera", "Camera", PriorityCamera, Chirality.None, blocksLower: false));
        Left = new InteractionActions(CreateSet("Interaction.Left", "Left Hand", PriorityInteraction, Chirality.Left, blocksLower: false));
        Right = new InteractionActions(CreateSet("Interaction.Right", "Right Hand", PriorityInteraction, Chirality.Right, blocksLower: false));

        IndexActions();
        InputBindingDefaults.Apply(this);
    }

    private InputActionSet CreateSet(string name, string label, int priority, Chirality side, bool blocksLower,
        params InputDeviceKind[] takesDevices)
    {
        var set = new InputActionSet(name, label, priority, side, blocksLower, takesDevices);
        _sets.Add(set);
        return set;
    }

    private void IndexActions()
    {
        _actionsByPath.Clear();
        foreach (var set in _sets)
        {
            foreach (var action in set.Actions)
                _actionsByPath[action.Path] = action;
        }
    }

    // right is the fallback, desktop input lands there
    public InteractionActions Interaction(Chirality side) => side == Chirality.Left ? Left : Right;

    public InputAction? Find(string path)
        => path != null && _actionsByPath.TryGetValue(path, out var action) ? action : null;

    public IEnumerable<InputAction> AllActions()
    {
        foreach (var set in _sets)
        {
            foreach (var action in set.Actions)
                yield return action;
        }
    }

    private readonly DigitalAction _heldProbe = new("HeldProbe", "Held Probe");

    // carries can outlive a modal input gate. samples the bound controls without stepping the real action or letting
    // a new press through -xlinka
    internal bool ReadHeldIgnoringGates(DigitalAction action)
    {
        _heldProbe.PressPoint = action.PressPoint;
        _heldProbe.Begin();
        foreach (var binding in action.Bindings)
        {
            if (ModifiersHeld(binding) && Resolve(binding.Control) is { IsAvailable: true } source)
                _heldProbe.Accumulate(binding, source);
        }
        _heldProbe.Finish(0f);
        return _heldProbe.Held;
    }

    // null when the hardware isn't there
    public IInputSource? Resolve(in ControlRef control) => control.Device switch
    {
        InputDeviceKind.Keyboard => _keyboard,
        InputDeviceKind.Mouse => _mouse,
        InputDeviceKind.Gamepad => _gamepad,
        InputDeviceKind.VRController => control.Side == Chirality.Left ? _vrLeft : _vrRight,
        _ => null
    };

    public bool IsDeviceAvailable(InputDeviceKind device) => device switch
    {
        InputDeviceKind.Keyboard => _keyboard.IsAvailable,
        InputDeviceKind.Mouse => _mouse.IsAvailable,
        InputDeviceKind.Gamepad => _gamepad.IsAvailable,
        InputDeviceKind.VRController => _vrLeft.IsAvailable || _vrRight.IsAvailable,
        _ => false
    };

    // GATING

    // InputInterface calls this right before evaluation with the current suppression state
    public void SetGate(InputActionSet set, bool open)
    {
        if (set != null)
            set.GateOpen = open;
    }

    // EVALUATION

    // gated-off sets get released, not skipped, or a button held when the gate closed stays stuck down
    public void Evaluate(float deltaTime)
    {
        HasEvaluated = true;
        _pass++;
        _vrLeft.Step();
        _vrRight.Step();
        _tankHandsBusy = 0;
        BeforeEvaluate?.Invoke();
        UpdateTankControls();

        // chord owns its control while made, in every set, a plain binding reads it as untouched for the pass
        // indexed not foreach, read-only list interfaces, an enumerator per action boxes every frame
        _chordControls.Clear();
        foreach (var set in _sets)
        {
            if (!set.IsLive)
                continue;
            var setActions = set.Actions;
            for (int a = 0; a < setActions.Count; a++)
            {
                var actionBindings = setActions[a].Bindings;
                for (int b = 0; b < actionBindings.Count; b++)
                {
                    var binding = actionBindings[b];
                    if (binding.Modifiers.Count > 0 && ModifiersHeld(binding)
                        && Resolve(binding.Control) is { IsAvailable: true } source
                        && (source.ReadDigital(binding.Control) || source.ReadAnalog(binding.Control) != 0f))
                        _chordControls.Add(binding.Control);
                }
            }
        }

        CollectTakes();

        bool capturing = UpdateCapture(deltaTime);
        HoldMenuButtonsWhileTyping();

        foreach (var set in _sets)
        {
            bool live = set.IsLive && !capturing;
            var actions = set.Actions;
            for (int i = 0; i < actions.Count; i++)
            {
                var action = actions[i];
                if (!live || !action.Enabled)
                {
                    action.Release(deltaTime);
                    continue;
                }
                EvaluateAction(action, deltaTime);
            }
            if (ReferenceEquals(set, Menu.Set))
                RelayDashClick();
        }

        TrackLastActivated();
    }

    // while the dash is open, pad A shares desktop primary press rules instead of jump.
    // evaluate the menu set before hands so the press arrives in this pass - xlinka
    private void RelayDashClick()
    {
        if (Menu.Set.Asserting && Menu.Set.IsLive && Menu.Click.Held)
            Right.Primary.ExternalInput = true;
    }

    // a screen text field holds the pads click and back, reopen Steam's keyboard, close the field, so sets below dont
    // jump or crouch on it
    // held past the field closing till the buttons come up, or the B that closed it crouches
    private bool _typingHold;

    private void HoldMenuButtonsWhileTyping()
    {
        if (TextFocusHeld)
            _typingHold = true;
        else if (_typingHold && !AnyPadControlHeld(Menu.Click) && !AnyPadControlHeld(Menu.Back))
            _typingHold = false;
        if (!_typingHold)
            return;
        HoldPadControls(Menu.Click);
        HoldPadControls(Menu.Back);
    }

    private bool AnyPadControlHeld(InputAction action)
    {
        foreach (var binding in action.Bindings)
        {
            if (binding.Control.Device == InputDeviceKind.Gamepad && _gamepad.ReadDigital(binding.Control))
                return true;
        }
        return false;
    }

    private void HoldPadControls(InputAction action)
    {
        foreach (var binding in action.Bindings)
        {
            if (binding.Control.Device == InputDeviceKind.Gamepad)
                HoldControl(action.Set, binding.Control);
        }
    }

    private void EvaluateAction(InputAction action, float deltaTime)
    {
        action.Begin();
        bool tank = (TankControlHand != Chirality.None || BusyHandsStill)
            && (action == Locomotion.Move || action == Locomotion.Turn || action == Locomotion.Fly);
        var bindings = action.Bindings;
        for (int i = 0; i < bindings.Count; i++)
        {
            var binding = bindings[i];
            if (tank && binding.Control.Device == InputDeviceKind.VRController)
                continue;
            AccumulateBinding(action, binding);
        }
        if (tank && _tankReady && TankControlHand != Chirality.None)
        {
            bool left = TankControlHand == Chirality.Left;
            if (action == Locomotion.Move)
                AccumulateBinding(action, left ? _tankMoveLeft : _tankMoveRight);
            else if (action == Locomotion.Turn)
                AccumulateBinding(action, left ? _tankTurnLeft : _tankTurnRight);
        }
        action.Finish(deltaTime);
    }

    private void AccumulateBinding(InputAction action, InputBinding binding)
    {
        var source = Resolve(binding.Control);
        if (source == null || !source.IsAvailable || !ModifiersHeld(binding))
            return;
        bool claimed = false;
        if (_claimed.Count > 0 && _claimed.TryGetValue(binding.Control, out var claimer))
        {
            if (!ReferenceEquals(claimer, action))
                return;
            claimed = true;
        }
        if (!claimed && binding.Modifiers.Count == 0 && _chordControls.Count > 0 && _chordControls.Contains(binding.Control))
            return;
        bool digital = action.Kind == InputActionKind.Digital;
        int priority = action.Set.Priority;
        if (TakenAbove(binding.Control, priority, out int taker))
        {
            if (digital && IsDown(binding.Control))
                Take(_waitForUp, PhysicalControl(binding.Control), taker);
            return;
        }
        if (HeldAbove(binding.Control, priority))
            return;
        if (digital && _waitForUp.Count > 0 && _waitForUp.TryGetValue(PhysicalControl(binding.Control), out int waiter) && waiter > priority)
            return;
        action.Accumulate(binding, source);
    }

    // TAKES

    // an asserting blocking set takes its own bound controls and its devices from every set below it, the rest of
    // the hardware still reaches them
    private void CollectTakes()
    {
        _takenControls.Clear();
        _takenDevices.Clear();
        _claimed.Clear();
        foreach (var claimer in _claimers)
        {
            if (!claimer.Enabled || claimer.Set is not { IsLive: true })
                continue;
            var claimerBindings = claimer.Bindings;
            for (int b = 0; b < claimerBindings.Count; b++)
                _claimed[claimerBindings[b].Control] = claimer;
        }
        foreach (var set in _sets)
        {
            if (!set.BlocksLower || !set.IsLive || !set.Asserting)
                continue;
            var devices = set.TakesDevices;
            for (int d = 0; d < devices.Count; d++)
                Take(_takenDevices, devices[d], set.Priority);
            var actions = set.Actions;
            for (int a = 0; a < actions.Count; a++)
            {
                if (!actions[a].Enabled)
                    continue;
                var bindings = actions[a].Bindings;
                for (int b = 0; b < bindings.Count; b++)
                    Take(_takenControls, bindings[b].Control, set.Priority);
            }
        }

        if (_waitForUp.Count == 0)
            return;
        _upAgain.Clear();
        foreach (var pair in _waitForUp)
        {
            if (!IsDown(pair.Key))
                _upAgain.Add(pair.Key);
        }
        for (int i = 0; i < _upAgain.Count; i++)
            _waitForUp.Remove(_upAgain[i]);
    }

    private static void Take<T>(Dictionary<T, int> taken, T key, int priority) where T : notnull
    {
        if (!taken.TryGetValue(key, out int had) || had < priority)
            taken[key] = priority;
    }

    private bool TakenAbove(in ControlRef control, int priority, out int taker)
    {
        taker = int.MinValue;
        if (_takenDevices.Count > 0 && _takenDevices.TryGetValue(control.Device, out int device))
            taker = device;
        if (_takenControls.Count > 0 && _takenControls.TryGetValue(control, out int own) && own > taker)
            taker = own;
        return taker > priority;
    }

    // keys and buttons only, a stick at rest still wobbles off zero and would never count as let go
    private bool IsDown(in ControlRef control)
    {
        if (InputControlCatalog.IsVectorControl(control) || Resolve(control) is not { IsAvailable: true } source)
            return false;
        return source.ReadDigital(control) || source.ReadAnalog(control) >= 0.5f;
    }

    // for a press taken outside the map after the pass read it
    // every action on the control reads released until it comes up, chords using it too so a held modifier can't leak the press
    public void Swallow(in ControlRef control, float deltaTime)
    {
        foreach (var set in _sets)
        {
            var actions = set.Actions;
            for (int a = 0; a < actions.Count; a++)
            {
                var bindings = actions[a].Bindings;
                for (int b = 0; b < bindings.Count; b++)
                {
                    if (bindings[b].Control == control)
                    {
                        actions[a].Release(deltaTime);
                        break;
                    }
                }
            }
        }
    }

    // see _claimers, the owner sets it while its feature is on and clears it after - xlinka
    public void Claim(InputAction action, bool on)
    {
        if (action == null)
            return;
        if (on)
            _claimers.Add(action);
        else
            _claimers.Remove(action);
    }

    public void HoldControl(InputActionSet owner, in ControlRef control)
    {
        if (owner == null)
            return;
        var physical = PhysicalControl(control);
        _holds[physical] = (owner.Priority, _pass);
        // dropping a tool with its button down must not turn that same press into a jump - xlinka
        if (IsDown(physical))
            Take(_waitForUp, physical, owner.Priority);
    }

    internal void HoldActionControls(InputAction action, InputDeviceKind device)
    {
        if (!action.Enabled || !action.Set.IsLive)
            return;
        foreach (var binding in action.Bindings)
        {
            if (binding.Control.Device == device && ModifiersHeld(binding))
                HoldControl(action.Set, binding.Control);
        }
    }

    private ControlRef PhysicalControl(in ControlRef control)
        => Resolve(control) is VRControllerSource vr ? vr.PhysicalControl(control) : control;

    private bool HeldAbove(in ControlRef control, int priority)
    {
        var physical = PhysicalControl(control);
        if (_holds.Count == 0 || !_holds.TryGetValue(physical, out var hold))
            return false;
        if (hold.Pass < _pass - 1)
        {
            _holds.Remove(physical);
            return false;
        }
        return hold.Priority > priority;
    }

    private bool ModifiersHeld(InputBinding binding)
    {
        var modifiers = binding.Modifiers;
        bool ctrl = false, alt = false;
        for (int i = 0; i < modifiers.Count; i++)
        {
            ctrl |= modifiers[i] == ControlRef.Key(Key.LeftControl) || modifiers[i] == ControlRef.Key(Key.RightControl);
            alt |= modifiers[i] == ControlRef.Key(Key.LeftAlt) || modifiers[i] == ControlRef.Key(Key.RightAlt);
            var source = Resolve(modifiers[i]);
            if (source == null || !source.IsAvailable || !source.ReadDigital(modifiers[i]))
                return false;
        }
        // AltGr is Ctrl+Alt on some Windows and Linux layouts and types characters ffs, no Ctrl-only shortcuts
        // explicit Ctrl+Alt chords still work
        if (ctrl && !alt && (_keyboard.ReadDigital(ControlRef.Key(Key.LeftAlt)) || _keyboard.ReadDigital(ControlRef.Key(Key.RightAlt))))
            return false;
        return true;
    }

    private void TrackLastActivated()
    {
        if (_mouse.TryCaptureControl(out var control) || _gamepad.TryCaptureControl(out control)
            || _vrRight.TryCaptureControl(out control) || _vrLeft.TryCaptureControl(out control)
            || _keyboard.TryCaptureControl(out control))
        {
            LastActivatedBinding = _keyboard.CaptureChord(control);
            LastActivatedControl = LastActivatedBinding.Control;
            NoteHintDevice(control);
        }
    }

    private void NoteHintDevice(in ControlRef control)
    {
        switch (control.Device)
        {
            case InputDeviceKind.Gamepad:
            case InputDeviceKind.VRController:
                HintDevice = control.Device;
                break;
            case InputDeviceKind.Mouse:
                if (!SteamDeckPlatform.IsSteamDeck)
                    HintDevice = InputDeviceKind.Keyboard;
                break;
            case InputDeviceKind.Keyboard:
                if (SteamKeyboardShown)
                    break;
                if (SteamDeckPlatform.IsSteamDeck && !TypesText(control))
                    break;
                HintDevice = InputDeviceKind.Keyboard;
                break;
        }
    }

    private static bool TypesText(in ControlRef control)
    {
        if (!InputControlCatalog.TryParseKey(control.Control, out var key))
            return false;
        return key is >= Key.A and <= Key.Z or >= Key.Alpha0 and <= Key.Alpha9 or Key.Space or Key.Return;
    }

    public enum CaptureState
    {
        Idle,
        Listening,
        Captured,
        Cancelled
    }

    public CaptureState CaptureStatus { get; private set; } = CaptureState.Idle;
    public InputAction? CaptureTarget { get; private set; }

    public IReadOnlyList<InputDeviceKind> CaptureDevices { get; private set; } = Array.Empty<InputDeviceKind>();

    // same-set actions already on the captured control
    public IReadOnlyList<InputAction> CaptureConflicts { get; private set; } = Array.Empty<InputAction>();

    // fires when a capture finishes, the screen repaints and saves
    public event Action<InputAction?>? BindingsChanged;

    private const float CaptureTimeout = 8f;
    private float _captureAge;
    private bool _addCapturedBindings;
    private InputBinding? _captureChord;
    private InputBinding? _captureRelease;
    private readonly List<InputBinding> _captureBindings = new();
    private readonly HashSet<ControlRef> _captureHeldControls = new();

    public string CapturePrompt
    {
        get
        {
            if (_captureChord != null)
                return "Release " + _captureChord.Describe();
            if (CaptureTarget == null)
                return string.Empty;
            bool keyboard = false;
            foreach (var device in CaptureDevices)
                keyboard |= device == InputDeviceKind.Keyboard;
            if (!keyboard)
                return _captureHeldControls.Count > 0 ? "Release, then press a control" : "Press a control";
            if (CaptureTarget.Kind == InputActionKind.Analog2D)
            {
                string direction = _captureBindings.Count switch
                {
                    0 => CaptureTarget == Locomotion.Move || CaptureTarget == Camera.FlyMove ? "Forward" : "Up",
                    1 => CaptureTarget == Locomotion.Move || CaptureTarget == Camera.FlyMove ? "Backward" : "Down",
                    2 => "Left",
                    _ => "Right"
                };
                return $"Press {direction} ({_captureBindings.Count + 1}/4)";
            }
            if (CaptureTarget.Kind == InputActionKind.Analog)
            {
                bool positive = _captureBindings.Count == 0;
                string direction = CaptureTarget == Locomotion.Turn ? (positive ? "Right" : "Left")
                    : CaptureTarget == Locomotion.Fly || CaptureTarget == Camera.FlyVertical ? (positive ? "Up" : "Down")
                    : positive ? "Positive" : "Negative";
                return $"Press {direction} ({_captureBindings.Count + 1}/2)";
            }
            return "Press and release a key or chord";
        }
    }

    private void ResetCaptureInput()
    {
        _addCapturedBindings = false;
        _captureChord = null;
        _captureRelease = null;
        _captureBindings.Clear();
        _captureHeldControls.Clear();
    }

    // every set is gated off while listening so the key pressed to rebind doesn't fire its current binding
    public void BeginCapture(InputAction action, params InputDeviceKind[] devices)
        => BeginCapture(action, false, devices);

    public void BeginCapture(InputAction action, bool addBinding, params InputDeviceKind[] devices)
    {
        if (action == null || !action.Rebindable || devices == null || devices.Length == 0)
            return;
        CaptureTarget = action;
        CaptureDevices = devices;
        CaptureStatus = CaptureState.Listening;
        CaptureConflicts = Array.Empty<InputAction>();
        _captureAge = 0f;
        ResetCaptureInput();
        _addCapturedBindings = addBinding;
        // held controls get seeded before listening so the trigger that opened the row has to come up before it can bind
        foreach (var device in CaptureDevices)
        {
            if (device is InputDeviceKind.VRController or InputDeviceKind.Gamepad)
                TryCaptureFrom(device, out _);
        }
    }

    // the controls picker can bind a controller even with its hardware unplugged
    public bool BindControllerControl(InputAction action, ControlRef control)
        => BindControllerControl(action, control, false);

    public bool BindControllerControl(InputAction action, ControlRef control, bool addBinding)
    {
        if (action == null || !action.Rebindable
            || control.Device is not (InputDeviceKind.VRController or InputDeviceKind.Gamepad)
            || (control.Device == InputDeviceKind.VRController && control.Side is not (Chirality.Left or Chirality.Right))
            || (control.Device == InputDeviceKind.Gamepad && control.Side != Chirality.None))
            return false;
        bool known = false;
        foreach (var id in InputControlCatalog.ControlsFor(control.Device))
            known |= string.Equals(id, control.Control, StringComparison.Ordinal);
        if (!known)
            return false;

        BeginCapture(action, addBinding, control.Device);
        AcceptCapture(new InputBinding(control));
        return true;
    }

    public void CancelCapture()
    {
        ResetCaptureInput();
        CaptureTarget = null;
        CaptureDevices = Array.Empty<InputDeviceKind>();
        CaptureStatus = CaptureState.Cancelled;
    }

    public void ClearCapture()
    {
        ResetCaptureInput();
        CaptureTarget = null;
        CaptureDevices = Array.Empty<InputDeviceKind>();
        CaptureStatus = CaptureState.Idle;
        CaptureConflicts = Array.Empty<InputAction>();
    }

    private bool UpdateCapture(float deltaTime)
    {
        if (CaptureStatus != CaptureState.Listening || CaptureTarget == null)
            return false;

        _captureAge += deltaTime;
        if (_captureAge > CaptureTimeout)
        {
            CancelCapture();
            return true;
        }

        // Escape leaves the binding alone, every device family, never bindable. raw read so a text gate cant swallow it
        if (_keyboard.CaptureEscape())
        {
            CancelCapture();
            return true;
        }

        if (_captureRelease != null)
        {
            if (_keyboard.ChordKeysStillHeld(_captureRelease))
                return true;
            _captureRelease = null;
        }
        if (_captureChord != null && !_keyboard.ChordIsHeld(_captureChord))
        {
            var chord = _captureChord;
            _captureChord = null;
            AcceptCapture(chord);
            return true;
        }

        foreach (var device in CaptureDevices)
        {
            if (TryCaptureFrom(device, out var control))
            {
                var chord = _keyboard.CaptureChord(control);
                if (control.Device == InputDeviceKind.Keyboard)
                {
                    // press starts a chord, release commits it. leaves time for modifiers and extra keys, a lone
                    // modifier still binds
                    _captureChord = chord;
                    _captureAge = 0f;
                }
                else
                {
                    _captureChord = null;
                    AcceptCapture(chord);
                }
                break;
            }
        }
        return true;
    }

    private void AcceptCapture(InputBinding chord)
    {
        var action = CaptureTarget!;
        int steps = chord.Control.Device == InputDeviceKind.Keyboard
            ? action.Kind == InputActionKind.Analog2D ? 4 : action.Kind == InputActionKind.Analog ? 2 : 1
            : 1;
        if (steps == 1)
            _captureBindings.Clear();
        int step = _captureBindings.Count;
        var target = steps == 4 ? (step < 2 ? BindingAxis.Y : BindingAxis.X) : DefaultTargetFor(action, chord.Control);
        float scale = steps > 1 && (step == 1 || step == 2) ? -1f : 1f;
        _captureBindings.Add(new InputBinding(chord.Control, BindingAxis.Auto, target, scale, chord.Modifiers));
        _captureAge = 0f;
        if (_captureBindings.Count < steps)
        {
            _captureRelease = chord;
            return;
        }

        // commit together so cancelling halfway through an axis leaves the old bindings intact - xlinka
        if (!_addCapturedBindings)
        {
            foreach (var device in CaptureDevices)
                action.ClearBindings(device);
        }
        foreach (var binding in _captureBindings)
            if (!action.HasBinding(binding))
                action.Bind(binding);
        action.IsOverridden = true;

        CaptureConflicts = action.Set?.FindConflicts(action, chord.Control) ?? (IReadOnlyList<InputAction>)Array.Empty<InputAction>();
        CaptureStatus = CaptureState.Captured;
        CaptureTarget = null;
        ResetCaptureInput();
        BindingsChanged?.Invoke(action);
    }

    // digital control on a two-axis action needs a half, or it lands on Y and a rebound strafe left walks forwards
    private static BindingAxis DefaultTargetFor(InputAction action, in ControlRef control)
    {
        if (action.Kind != InputActionKind.Analog2D)
            return BindingAxis.Auto;
        return InputControlCatalog.IsVectorControl(control) ? BindingAxis.Auto : BindingAxis.Y;
    }

    private bool TryCaptureFrom(InputDeviceKind device, out ControlRef control)
    {
        control = default;
        switch (device)
        {
            case InputDeviceKind.Keyboard:
                return _keyboard.TryCaptureControl(out control);
            case InputDeviceKind.Mouse:
                return _mouse.TryCaptureControl(out control);
            case InputDeviceKind.Gamepad:
                return TryCaptureController(_gamepad, Chirality.None, out control);
            case InputDeviceKind.VRController:
                // both hands get sampled every pass, releases on the hand we dont pick included
                bool right = TryCaptureController(_vrRight, Chirality.Right, out var rightControl);
                bool left = TryCaptureController(_vrLeft, Chirality.Left, out var leftControl);
                control = right ? rightControl : leftControl;
                return right || left;
            default:
                return false;
        }
    }

    private bool TryCaptureController(IInputSource source, Chirality side, out ControlRef control)
    {
        control = default;
        foreach (var id in InputControlCatalog.ControlsFor(source.Kind))
        {
            // menu gestures, button aliases and a resting finger aren't fresh button presses - xlinka
            if (source.Kind == InputDeviceKind.VRController
                && id is InputControlCatalog.VRMenuHold or InputControlCatalog.VRMenuTap or InputControlCatalog.VRSelectPress or InputControlCatalog.VRPadTouch)
                continue;
            var candidate = new ControlRef(source.Kind, id, side);
            bool wasDown = _captureHeldControls.Contains(candidate);
            bool down = false;
            if (source.IsAvailable)
            {
                if (InputControlCatalog.IsVectorControl(candidate))
                {
                    float threshold = wasDown ? 0.5f : source.Kind == InputDeviceKind.VRController ? 0.8f : 0.7f;
                    down = source.ReadAnalog2D(candidate).Length > threshold;
                }
                else if (source.Kind == InputDeviceKind.Gamepad
                    && id is InputControlCatalog.PadLeftTrigger or InputControlCatalog.PadRightTrigger)
                    down = source.ReadAnalog(candidate) > (wasDown ? 0.4f : 0.7f);
                else
                    down = source.ReadDigital(candidate);
            }
            if (down)
            {
                _captureHeldControls.Add(candidate);
                if (!wasDown && !control.IsValid)
                    control = candidate;
            }
            else
                _captureHeldControls.Remove(candidate);
        }
        return control.IsValid;
    }

    // EDITING

    public void ClearBindings(InputAction action, params InputDeviceKind[] devices)
    {
        if (action == null || devices == null)
            return;
        foreach (var device in devices)
            action.ClearBindings(device);
        action.IsOverridden = true;
        BindingsChanged?.Invoke(action);
    }

    public bool RemoveBinding(InputAction action, InputBinding binding)
    {
        if (action == null || !action.Rebindable || binding == null || !action.RemoveBinding(binding))
            return false;
        if (ReferenceEquals(CaptureTarget, action))
            ClearCapture();
        action.IsOverridden = true;
        BindingsChanged?.Invoke(action);
        return true;
    }

    public void ResetToDefaults(InputAction action)
    {
        if (action == null)
            return;
        action.ClearBindings();
        InputBindingDefaults.ApplyTo(this, action);
        action.IsOverridden = false;
        BindingsChanged?.Invoke(action);
    }

    public void ResetAllToDefaults()
    {
        foreach (var action in AllActions())
        {
            action.ClearBindings();
            action.IsOverridden = false;
        }
        InputBindingDefaults.Apply(this);
        BindingsChanged?.Invoke(null);
    }

    // STICK ROLES

    [Flags]
    private enum StickParts
    {
        None = 0,
        Sideways = 1,
        Forward = 2,
        Odd = 4,
    }

    public static StickRole StockStickRole(Chirality side)
        => side == Chirality.Left ? StickRole.WalkAndStrafe : StickRole.TurnOnly;

    // read off what the stick feeds Move, Turn and Fly. the stick doing anything there past one of the roles
    // reads Custom, so a screen showing this never claims a role the bindings do not have
    public StickRole ReadStickRole(Chirality side)
    {
        var stick = ControlRef.VR(side, InputControlCatalog.VRStick);
        var move = PartsOf(Locomotion.Move, stick);
        var turn = PartsOf(Locomotion.Turn, stick);
        var fly = PartsOf(Locomotion.Fly, stick);
        if (((move | turn | fly) & StickParts.Odd) != 0 || (turn & StickParts.Forward) != 0 || (fly & StickParts.Sideways) != 0)
            return StickRole.Custom;

        if (move == (StickParts.Sideways | StickParts.Forward))
            return turn == StickParts.None && fly == StickParts.None ? StickRole.WalkAndStrafe : StickRole.Custom;
        if (move == StickParts.Forward && fly == StickParts.None)
            return turn == StickParts.Sideways ? StickRole.WalkAndTurn : StickRole.WalkOnly;
        if (move == StickParts.None && turn == StickParts.Sideways)
            return StickRole.TurnOnly;
        return StickRole.Custom;
    }

    // the stick's bindings on Move, Turn and Fly are replaced by the role's, other bindings on the three stay
    // a TurnOnly stick's forward/back is the fly axis, like the stock right stick
    public void SetStickRole(Chirality side, StickRole role)
    {
        if (role == StickRole.Custom || (side != Chirality.Left && side != Chirality.Right))
            return;

        var stick = ControlRef.VR(side, InputControlCatalog.VRStick);
        InputBinding? move = role switch
        {
            StickRole.WalkAndStrafe => new InputBinding(stick),
            StickRole.WalkAndTurn or StickRole.WalkOnly => new InputBinding(stick, BindingAxis.Y, BindingAxis.Y),
            _ => null,
        };
        InputBinding? turn = role is StickRole.WalkAndTurn or StickRole.TurnOnly ? new InputBinding(stick, BindingAxis.X) : null;
        InputBinding? fly = role == StickRole.TurnOnly ? new InputBinding(stick, BindingAxis.Y) : null;

        bool moved = Rebind(Locomotion.Move, stick, move);
        bool turned = Rebind(Locomotion.Turn, stick, turn);
        bool flew = Rebind(Locomotion.Fly, stick, fly);
        if (!moved && !turned && !flew)
            return;

        // an action left exactly as shipped stays unsaved, so a later build can still move its defaults
        bool stock = ReadStickRole(Chirality.Left) == StockStickRole(Chirality.Left)
            && ReadStickRole(Chirality.Right) == StockStickRole(Chirality.Right);
        if (moved)
            Locomotion.Move.IsOverridden |= !stock;
        if (turned)
            Locomotion.Turn.IsOverridden |= !stock;
        if (flew)
            Locomotion.Fly.IsOverridden |= !stock;
        BindingsChanged?.Invoke(null);
    }

    private static StickParts PartsOf(InputAction action, in ControlRef stick)
    {
        var parts = StickParts.None;
        foreach (var binding in action.Bindings)
        {
            if (binding.Control != stick)
                continue;
            if (binding.Scale != 1f || binding.Modifiers.Count > 0)
            {
                parts |= StickParts.Odd;
                continue;
            }
            if (action.Kind == InputActionKind.Analog2D)
            {
                parts |= (binding.Source, binding.Target) switch
                {
                    (BindingAxis.Auto, BindingAxis.Auto) => StickParts.Sideways | StickParts.Forward,
                    (BindingAxis.Y, BindingAxis.Y) => StickParts.Forward,
                    (BindingAxis.X, BindingAxis.X) => StickParts.Sideways,
                    _ => StickParts.Odd,
                };
            }
            else
            {
                // a one-axis action reads Y off a stick unless the binding names X
                parts |= binding.Source == BindingAxis.X ? StickParts.Sideways : StickParts.Forward;
            }
        }
        return parts;
    }

    private static bool Rebind(InputAction action, in ControlRef stick, InputBinding? wanted)
    {
        InputBinding? only = null;
        int had = 0;
        foreach (var binding in action.Bindings)
        {
            if (binding.Control != stick)
                continue;
            only = binding;
            had++;
        }
        if (wanted == null ? had == 0 : had == 1 && Same(only!, wanted))
            return false;

        var kept = new List<InputBinding>();
        foreach (var binding in action.Bindings)
        {
            if (binding.Control != stick)
                kept.Add(binding);
        }
        action.ClearBindings();
        foreach (var binding in kept)
            action.Bind(binding);
        if (wanted != null)
            action.Bind(wanted);
        return true;
    }

    private static bool Same(InputBinding a, InputBinding b)
        => a.Control == b.Control && a.Source == b.Source && a.Target == b.Target && a.Scale == b.Scale
            && a.Modifiers.Count == 0 && b.Modifiers.Count == 0;
}
