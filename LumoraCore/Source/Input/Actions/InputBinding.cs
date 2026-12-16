// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Core.Input.Actions;

public enum BindingAxis
{
    // whole value, 2D feeds both components, scalar feeds the scalar
    Auto = 0,
    X,
    Y
}

public sealed class InputBinding
{
    public ControlRef Control { get; }

    public BindingAxis Source { get; }

    public BindingAxis Target { get; }

    // applied after reading, negative inverts, digitals contribute exactly this
    public float Scale { get; }

    // all must be held for the binding to count
    public IReadOnlyList<ControlRef> Modifiers { get; }

    // the first part of the travel that counts as rest, 0 to 1. only flight and driving gear has one per control, pads
    // and headset sticks are cut where they are read
    public float Deadzone { get; }

    public bool IsDefault { get; internal set; }

    // guessed from the kind of device, not set by hand
    public bool IsGuess { get; internal init; }

    public InputBinding(
        ControlRef control,
        BindingAxis source = BindingAxis.Auto,
        BindingAxis target = BindingAxis.Auto,
        float scale = 1f,
        IReadOnlyList<ControlRef>? modifiers = null,
        float deadzone = 0f)
    {
        Control = control;
        Source = source;
        Target = target;
        Scale = scale;
        Modifiers = modifiers ?? Array.Empty<ControlRef>();
        Deadzone = float.IsFinite(deadzone) ? System.Math.Clamp(deadzone, 0f, 0.9f) : 0f;
    }

    // hardware seldom reaches its own end stop, the last bit of travel counts as all the way
    private const float FullAt = 0.98f;

    internal float Shape(float value)
    {
        if (Deadzone <= 0f)
            return value;
        float magnitude = MathF.Abs(value);
        if (magnitude <= Deadzone)
            return 0f;
        return MathF.CopySign(MathF.Min((magnitude - Deadzone) / (FullAt - Deadzone), 1f), value);
    }

    public InputBinding WithDefault(bool isDefault)
    {
        IsDefault = isDefault;
        return this;
    }

    internal bool Matches(InputBinding other)
    {
        if (Control != other.Control || Source != other.Source || Target != other.Target
            || Scale != other.Scale || Modifiers.Count != other.Modifiers.Count)
            return false;
        foreach (var modifier in Modifiers)
        {
            bool found = false;
            foreach (var candidate in other.Modifiers)
            {
                if (modifier == candidate)
                {
                    found = true;
                    break;
                }
            }
            if (!found)
                return false;
        }
        return true;
    }

    public bool ModifiersSatisfied(IInputSource? sourceForControl, Func<ControlRef, IInputSource?> resolve)
    {
        for (int i = 0; i < Modifiers.Count; i++)
        {
            var modifier = Modifiers[i];
            var device = resolve(modifier);
            if (device == null || !device.ReadDigital(modifier))
                return false;
        }
        return true;
    }

    public string Describe()
    {
        if (Modifiers.Count == 0)
            return Control.Describe();

        var parts = new string[Modifiers.Count + 1];
        for (int i = 0; i < Modifiers.Count; i++)
            parts[i] = Modifiers[i].Describe();
        parts[Modifiers.Count] = Control.Describe();
        return string.Join(" + ", parts);
    }

    public override string ToString() => Describe();
}
