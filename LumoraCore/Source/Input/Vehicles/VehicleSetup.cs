// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Lumora.Core.Input.Actions;
using Lumora.Core.Logging;

namespace Lumora.Core.Input.Vehicles;

// what is set stays with the machine the gear is plugged into. a control that was never set is guessed from the
// kind of device and the guess steps aside the moment one is - xlinka
public sealed class VehicleSetup
{
    // kept per machine since the gear is plugged into this one, never with the account and never in a backup
    public const string SettingsKey = "Input.Vehicles";

    private const int FormatVersion = 1;

    // the sets only run while something reads them, or the throttle keys open the engine up while you are just out
    // walking, absolute pain - xlinka
    private const double ReadWindow = 5.0;

    private readonly InputInterface _input;
    private readonly InputBindingMap _map;
    private readonly VehicleDevices _devices;
    private readonly InputActionSet[] _sets;

    private readonly Dictionary<InputAction, List<InputBinding>> _set = new();
    private readonly Dictionary<string, string> _names = new(StringComparer.Ordinal);
    private int _devicesSeen = -1;
    private int _axesSeen = -1;
    private bool _rebuilding;

    private sealed class Reader
    {
        public double Last = double.NegativeInfinity;
    }

    private readonly double[] _lastRead = { double.NegativeInfinity, double.NegativeInfinity, double.NegativeInfinity };
    private readonly bool[] _paused = new bool[3];
    private readonly ConditionalWeakTable<object, Reader> _readers = new();
    private double _clock;

    public VehicleDevices Devices => _devices;

    public VehicleInHand InHand { get; }

    internal VehicleClicks Clicks { get; }

    public IReadOnlyList<InputActionSet> Sets => _sets;

    public int Version { get; private set; }

    internal VehicleSetup(InputInterface input, InputBindingMap map, VehicleDevices devices)
    {
        _input = input;
        _map = map;
        _devices = devices;
        _sets = new[] { map.Flying.Set, map.Driving.Set, map.VehicleButtons.Set };
        InHand = new VehicleInHand(input, map, this);
        Clicks = new VehicleClicks(input, map, this);
        map.BindingsChanged += _ =>
        {
            if (!_rebuilding)
                Rebuild();
        };
    }

    public bool Owns(InputActionSet set) => Array.IndexOf(_sets, set) >= 0;

    internal void Step(float deltaTime)
    {
        _clock += deltaTime;
        _devices.Step();
        if (_devicesSeen != _devices.Version || _axesSeen != AxesReported())
            Rebuild();

        for (int i = 0; i < _sets.Length; i++)
            _map.SetGate(_sets[i], _learner == null && !_paused[i] && _clock - _lastRead[i] <= ReadWindow);

        if (_learner != null)
            Learn(deltaTime);
        Clicks.Step();
    }

    // pedal guesses need the rest end and that only shows once the axis has reported, so a new count rebuilds them
    private int AxesReported()
    {
        int count = 0;
        for (int d = 0; d < _devices.All.Count; d++)
        {
            var state = _devices.All[d].State;
            for (int i = 0; i < state.AxisCount; i++)
                count += state.AxisReported(i) ? 1 : 0;
        }
        return count;
    }

    // who = the seat the graph reads for or the world it runs in. one that hasnt read for ReadWindow starts with the
    // throttle at 0. paused releases every control but the throttle keeps its level
    internal void NoteRead(InputActionSet set, object who, bool paused)
    {
        int index = Array.IndexOf(_sets, set);
        if (index < 0)
            return;
        if (ReferenceEquals(set, _map.Flying.Set))
        {
            var reader = _readers.GetValue(who, static _ => new Reader());
            if (_clock - reader.Last > ReadWindow)
                _map.Flying.Throttle.Reset();
            reader.Last = _clock;
        }
        _lastRead[index] = _clock;
        _paused[index] = paused;
    }

    public bool IsSet(InputAction action) => _set.ContainsKey(action);

    public InputBinding? GearOn(InputAction action)
    {
        for (int i = 0; i < action.Bindings.Count; i++)
        {
            if (action.Bindings[i].Control.Device == InputDeviceKind.Peripheral)
                return action.Bindings[i];
        }
        return null;
    }

    public string NameOf(string deviceKey)
        => _devices.Find(deviceKey)?.Name ?? (_names.TryGetValue(deviceKey, out var name) ? name : "?");

    public bool IsPluggedIn(InputBinding binding) => _devices.Find(PeripheralControl.Of(binding.Control).Device) != null;

    public void Set(InputAction action, IReadOnlyList<InputBinding> bindings)
    {
        _set[action] = new List<InputBinding>(bindings);
        Changed();
    }

    // an empty set also keeps the guess away
    public void Clear(InputAction action) => Set(action, Array.Empty<InputBinding>());

    public void ForgetAll()
    {
        CancelLearn();
        _set.Clear();
        Changed();
    }

