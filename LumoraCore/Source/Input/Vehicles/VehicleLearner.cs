// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Input.Actions;

namespace Lumora.Core.Input.Vehicles;

// works out which control moved and how. everything is measured from where it rested when Set was pressed, so a
// lever left half way or a worn stick that rests off centre is no movement, and an axis that flickers has to
// beat its own flicker first - xlinka
public sealed class VehicleLearner
{
    // out of the 2 an axis spans. past FoundAt it counts as moved, past SureAt no other axis matters
    private const float FoundAt = 0.4f;
    private const float SureAt = 0.9f;
    private const float Ahead = 1.4f;
    // a lever's end stop can press a button of its own, so a button waits this long for a lever to go past
    private const float ButtonWait = 0.35f;
    private const float LeverAfterButton = 0.15f;
    private const float PressTravel = 0.8f;
    private const float HeldFor = 0.05f;
    // seconds to spot flickering axes before the first one is taken
    private const float Listen = 0.3f;
    private const float GiveUpAfter = 12f;
    private const float LetGoAfter = 4f;
    private const float StayedPut = 1.2f;
    private const float Settled = 0.25f;

    private sealed class Watched
    {
        public required string Device;
        public required int Axis;
        public bool Known;
        public float Base, Now, Peak, Travel;
        public float AtPress;
        public float Jitter;
        private float _step, _before, _past, _leaps;

        public bool Broken => _leaps > 4f * MathF.Max(Travel, FoundAt);

        // past its own flicker for HeldFor, longer than a worn axis takes to jump right across
        public bool Moved { get; private set; }

        public void Start(PeripheralState state)
        {
            Known = state.AxisReported(Axis);
            state.TryAxis(Axis, out Now);
            Rest(Now);
        }

        // new rest point, the flicker measured so far is kept
        public void Rest(float at)
        {
            Base = Peak = at;
            Travel = _past = 0f;
            Moved = false;
        }

        public void Read(PeripheralState state, float deltaTime)
        {
            if (!Known)
            {
                // the first report is where the axis already was, not a move
                if (state.AxisReported(Axis))
                {
                    Start(state);
                    Rest(state.AxisFirst(Axis));
                }
                else
                    return;
            }
            float was = Now;
            state.TryAxis(Axis, out Now);
            float step = Now - was;
            if (step != 0f)
            {
                // a hand reverses once, flicker reverses twice in a row
                if (step * _step < 0f && _step * _before < 0f)
                    Jitter = MathF.Max(Jitter, MathF.Min(MathF.Abs(step), MathF.Min(MathF.Abs(_step), MathF.Abs(_before))));
                _before = _step;
                _step = step;
                if (MathF.Abs(step) > 0.1f)
                    _leaps += MathF.Abs(step);
            }
            float travel = MathF.Abs(Now - Base);
            if (travel > Travel)
            {
                Travel = travel;
                Peak = Now;
            }
            _past = travel >= FoundAt + Jitter * 2f ? _past + deltaTime : 0f;
            Moved |= _past >= HeldFor;
        }
    }

    private readonly Dictionary<(int Id, int Axis), Watched> _axes = new();
    private readonly HashSet<(int Id, int Button)> _down = new();
    private readonly Dictionary<(int Id, int Hat), int> _hats = new();
    private readonly List<InputBinding> _bindings = new();
    private readonly VehicleMotion _motion;

    private PeripheralControl? _pending;
    private float _pendingAge;
    private Watched? _found;
    private VehicleDeviceKind _foundOn;
    private float _pressAge;
    private float _age;
    private float _still;
    private float _stillAt;
    private bool _primed;

    public VehicleLearnStep Step { get; private set; } = VehicleLearnStep.Move;
    public bool Running => Step is not (VehicleLearnStep.Done or VehicleLearnStep.GaveUp);
    public IReadOnlyList<InputBinding> Result => _bindings;

    public VehicleLearner(VehicleMotion motion) => _motion = motion;

