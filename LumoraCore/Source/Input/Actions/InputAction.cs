// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Input.Actions;

public enum InputActionKind
{
    Digital,
    Analog,
    Analog2D
}

public abstract class InputAction
{
    // persistence key, don't rename
    public string Name { get; }

    public string Label => LabelText.Resolve();

    public LocaleText LabelText { get; }

    public LocaleText Hint { get; internal set; }

    public InputActionSet Set { get; internal set; } = null!;

    // eg Locomotion/Jump, persistence key and conflict identity
    public string Path => Set == null ? Name : $"{Set.Name}/{Name}";

    // independent of the set's gate
    public bool Enabled { get; set; } = true;

    // false where only the shipped control makes sense, raw pointer deltas
    public bool Rebindable { get; internal set; } = true;

    public abstract InputActionKind Kind { get; }

    // rebinding to buttons asks for each direction on a pad too, right then left
    public bool AsksEachWay { get; internal set; }

    private readonly List<InputBinding> _bindings = new();
    public IReadOnlyList<InputBinding> Bindings => _bindings;

    // a user override replaced the shipped bindings
    public bool IsOverridden { get; internal set; }

    protected InputAction(string name, LocaleText label)
    {
        Name = name;
        LabelText = label;
    }

    public InputAction Bind(InputBinding binding)
    {
        _bindings.Add(binding);
        return this;
    }

    public InputAction Bind(ControlRef control, BindingAxis source = BindingAxis.Auto,
        BindingAxis target = BindingAxis.Auto, float scale = 1f, params ControlRef[] modifiers)
        => Bind(new InputBinding(control, source, target, scale, modifiers));

    public InputAction NotRebindable()
    {
        Rebindable = false;
        return this;
    }

    public void ClearBindings() => _bindings.Clear();

    internal bool RemoveBinding(InputBinding binding) => _bindings.Remove(binding);

    internal bool HasBinding(InputBinding binding)
    {
        foreach (var existing in _bindings)
            if (existing.Matches(binding))
                return true;
        return false;
    }

    public void ClearBindings(InputDeviceKind device)
    {
        for (int i = _bindings.Count - 1; i >= 0; i--)
        {
            if (_bindings[i].Control.Device == device)
                _bindings.RemoveAt(i);
        }
    }

    public bool HasBindingFor(InputDeviceKind device)
    {
        foreach (var binding in _bindings)
        {
            if (binding.Control.Device == device)
                return true;
        }
        return false;
    }

    // several device families joined for one controls-screen cell
    public string DescribeBindings(params InputDeviceKind[] devices)
    {
        if (devices == null || devices.Length == 0)
            return "-";

        List<string>? parts = null;
        foreach (var device in devices)
        {
            foreach (var binding in _bindings)
            {
                if (binding.Control.Device != device)
                    continue;
                parts ??= new List<string>();
                parts.Add(binding.Describe());
            }
        }
        return parts == null ? "-" : string.Join(", ", parts);
    }

    public bool HasBindingFor(params InputDeviceKind[] devices)
    {
        if (devices == null)
            return false;
        foreach (var device in devices)
        {
            if (HasBindingFor(device))
                return true;
        }
        return false;
    }

    // one device family, joined for a controls-screen cell
    public string DescribeBindingsFor(InputDeviceKind device)
    {
        string? single = null;
        List<string>? many = null;
        foreach (var binding in _bindings)
        {
            if (binding.Control.Device != device)
                continue;
            if (single == null)
            {
                single = binding.Describe();
                continue;
            }
            many ??= new List<string> { single };
            many.Add(binding.Describe());
        }
        if (many != null)
            return string.Join(", ", many);
        return single ?? "-";
    }

    internal abstract void Begin();
    internal abstract void Accumulate(InputBinding binding, IInputSource source);
    internal abstract void Finish(float deltaTime);

    // rests the action while its set is gated off so held edges release cleanly
    internal abstract void Release(float deltaTime);
}

// sources OR together, any bound control presses it
public sealed class DigitalAction : InputAction
{
    public override InputActionKind Kind => InputActionKind.Digital;

    // analog threshold that counts as pressed
    public float PressPoint { get; set; } = 0.5f;

    public bool Held { get; private set; }
    public bool Pressed { get; private set; }
    public bool Released { get; private set; }

    public bool DeepHeld { get; private set; }
    public bool DeepPressed { get; private set; }
    public bool DeepReleased { get; private set; }

    // one-shot injection from code, scripted input, UI button standing in for a control
    // cleared by the next evaluation, stop setting it and the action stops
    public bool? ExternalInput { get; set; }

    private bool _accumulator;
    private bool _deepAccumulator;
    private bool _deepPressedAccumulator;
    private bool _deepReleasedAccumulator;

    // a control already down when the sets gate reopens has to come up before it counts
    // else the set below reads the same keystroke as a fresh press, Escape closing the dash releases the mouse a
    // frame later, Escape leaving a field opens the dash -xlinka
    private bool _waitForRelease;

    public DigitalAction(string name, LocaleText label) : base(name, label) { }