    // looking around only swaps up and down, left and right crossed is never wanted
    public void Invert(InputAction action)
    {
        var turned = new List<InputBinding>();
        foreach (var binding in action.Bindings)
        {
            if (binding.Control.Device != InputDeviceKind.Peripheral)
                continue;
            var control = PeripheralControl.Of(binding.Control);
            if (action is Analog2DAction)
                TurnLook(binding, control, turned);
            else if (control.Turned() is var other && other != control)
                turned.Add(Copy(binding, other.Ref, binding.Scale, binding.Deadzone));
            else
                turned.Add(Copy(binding, binding.Control, -binding.Scale, binding.Deadzone));
        }
        if (turned.Count > 0)
            Set(action, turned);
    }

    private static void TurnLook(InputBinding binding, in PeripheralControl control, List<InputBinding> into)
    {
        if (control.Part == PeripheralPart.Hat && binding.Source == BindingAxis.Auto)
        {
            into.Add(new InputBinding(binding.Control, BindingAxis.X, BindingAxis.X));
            into.Add(new InputBinding(binding.Control, BindingAxis.Y, BindingAxis.Y, -1f));
            return;
        }
        into.Add(Copy(binding, binding.Control, binding.Target == BindingAxis.Y ? -binding.Scale : binding.Scale, binding.Deadzone));
    }

    public float DeadzoneOf(InputAction action) => GearOn(action)?.Deadzone ?? 0f;

    public void SetDeadzone(InputAction action, float deadzone)
    {
        var changed = new List<InputBinding>();
        foreach (var binding in action.Bindings)
        {
            if (binding.Control.Device == InputDeviceKind.Peripheral)
                changed.Add(Copy(binding, binding.Control, binding.Scale, PeripheralControl.Of(binding.Control).IsAxis ? deadzone : 0f));
        }
        if (changed.Count > 0)
            Set(action, changed);
    }

    private static InputBinding Copy(InputBinding from, ControlRef control, float scale, float deadzone)
        => new(control, from.Source, from.Target, scale, from.Modifiers, deadzone);

    // for two identical sticks that came up the wrong way round, every binding on one moves to the other
    public void Swap(VehicleDevice device)
    {
        if (device.Twin is not { } twin)
            return;
        foreach (var set in _sets)
        {
            foreach (var action in set.Actions)
            {
                bool touched = false;
                var moved = new List<InputBinding>();
                foreach (var binding in action.Bindings)
                {
                    if (binding.Control.Device != InputDeviceKind.Peripheral)
                        continue;
                    var control = PeripheralControl.Of(binding.Control);
                    string key = control.Device == device.Key ? twin.Key : control.Device == twin.Key ? device.Key : control.Device;
                    touched |= key != control.Device;
                    moved.Add(Copy(binding, (control with { Device = key }).Ref, binding.Scale, binding.Deadzone));
                }
                if (touched)
                    _set[action] = moved;
            }
        }
        Changed();
    }

    public void AlsoOn(InputAction action, List<InputAction> into)
    {
        into.Clear();
        foreach (var other in action.Set.Actions)
        {
            if (!ReferenceEquals(other, action) && ShareGear(action, other))
                into.Add(other);
        }
    }

    private static bool ShareGear(InputAction a, InputAction b)
    {
        foreach (var one in a.Bindings)
        {
            if (one.Control.Device == InputDeviceKind.Peripheral && Uses(b.Bindings, PeripheralControl.Of(one.Control)))
                return true;
        }
        return false;
    }

    private static bool Uses(IReadOnlyList<InputBinding> bindings, in PeripheralControl control)
    {
        for (int i = 0; i < bindings.Count; i++)
        {
            if (control.Touches(PeripheralControl.Of(bindings[i].Control)))
                return true;
        }
        return false;
    }

    private void Changed()
    {
        Rebuild();
        Save();
    }

    // what was set, then the guesses. a guess stays off hardware thats set to another job in the same set
    internal void Rebuild()
    {
        _rebuilding = true;
        try
        {
            _devicesSeen = _devices.Version;
            _axesSeen = AxesReported();
            foreach (var device in _devices.All)
                _names[device.Key] = device.Name;

            var guesses = VehicleGuess.For(_map, _devices.All);
            foreach (var set in _sets)
            {
                foreach (var action in set.Actions)
                {
                    action.ClearBindings(InputDeviceKind.Peripheral);
                    if (_set.TryGetValue(action, out var mine))
                    {
                        foreach (var binding in mine)
                            action.Bind(binding);
                    }
                    else if (guesses.TryGetValue(action, out var guessed))
                    {
                        foreach (var binding in guessed)
                        {
                            if (!GivenAway(set, PeripheralControl.Of(binding.Control)))
                                action.Bind(binding);
                        }
                    }
                }
            }
        }
        finally
        {
            _rebuilding = false;
        }
        Version++;
    }