    public void Advance(float deltaTime, IReadOnlyList<VehicleDevice> devices)
    {
        if (!Running)
            return;
        _age += deltaTime;

        PeripheralControl? pressed = null;
        foreach (var device in devices)
        {
            var state = device.State;
            for (int i = 0; i < state.AxisCount; i++)
            {
                if (_axes.TryGetValue((state.Id, i), out var axis))
                {
                    axis.Read(state, deltaTime);
                    continue;
                }
                axis = new Watched { Device = device.Key, Axis = i };
                axis.Start(state);
                _axes.Add((state.Id, i), axis);
            }
            for (int i = 0; i < state.ButtonCount; i++)
            {
                state.TryButton(i, out bool held, out _, out _);
                if (!held)
                    _down.Remove((state.Id, i));
                // a switch that was already on at the start isnt a press
                else if (_down.Add((state.Id, i)) && _primed && pressed == null)
                    pressed = new PeripheralControl(device.Key, PeripheralPart.Button, i);
            }
            for (int i = 0; i < state.HatCount; i++)
            {
                state.TryHat(i, out _, out int mask);
                bool known = _hats.TryGetValue((state.Id, i), out int was);
                _hats[(state.Id, i)] = mask;
                if (known && _primed && was == 0 && mask != 0 && pressed == null)
                    pressed = new PeripheralControl(device.Key, HatPart(mask), i);
            }
        }
        if (!_primed)
        {
            _primed = true;
            return;
        }

        if (Step == VehicleLearnStep.LetGo)
        {
            Settle(deltaTime);
            return;
        }
        if (_age > GiveUpAfter)
        {
            Step = VehicleLearnStep.GaveUp;
            return;
        }
        // a lever's end stop never presses a hat, so a hat doesnt have to wait like a button
        if (pressed is { IsHat: true } hat && TakeHat(hat))
            return;
        if (pressed is { } button && _pending == null)
        {
            _pending = button;
            _pendingAge = 0f;
            foreach (var axis in _axes.Values)
                axis.AtPress = axis.Now;
        }

        var axisFound = Best(out bool anyPast);
        if (_pending is { } waiting)
        {
            _pendingAge += deltaTime;
            if (_motion != VehicleMotion.Press && anyPast)
                _pending = null;
            else if (_motion == VehicleMotion.Press || _pendingAge >= ButtonWait)
            {
                _pending = null;
                TakeButton(waiting);
                return;
            }
        }
        if (axisFound != null && _pending == null && (_age >= Listen || Step != VehicleLearnStep.Move))
            TakeAxis(axisFound, devices, deltaTime);
    }

    // null while two axes have moved about as far
    private Watched? Best(out bool anyPast)
    {
        Watched? best = null;
        float second = 0f;
        anyPast = false;
        foreach (var axis in _axes.Values)
        {
            if (axis.Broken || (_found != null && axis.Axis == _found.Axis && axis.Device == _found.Device))
                continue;
            anyPast |= MathF.Abs(axis.Now - axis.AtPress) >= LeverAfterButton + axis.Jitter * 2f;
            // Moved can be wrong, the axis may have passed the line before its flicker was measured
            if (!axis.Moved || axis.Travel < FoundAt + axis.Jitter * 2f)
            {
                if (axis.Jitter < LeverAfterButton)
                    second = MathF.Max(second, axis.Travel);
                continue;
            }
            if (best == null || axis.Travel > best.Travel)
            {
                if (best != null)
                    second = MathF.Max(second, best.Travel);
                best = axis;
            }
            else
                second = MathF.Max(second, axis.Travel);
        }
        return best != null && (best.Travel >= SureAt || best.Travel >= second * Ahead) ? best : null;
    }