    internal override void Begin()
    {
        _accumulator = false;
        _deepAccumulator = false;
        _deepPressedAccumulator = false;
        _deepReleasedAccumulator = false;
        if (ExternalInput.HasValue)
        {
            _accumulator = ExternalInput.Value;
            ExternalInput = null;
        }
    }

    // a press that came up again before VehicleClicks had its answer still has to fire once
    internal void PressOnce() => _accumulator = true;

    internal override void Accumulate(InputBinding binding, IInputSource source)
    {
        // before the early out, so another binding already holding the action can't hide the trigger depth
        if (source is VRControllerSource vr && binding.Control.Control == InputControlCatalog.VRTrigger)
        {
            var depth = vr.ReadTriggerDepth();
            _deepAccumulator |= depth.Held;
            _deepPressedAccumulator |= depth.Pressed;
            _deepReleasedAccumulator |= depth.Released;
        }

        if (_accumulator)
            return;

        if (InputControlCatalog.IsVectorControl(binding.Control))
        {
            var vector = source.ReadAnalog2D(binding.Control);
            // a binding with a named axis only counts one direction, the sign of the scale picks which
            _accumulator = binding.Source switch
            {
                BindingAxis.X => vector.x * binding.Scale >= PressPoint,
                BindingAxis.Y => vector.y * binding.Scale >= PressPoint,
                _ => MathF.Abs(vector.Length * binding.Scale) >= PressPoint
            };
            return;
        }

        if (source.ReadDigital(binding.Control))
        {
            _accumulator = true;
            return;
        }

        if (InputControlCatalog.PressIsLatched(binding.Control))
            return;

        float value = source.ReadAnalog(binding.Control);
        if (value != 0f && MathF.Abs(value * binding.Scale) >= PressPoint)
            _accumulator = true;
    }

    internal override void Finish(float deltaTime)
    {
        if (_waitForRelease)
        {
            if (_accumulator)
            {
                Apply(false);
                return;
            }
            _waitForRelease = false;
        }
        Apply(_accumulator);
    }

    internal override void Release(float deltaTime)
    {
        ExternalInput = null;
        _waitForRelease = true;
        Apply(false);
    }

    private void Apply(bool held)
    {
        Pressed = !Held && held;
        Released = Held && !held;
        Held = held;
        bool carried = held && !Pressed;
        DeepHeld = held && _deepAccumulator;
        DeepPressed = carried && _deepPressedAccumulator;
        DeepReleased = carried && _deepReleasedAccumulator;
    }

    public static implicit operator bool(DigitalAction action) => action.Held;
    public override string ToString() => $"{Path}: {Held}";
}

// bindings sum, then clamp to the strongest single source
public sealed class AnalogAction : InputAction
{
    public override InputActionKind Kind => InputActionKind.Analog;

    public float Deadzone { get; set; }

    // exponent past the deadzone, 1 is linear
    public float Curve { get; set; } = 1f;

    // rescale the range past the deadzone, no step at its edge
    public bool RescaleDeadzone { get; set; } = true;

    // 0 to 1, a pedal or a lever with nothing on the other side of rest
    public bool OneWay { get; set; }

    // the grip counts as all or nothing here, see InputControlCatalog.IsGrip
    public bool GripIsButton { get; set; }

    // the stick axis a rebind uses, Auto = up and down
    public BindingAxis StickAxis { get; set; } = BindingAxis.Auto;
    public float StickScale { get; set; } = 1f;

    public float Value { get; private set; }
    public float Delta { get; private set; }
    public float? ExternalInput { get; set; }

    private float _accumulator;
    private float _peak;

    public AnalogAction(string name, LocaleText label) : base(name, label) { }

    internal override void Begin()
    {
        _accumulator = 0f;
        _peak = 0f;
        if (ExternalInput.HasValue)
        {
            Add(ExternalInput.Value);
            ExternalInput = null;
        }
    }

    internal override void Accumulate(InputBinding binding, IInputSource source)
    {
        float raw;
        if (InputControlCatalog.IsVectorControl(binding.Control))
        {
            var vector = source.ReadAnalog2D(binding.Control);
            raw = binding.Source switch
            {
                BindingAxis.X => vector.x,
                BindingAxis.Y => vector.y,
                _ => vector.y
            };
        }
        else
        {
            raw = GripIsButton && InputControlCatalog.IsGrip(binding.Control) ? 0f : source.ReadAnalog(binding.Control);
            if (raw == 0f && source.ReadDigital(binding.Control))
                raw = 1f;
        }

        if (raw != 0f)
            Add(binding.Shape(raw) * binding.Scale);
    }

    private void Add(float value)
    {
        _accumulator += value;
        float magnitude = MathF.Abs(value);
        if (magnitude > _peak)
            _peak = magnitude;
    }

    internal override void Finish(float deltaTime)
    {
        float value = _accumulator;
        // two bindings pushing the same way can't beat one alone, or W plus stick forward runs double speed
        float magnitude = MathF.Abs(value);
        if (magnitude > _peak && magnitude > 0f)
            value *= _peak / magnitude;
        if (OneWay)
            value = System.Math.Clamp(value, 0f, 1f);

        Apply(ApplyShaping(value), deltaTime);
    }

