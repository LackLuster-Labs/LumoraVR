// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Input.Vehicles;

// most sticks and nearly all pedal sets report nothing useful but a name, so the kind is read off that - xlinka
public static class VehicleHardware
{
    private static readonly string[] WheelWords =
    {
        "wheel", "racing", "driving force", "momo", "g25", "g27", "g29", "g920", "g923", "csl dd", "t150", "t248", "t300",
        "t500", "tmx", "t818", "ts-xw", "ts-pc", "t-gt",
    };

    // the brand alone only means a wheel when nothing else in the name says stick, moza sells flight bases too - xlinka
    private static readonly string[] WheelBrands = { "fanatec", "simucube", "moza", "simagic" };

    private static readonly string[] RudderWords =
    {
        "rudder", "tfrp", "t-pendular", "tpr", "crosswind", "pro pedals", "flight pedals",
    };

    private static readonly string[] ThrottleWords = { "throttle", "twcs", "stecs", "quadrant" };

    private static readonly string[] StickWords =
    {
        "joystick", "hotas", "flight", "stick", "gladiator", "gunfighter", "t.16000", "t16000", "extreme 3d", "x52", "x-52",
        "x55", "x-55", "x56", "x-56", "constellation", "alpha grip", "fighterstick", "sidewinder", "yoke", "ursa minor",
        "moza ab",
    };

    private static readonly string[] PadWords = { "gamepad", "controller", "arcade", "pad" };

    public static VehicleDeviceKind KindOf(PeripheralKind reported, string? name, int axes, int buttons, int hats)
    {
        string called = name ?? string.Empty;
        if (reported == PeripheralKind.Wheel)
            return VehicleDeviceKind.Wheel;
        if (Says(called, RudderWords) || called.Contains("pedal", StringComparison.OrdinalIgnoreCase))
            return VehicleDeviceKind.Pedals;
        if (reported == PeripheralKind.Throttle)
            return VehicleDeviceKind.Throttle;
        if (reported == PeripheralKind.FlightStick)
            return VehicleDeviceKind.Stick;
        if (Says(called, ThrottleWords) && !called.Contains("joystick", StringComparison.OrdinalIgnoreCase))
            return VehicleDeviceKind.Throttle;
        if (Says(called, WheelWords) || Says(called, WheelBrands) && !Says(called, StickWords))
            return VehicleDeviceKind.Wheel;
        if (Says(called, PadWords))
            return VehicleDeviceKind.Other;
        if (Says(called, StickWords))
            return VehicleDeviceKind.Stick;
        // no name worth reading. three axes, a hat and a trigger is a stick, less could be anything
        return axes >= 3 && hats >= 1 && buttons >= 2 ? VehicleDeviceKind.Stick : VehicleDeviceKind.Other;
    }

    public static bool IsRudder(string? name) => Says(name ?? string.Empty, RudderWords);

    // some pads have joystick in the name, so a device mapped as a pad needs a word no pad uses
    private static readonly string[] GearWords = { "hotas", "racing wheel", "flight stick", "flightstick" };

    // devices the pad driver has to skip, a wheel read as a pad walks you round the bloody room while you steer. one
    // that speaks the pad protocol really is a pad and stays one, steering on the stick and pedals on the triggers - xlinka
    public static bool IsVehicleGear(PeripheralKind reported, string? name, string? guid)
        => !SpeaksPad(guid) && (reported is PeripheralKind.Wheel or PeripheralKind.FlightStick or PeripheralKind.Throttle
            || reported == PeripheralKind.Gamepad && Says(name ?? string.Empty, GearWords));

    // the pad's own bindings cover these, read here too every push would count twice
    public static bool IsPad(PeripheralKind reported, string? name, string? guid)
        => reported != PeripheralKind.Unknown && !IsVehicleGear(reported, name, guid);

    private static bool SpeaksPad(string? guid)
        => guid is { Length: >= 30 } && guid.AsSpan(28, 2).Equals("78", StringComparison.Ordinal);

    private static bool Says(string name, string[] words)
    {
        foreach (var word in words)
        {
            if (name.Contains(word, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    // every driver writes the guid the same way, vendor at byte 4 and product at byte 8, low byte first
    public static (int Vendor, int Product) Model(string? guid)
    {
        if (guid is not { Length: >= 20 })
            return default;
        return (Word(guid, 8), Word(guid, 16));
    }

    private static int Word(string guid, int at)
    {
        if (!byte.TryParse(guid.AsSpan(at, 2), System.Globalization.NumberStyles.HexNumber, null, out byte low)
            || !byte.TryParse(guid.AsSpan(at + 2, 2), System.Globalization.NumberStyles.HexNumber, null, out byte high))
            return 0;
        return low | (high << 8);
    }
}