    private void TakeAxis(Watched axis, IReadOnlyList<VehicleDevice> devices, float deltaTime)
    {
        float way = axis.Peak >= axis.Base ? 1f : -1f;
        switch (_motion)
        {
            case VehicleMotion.Sideways:
            case VehicleMotion.Back:
                if (_bindings.Count > 0)
                    return;
                Add(new PeripheralControl(axis.Device, PeripheralPart.Axis, axis.Axis), way, deadzone: CentreRest(axis));
                Finish();
                return;
            case VehicleMotion.Look:
                // sideways first, then up. a button for the first means buttons for the rest too
                if (Step == VehicleLearnStep.Move)
                {
                    Add(new PeripheralControl(axis.Device, PeripheralPart.Axis, axis.Axis), way, BindingAxis.X, CentreRest(axis));
                    _found = axis;
                    Next(VehicleLearnStep.Up);
                }
                else if (_found != null)
                {
                    Add(new PeripheralControl(axis.Device, PeripheralPart.Axis, axis.Axis), way, BindingAxis.Y, CentreRest(axis));
                    Finish();
                }
                return;
            case VehicleMotion.Press:
                // some triggers have a button at the end of the travel, wait a bit because that one is better
                if (axis.Travel < PressTravel)
                    return;
                _pressAge += deltaTime;
                if (_pressAge < ButtonWait)
                    return;
                Add(new PeripheralControl(axis.Device, OneSide(axis, way), axis.Axis), 1f);
                Finish();
                return;
            default:
                if (_bindings.Count > 0)
                    return;
                _found = axis;
                foreach (var device in devices)
                {
                    if (device.Key == axis.Device)
                        _foundOn = device.Kind;
                }
                _still = 0f;
                _stillAt = axis.Now;
                Next(VehicleLearnStep.LetGo, keepAxes: true);
                return;
        }
    }

    private static PeripheralPart OneSide(Watched axis, float way)
        => axis.Base <= -0.7f ? PeripheralPart.Rise : axis.Base >= 0.7f ? PeripheralPart.Fall
            : way > 0f ? PeripheralPart.Plus : PeripheralPart.Minus;

    // a lever stays where it is put and a stick springs back, that only shows once its let go
    private void Settle(float deltaTime)
    {
        var axis = _found!;
        if (MathF.Abs(axis.Now - _stillAt) > 0.04f + axis.Jitter * 2f)
        {
            _stillAt = axis.Now;
            _still = 0f;
        }
        else
            _still += deltaTime;

        bool atEnd = MathF.Abs(axis.Base) >= 0.7f;
        bool back = MathF.Abs(axis.Now - axis.Base) < 0.15f + axis.Jitter * 2f;
        float way = axis.Peak >= axis.Base ? 1f : -1f;
        bool late = _age > LetGoAfter;

        if (_motion == VehicleMotion.Pedal)
        {
            if (atEnd)
                End(axis, full: -axis.Base);
            else if (back && _still >= Settled && MathF.Abs(axis.Base) < 0.3f)
                Half(axis, way);
            else if (_still >= StayedPut || late || (back && _still >= Settled))
                End(axis, full: way);
            return;
        }

        bool springs = _foundOn is VehicleDeviceKind.Wheel or VehicleDeviceKind.Pedals;
        if (atEnd)
        {
            if (springs)
                End(axis, full: -axis.Base);
            // back where it began, so it either started at full or was just waggled and nothing tells which. take forward as
            // low, it is on nearly every lever made
            else if (_still >= Settled * 2f || late)
                End(axis, full: back ? -1f : axis.Now);
            return;
        }
        bool stick = _foundOn == VehicleDeviceKind.Stick && axis.Axis <= 1;
        if (stick || (back && _still >= Settled && MathF.Abs(axis.Base) < 0.3f))
        {
            Add(new PeripheralControl(axis.Device, PeripheralPart.Axis, axis.Axis), way, deadzone: CentreRest(axis));
            Finish();
        }
        else if (_still >= StayedPut || late)
            End(axis, full: axis.Now - axis.Base);
    }