    internal override void Release(float deltaTime)
    {
        ExternalInput = null;
        Apply(0f, deltaTime);
    }

    private float ApplyShaping(float value)
    {
        float magnitude = MathF.Abs(value);
        if (Deadzone > 0f)
        {
            if (magnitude <= Deadzone)
                return 0f;
            if (RescaleDeadzone)
            {
                float span = 1f - Deadzone;
                magnitude = span > 0.0001f ? (magnitude - Deadzone) / span : magnitude;
                if (magnitude > 1f)
                    magnitude = 1f;
            }
        }
        if (Curve != 1f)
            magnitude = MathF.Pow(magnitude, Curve);
        return value < 0f ? -magnitude : magnitude;
    }

    private void Apply(float value, float deltaTime)
    {
        Delta = value - Value;
        Value = value;
    }

    public static implicit operator float(AnalogAction action) => action.Value;
    public override string ToString() => $"{Path}: {Value:F2}";
}

// radial deadzone, sticks and key composites alike
public sealed class Analog2DAction : InputAction
{
    public override InputActionKind Kind => InputActionKind.Analog2D;

    // radial, inside this both axes read zero
    public float Deadzone { get; set; }

    // normalize past magnitude 1 so diagonals aren't faster
    public bool ClampToUnit { get; set; } = true;

    public bool RescaleDeadzone { get; set; } = true;

    // per-axis zeroing not radial. for sticks driving two unrelated things, slide on Y, twist on X
    // a radial cut lets a hard push on one axis drag the other axis's noise along
    public bool PerAxisDeadzone { get; set; }

    public float2 Value { get; private set; }
    public float2 Delta { get; private set; }
    public float2? ExternalInput { get; set; }

    private float2 _accumulator;
    private float _peak;

    public Analog2DAction(string name, LocaleText label) : base(name, label) { }

    internal override void Begin()
    {
        _accumulator = float2.Zero;
        _peak = 0f;
        if (ExternalInput.HasValue)
        {
            Add(ExternalInput.Value);
            ExternalInput = null;
        }
    }

    internal override void Accumulate(InputBinding binding, IInputSource source)
    {
        float2 contribution;
        if (InputControlCatalog.IsVectorControl(binding.Control))
        {
            var vector = source.ReadAnalog2D(binding.Control) * binding.Scale;
            if (binding.Source == BindingAxis.Auto && binding.Target == BindingAxis.Auto)
            {
                contribution = vector;
            }
            else
            {
                // either end names a component, one-axis route, source axis, X default, onto the target axis
                float picked = binding.Source == BindingAxis.Y ? vector.y : vector.x;
                contribution = binding.Target == BindingAxis.Y
                    ? new float2(0f, picked)
                    : new float2(picked, 0f);
            }
        }
        else
        {
            float raw = source.ReadAnalog(binding.Control);
            if (raw == 0f && source.ReadDigital(binding.Control))
                raw = 1f;
            if (raw == 0f)
                return;
            raw = binding.Shape(raw) * binding.Scale;
            // scalar with no explicit target lands on Y, wheel notches and trigger pulls mean forward/back, never sideways
            contribution = binding.Target == BindingAxis.X
                ? new float2(raw, 0f)
                : new float2(0f, raw);
        }

        if (contribution != float2.Zero)
            Add(contribution);
    }

    private void Add(float2 value)
    {
        _accumulator += value;
        float magnitude = value.Length;
        if (magnitude > _peak)
            _peak = magnitude;
    }

    internal override void Finish(float deltaTime)
    {
        var value = _accumulator;
        float magnitude = value.Length;
        if (magnitude > _peak && magnitude > 0f)
            value *= _peak / magnitude;

        Apply(ApplyShaping(value), deltaTime);
    }

    internal override void Release(float deltaTime)
    {
        ExternalInput = null;
        Apply(float2.Zero, deltaTime);
    }

    private float2 ApplyShaping(float2 value)
    {
        if (PerAxisDeadzone)
        {
            float px = MathF.Abs(value.x) <= Deadzone ? 0f : value.x;
            float py = MathF.Abs(value.y) <= Deadzone ? 0f : value.y;
            return new float2(px, py);
        }

        float magnitude = value.Length;
        if (magnitude <= 0.0001f)
            return float2.Zero;

        if (Deadzone > 0f)
        {
            if (magnitude <= Deadzone)
                return float2.Zero;
            if (RescaleDeadzone)
            {
                float span = 1f - Deadzone;
                float scaled = span > 0.0001f ? (magnitude - Deadzone) / span : magnitude;
                if (scaled > 1f)
                    scaled = 1f;
                value = value * (scaled / magnitude);
                magnitude = scaled;
            }
        }

        if (ClampToUnit && magnitude > 1f)
            value = value / magnitude;

        return value;
    }

    private void Apply(float2 value, float deltaTime)
    {
        Delta = value - Value;
        Value = value;
    }

    public float x => Value.x;
    public float y => Value.y;

    public static implicit operator float2(Analog2DAction action) => action.Value;
    public override string ToString() => $"{Path}: {Value}";
}
