// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Localization;

namespace Lumora.Core.Input.Actions;

// a throttle, 0 to 1 and it stays where it is left. a real lever sets it outright, a key, trigger or thumbstick
// raises and lowers it. a lever plugged back in only takes over once it is moved - xlinka
public sealed class LevelAction : InputAction
{
    public override InputActionKind Kind => InputActionKind.Analog;

    private const float PerSecond = 1f / 1.5f;

    // a lever at rest wobbles by less than this
    private const float LeverStep = 0.005f;

    public float Value { get; private set; }

    private float _rate;
    private float? _read;
    private float? _lever;
    private bool _cameBack;

    public LevelAction(string name, LocaleText label) : base(name, label) { }

    internal override void Begin()
    {
        _rate = 0f;
        _read = null;
    }

    internal override void Accumulate(InputBinding binding, IInputSource source)
    {
        if (source is PeripheralSource gear && gear.IsLever(binding.Control))
        {
            if (_read == null && gear.TryRead(binding.Control, out float at))
                _read = System.Math.Clamp(binding.Shape(at), 0f, 1f);
            return;
        }

        float raw;
        if (InputControlCatalog.IsVectorControl(binding.Control))
        {
            var vector = source.ReadAnalog2D(binding.Control);
            raw = binding.Source == BindingAxis.X ? vector.x : vector.y;
        }
        else
        {
            raw = InputControlCatalog.IsGrip(binding.Control) ? 0f : source.ReadAnalog(binding.Control);
            if (raw == 0f && source.ReadDigital(binding.Control))
                raw = 1f;
        }
        _rate += binding.Shape(raw) * binding.Scale;
    }

    internal override void Finish(float deltaTime)
    {
        if (_read is { } at)
        {
            if (_lever is not { } was)
            {
                if (!_cameBack)
                    Value = at;
                _cameBack = false;
                _lever = at;
            }
            else if (at != was && (MathF.Abs(at - was) >= LeverStep || at is 0f or 1f))
            {
                Value = at;
                _lever = at;
            }
        }
        else if (_lever != null)
        {
            _lever = null;
            _cameBack = true;
        }

        float rate = System.Math.Clamp(_rate, -1f, 1f);
        if (rate != 0f)
            Value = System.Math.Clamp(Value + rate * PerSecond * deltaTime, 0f, 1f);
    }

    // empty on purpose, the level is kept while nothing reads it or a control is being set up
    internal override void Release(float deltaTime) { }

    public void Reset()
    {
        Value = 0f;
        _lever = null;
        _cameBack = false;
    }

    public override string ToString() => $"{Path}: {Value:F2}";
}