    private void End(Watched axis, float full)
    {
        var part = full >= 0f ? PeripheralPart.Rise : PeripheralPart.Fall;
        float rest = MathF.Abs(axis.Base) >= 0.7f ? MathF.Max(0f, part == PeripheralPart.Rise ? axis.Base + 1f : 1f - axis.Base) * 0.5f : 0f;
        Add(new PeripheralControl(axis.Device, part, axis.Axis), 1f,
            deadzone: rest < 0.3f ? MathF.Min(rest + VehicleGuess.PedalDeadzone, 0.3f) : VehicleGuess.PedalDeadzone);
        Finish();
    }

    private void Half(Watched axis, float way)
    {
        Add(new PeripheralControl(axis.Device, way > 0f ? PeripheralPart.Plus : PeripheralPart.Minus, axis.Axis), 1f, deadzone: CentreRest(axis));
        Finish();
    }

    // a deadzone wide enough to cover where this one rests
    private static float CentreRest(Watched axis)
    {
        float off = MathF.Abs(axis.Base);
        return off < 0.25f ? MathF.Max(VehicleGuess.StickDeadzone, off + axis.Jitter + 0.03f) : VehicleGuess.StickDeadzone;
    }

    private bool TakeHat(in PeripheralControl hat)
    {
        var whole = hat with { Part = PeripheralPart.Hat };
        if (Step != VehicleLearnStep.Move)
        {
            if (_found == null)
                TakeButton(hat);
            return true;
        }
        switch (_motion)
        {
            case VehicleMotion.Look:
                _bindings.Add(new InputBinding(whole.Ref));
                Finish();
                return true;
            case VehicleMotion.Press:
            case VehicleMotion.Pedal:
                Add(hat, 1f);
                Finish();
                return true;
            default:
                bool across = hat.Part is PeripheralPart.HatLeft or PeripheralPart.HatRight;
                float way = hat.Part is PeripheralPart.HatRight or PeripheralPart.HatUp ? 1f : -1f;
                _bindings.Add(new InputBinding(whole.Ref, across ? BindingAxis.X : BindingAxis.Y, scale: way));
                Finish();
                return true;
        }
    }

    private void TakeButton(in PeripheralControl button)
    {
        foreach (var taken in _bindings)
        {
            if (taken.Control == button.Ref)
                return;
        }
        switch (Step)
        {
            case VehicleLearnStep.Move when _motion is VehicleMotion.Press or VehicleMotion.Pedal:
                Add(button, 1f);
                Finish();
                break;
            case VehicleLearnStep.Move when _motion == VehicleMotion.Look:
                Add(button, 1f, BindingAxis.X);
                Next(VehicleLearnStep.Up);
                break;
            case VehicleLearnStep.Move:
                Add(button, 1f);
                Next(VehicleLearnStep.OtherWay);
                break;
            case VehicleLearnStep.OtherWay:
                Add(button, -1f);
                Finish();
                break;
            case VehicleLearnStep.Up when _found == null:
                Add(button, 1f, BindingAxis.Y);
                Next(VehicleLearnStep.Left);
                break;
            case VehicleLearnStep.Left:
                Add(button, -1f, BindingAxis.X);
                Next(VehicleLearnStep.Down);
                break;
            case VehicleLearnStep.Down:
                Add(button, -1f, BindingAxis.Y);
                Finish();
                break;
        }
    }

    private static PeripheralPart HatPart(int mask) => (mask & 2) != 0 ? PeripheralPart.HatRight
        : (mask & 8) != 0 ? PeripheralPart.HatLeft : (mask & 1) != 0 ? PeripheralPart.HatUp : PeripheralPart.HatDown;

    private void Add(in PeripheralControl control, float scale, BindingAxis target = BindingAxis.Auto, float deadzone = 0f)
        => _bindings.Add(new InputBinding(control.Ref, BindingAxis.Auto, target, scale, deadzone: deadzone));

    private void Next(VehicleLearnStep step, bool keepAxes = false)
    {
        Step = step;
        _age = 0f;
        _pending = null;
        if (keepAxes)
            return;
        foreach (var axis in _axes.Values)
            axis.Rest(axis.Now);
    }

    private void Finish() => Step = VehicleLearnStep.Done;
}
