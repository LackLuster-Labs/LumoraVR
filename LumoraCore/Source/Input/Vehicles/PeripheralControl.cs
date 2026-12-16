// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Concurrent;
using System.Globalization;
using Lumora.Core.Localization;

namespace Lumora.Core.Input.Vehicles;

// Id is what a binding saves, device key, colon, control
public readonly record struct PeripheralControl(string Device, PeripheralPart Part, int Index)
{
    private static readonly ConcurrentDictionary<string, PeripheralControl> Parsed = new(StringComparer.Ordinal);

    // stands for an id that doesnt parse
    private static readonly PeripheralControl None = new(string.Empty, PeripheralPart.Button, -1);

    public bool IsValid => Index >= 0;

    public bool IsAxis => Part is >= PeripheralPart.Axis and <= PeripheralPart.Minus;

    public bool IsHat => Part >= PeripheralPart.Hat;

    public bool IsLever => Part is PeripheralPart.Rise or PeripheralPart.Fall;

    public string Id => Device + ":" + Part switch
    {
        PeripheralPart.Button => "button" + Number,
        PeripheralPart.Axis => "axis" + Number,
        PeripheralPart.Rise => "axis" + Number + ".up",
        PeripheralPart.Fall => "axis" + Number + ".down",
        PeripheralPart.Plus => "axis" + Number + ".plus",
        PeripheralPart.Minus => "axis" + Number + ".minus",
        PeripheralPart.Hat => "hat" + Number,
        PeripheralPart.HatUp => "hat" + Number + ".up",
        PeripheralPart.HatRight => "hat" + Number + ".right",
        PeripheralPart.HatDown => "hat" + Number + ".down",
        _ => "hat" + Number + ".left",
    };

    private string Number => Index.ToString(CultureInfo.InvariantCulture);

    public Actions.ControlRef Ref => new(Actions.InputDeviceKind.Peripheral, Id);

    public static PeripheralControl Of(string? id)
    {
        if (string.IsNullOrEmpty(id))
            return None;
        return Parsed.TryGetValue(id, out var known) ? known : Parsed.GetOrAdd(id, Parse);
    }

    public static PeripheralControl Of(in Actions.ControlRef control)
        => control.Device == Actions.InputDeviceKind.Peripheral ? Of(control.Control) : None;

    private static PeripheralControl Parse(string id)
    {
        int colon = id.LastIndexOf(':');
        if (colon <= 0)
            return None;
        string control = id[(colon + 1)..];
        int dot = control.IndexOf('.');
        string side = dot < 0 ? string.Empty : control[(dot + 1)..];
        string name = dot < 0 ? control : control[..dot];
        int digits = name.Length;
        while (digits > 0 && char.IsAsciiDigit(name[digits - 1]))
            digits--;
        if (!int.TryParse(name.AsSpan(digits), NumberStyles.None, CultureInfo.InvariantCulture, out int index))
            return None;
        PeripheralPart? part = (name[..digits], side) switch
        {
            ("button", "") => PeripheralPart.Button,
            ("axis", "") => PeripheralPart.Axis,
            ("axis", "up") => PeripheralPart.Rise,
            ("axis", "down") => PeripheralPart.Fall,
            ("axis", "plus") => PeripheralPart.Plus,
            ("axis", "minus") => PeripheralPart.Minus,
            ("hat", "") => PeripheralPart.Hat,
            ("hat", "up") => PeripheralPart.HatUp,
            ("hat", "right") => PeripheralPart.HatRight,
            ("hat", "down") => PeripheralPart.HatDown,
            ("hat", "left") => PeripheralPart.HatLeft,
            _ => null,
        };
        return part == null ? None : new PeripheralControl(id[..colon], part.Value, index);
    }

    public PeripheralControl Turned() => Part switch
    {
        PeripheralPart.Rise => this with { Part = PeripheralPart.Fall },
        PeripheralPart.Fall => this with { Part = PeripheralPart.Rise },
        PeripheralPart.Plus => this with { Part = PeripheralPart.Minus },
        PeripheralPart.Minus => this with { Part = PeripheralPart.Plus },
        _ => this,
    };

    // true when one push can move both. the two halves of an axis never go together, nor do two ways of a hat
    public bool Touches(in PeripheralControl other)
    {
        if (!IsValid || !other.IsValid || Index != other.Index || Device != other.Device)
            return false;
        if (Part == other.Part)
            return true;
        if (IsAxis && other.IsAxis)
            return (Part, other.Part) is not ((PeripheralPart.Plus, PeripheralPart.Minus) or (PeripheralPart.Minus, PeripheralPart.Plus));
        return IsHat && other.IsHat && (Part == PeripheralPart.Hat || other.Part == PeripheralPart.Hat);
    }

    // counted from 1, like the number on the box and in the system's own test page
    public string Describe()
    {
        if (!IsValid)
            return "-";
        int number = Index + 1;
        return (Part switch
        {
            PeripheralPart.Button => "Input.Peripheral.Button".AsLocale("Button {0}", number),
            PeripheralPart.Hat => "Input.Peripheral.Hat".AsLocale("Hat"),
            PeripheralPart.HatUp => "Input.Peripheral.HatUp".AsLocale("Hat up"),
            PeripheralPart.HatRight => "Input.Peripheral.HatRight".AsLocale("Hat right"),
            PeripheralPart.HatDown => "Input.Peripheral.HatDown".AsLocale("Hat down"),
            PeripheralPart.HatLeft => "Input.Peripheral.HatLeft".AsLocale("Hat left"),
            _ => "Input.Peripheral.Axis".AsLocale("Axis {0}", number),
        }).Resolve();
    }
}