    private bool GivenAway(InputActionSet set, in PeripheralControl control)
    {
        foreach (var pair in _set)
        {
            if (ReferenceEquals(pair.Key.Set, set) && Uses(pair.Value, control))
                return true;
        }
        return false;
    }

    private VehicleLearner? _learner;

    public InputAction? Learning { get; private set; }
    public VehicleLearnStep LearnStep => _learner?.Step ?? VehicleLearnStep.Done;

    // the action whose setup timed out last, cleared when the next one starts
    public InputAction? GaveUpOn { get; private set; }

    public void BeginLearn(InputAction action)
    {
        GaveUpOn = null;
        Learning = action;
        _learner = new VehicleLearner(MotionOf(action));
        Version++;
    }

    public void CancelLearn()
    {
        if (_learner == null && GaveUpOn == null)
            return;
        GaveUpOn = null;
        _learner = null;
        Learning = null;
        Version++;
    }

    public VehicleMotion MotionOf(InputAction action) => action switch
    {
        LevelAction => VehicleMotion.Lever,
        Analog2DAction => VehicleMotion.Look,
        AnalogAction { OneWay: true } => VehicleMotion.Pedal,
        AnalogAction => ReferenceEquals(action, _map.Flying.Pitch) ? VehicleMotion.Back : VehicleMotion.Sideways,
        _ => VehicleMotion.Press,
    };

    private void Learn(float deltaTime)
    {
        // Escape only cancels this, HoldControl keeps it from closing the dash too
        if (_input.Keyboard?.IsKeyJustPressed(Key.Escape) == true)
        {
            CancelLearn();
            _map.HoldControl(_map.Right.Set, ControlRef.Key(Key.Escape));
            return;
        }
        var step = _learner!.Step;
        _learner.Advance(deltaTime, _devices.All);
        if (_learner.Step != step)
            Version++;
        if (_learner.Running)
            return;
        var action = Learning!;
        var found = _learner.Step == VehicleLearnStep.Done ? _learner.Result : null;
        _learner = null;
        Learning = null;
        if (found != null)
        {
            Set(action, found);
            return;
        }
        GaveUpOn = action;
        Version++;
    }

    private void Save()
    {
        try
        {
            if (_set.Count == 0)
                Settings.DeleteValue(SettingsKey);
            else
                Settings.WriteValue(SettingsKey, Serialize());
        }
        catch (Exception ex)
        {
            Logger.Warn($"VehicleSetup: could not keep the flight and driving controls: {ex.Message}");
        }
    }

    public string Serialize()
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteNumber("version", FormatVersion);
            writer.WriteStartObject("controls");
            var used = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (var pair in _set)
            {
                writer.WriteStartArray(pair.Key.Path);
                foreach (var binding in pair.Value)
                {
                    InputBindingStore.WriteBinding(writer, binding);
                    string key = PeripheralControl.Of(binding.Control).Device;
                    if (_names.TryGetValue(key, out var name))
                        used[key] = name;
                }
                writer.WriteEndArray();
            }
            writer.WriteEndObject();
            // device names are saved so an unplugged one can still be named
            writer.WriteStartObject("devices");
            foreach (var pair in used)
                writer.WriteString(pair.Key, pair.Value);
            writer.WriteEndObject();
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    internal void Load() => Load(Settings.ReadValue<string>(SettingsKey, string.Empty));

    // a broken entry is left out and its control guessed again
    public void Load(string? json)
    {
        _set.Clear();
        try
        {
            if (!string.IsNullOrWhiteSpace(json))
                Read(json);
        }
        catch (Exception ex)
        {
            Logger.Warn($"VehicleSetup: could not read the saved flight and driving controls, guessing them: {ex.Message}");
        }
        Rebuild();
    }

    private void Read(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object
            || (root.TryGetProperty("version", out var version) && version.TryGetInt32(out int stored) && stored > FormatVersion))
            return;
        if (root.TryGetProperty("devices", out var devices) && devices.ValueKind == JsonValueKind.Object)
        {
            foreach (var device in devices.EnumerateObject())
            {
                if (device.Value.ValueKind == JsonValueKind.String)
                    _names[device.Name] = device.Value.GetString() ?? "?";
            }
        }
        if (!root.TryGetProperty("controls", out var controls) || controls.ValueKind != JsonValueKind.Object)
            return;
        foreach (var entry in controls.EnumerateObject())
        {
            if (_map.Find(entry.Name) is not { } action || !Owns(action.Set) || entry.Value.ValueKind != JsonValueKind.Array)
                continue;
            if (ReadBindings(entry.Value) is { } bindings)
                _set[action] = bindings;
        }
    }

    private static List<InputBinding>? ReadBindings(JsonElement array)
    {
        var bindings = new List<InputBinding>();
        foreach (var element in array.EnumerateArray())
        {
            if (!InputBindingStore.TryReadBinding(element, out var binding) || !PeripheralControl.Of(binding.Control).IsValid)
                return null;
            bindings.Add(binding);
        }
        return bindings;
    }
}
