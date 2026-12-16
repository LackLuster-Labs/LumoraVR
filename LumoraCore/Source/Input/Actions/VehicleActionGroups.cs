// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Localization;

namespace Lumora.Core.Input.Actions;

public sealed class FlyingActions : InputActionGroup
{
    public readonly AnalogAction Roll;
    public readonly AnalogAction Pitch;
    public readonly AnalogAction Yaw;
    public readonly LevelAction Throttle;
    public readonly AnalogAction Brake;
    public readonly Analog2DAction Look;
    public readonly DigitalAction Fire;
    public readonly DigitalAction SecondFire;
    public readonly DigitalAction Gear;
    public readonly DigitalAction Flaps;

    public FlyingActions(InputActionSet set) : base(set)
    {
        Roll = Analog("Roll", "Vehicles.Roll".AsLocale("Roll"), "Banks to the left and right");
        Pitch = Analog("Pitch", "Vehicles.Pitch".AsLocale("Pitch"), "Nose up and down");
        Yaw = Analog("Yaw", "Vehicles.Yaw".AsLocale("Yaw"), "Swings the nose left and right");
        Throttle = Hinted(Set.Add(new LevelAction("Throttle", "Vehicles.Throttle".AsLocale("Throttle"))), "More or less power, it stays where you leave it");
        Brake = Analog("Brake", "Vehicles.Brake".AsLocale("Brake"), "Wheel and air brakes");
        Look = Analog2D("Look", "Vehicles.Look".AsLocale("Look around"), "Looks around from the cockpit");
        Fire = Digital("Fire", "Vehicles.Fire".AsLocale("Fire"), "Whatever the vehicle fires");
        SecondFire = Digital("SecondFire", "Vehicles.SecondFire".AsLocale("Second fire"), "The other thing it fires");
        Gear = Digital("Gear", "Vehicles.Gear".AsLocale("Landing gear"), "Wheels up or down");
        Flaps = Digital("Flaps", "Vehicles.Flaps".AsLocale("Flaps"), "More lift for slow flight");

        Roll.StickAxis = Yaw.StickAxis = BindingAxis.X;
        // pulling the stick back climbs
        Pitch.StickAxis = BindingAxis.Y;
        Pitch.StickScale = -1f;
        Brake.OneWay = true;
        Roll.GripIsButton = Pitch.GripIsButton = Yaw.GripIsButton = Brake.GripIsButton = true;
        set.YieldsToPointers = true;
        Roll.AsksEachWay = Pitch.AsksEachWay = Yaw.AsksEachWay = Throttle.AsksEachWay = Look.AsksEachWay = true;
    }
}

public sealed class DrivingActions : InputActionGroup
{
    public readonly AnalogAction Steering;
    public readonly AnalogAction Accelerator;
    public readonly AnalogAction Brake;
    public readonly AnalogAction Clutch;
    public readonly DigitalAction Handbrake;
    public readonly DigitalAction GearUp;
    public readonly DigitalAction GearDown;
    public readonly DigitalAction Horn;

    public DrivingActions(InputActionSet set) : base(set)
    {
        Steering = Analog("Steering", "Vehicles.Steering".AsLocale("Steering"), "Left and right");
        Accelerator = Analog("Accelerator", "Vehicles.Accelerator".AsLocale("Accelerator"), "Go faster");
        Brake = Analog("Brake", "Vehicles.Brake".AsLocale("Brake"), "Slow down");
        Clutch = Analog("Clutch", "Vehicles.Clutch".AsLocale("Clutch"), "For worlds with real gearboxes");
        Handbrake = Digital("Handbrake", "Vehicles.Handbrake".AsLocale("Handbrake"), "Locks the back wheels");
        GearUp = Digital("GearUp", "Vehicles.GearUp".AsLocale("Gear up"), "Next gear");
        GearDown = Digital("GearDown", "Vehicles.GearDown".AsLocale("Gear down"), "Previous gear");
        Horn = Digital("Horn", "Vehicles.Horn".AsLocale("Horn"), "Honk");

        Steering.StickAxis = BindingAxis.X;
        Steering.AsksEachWay = true;
        Steering.GripIsButton = Accelerator.GripIsButton = Brake.GripIsButton = Clutch.GripIsButton = true;
        set.YieldsToPointers = true;
        Accelerator.OneWay = Brake.OneWay = Clutch.OneWay = true;
    }
}

// spare buttons for anything else a world wants, a canopy or the lights
public sealed class VehicleButtonActions : InputActionGroup
{
    public const int Count = 12;

    public IReadOnlyList<DigitalAction> Buttons { get; }

    public VehicleButtonActions(InputActionSet set) : base(set)
    {
        var buttons = new DigitalAction[Count];
        for (int i = 0; i < Count; i++)
        {
            buttons[i] = Digital("Button" + (i + 1), "Vehicles.Button".AsLocale("Vehicle button {0}", i + 1));
            buttons[i].Hint = "Binds.VehicleButtons.Any.Hint".AsLocale("Does whatever the world gives it");
        }
        Buttons = buttons;
        set.YieldsToPointers = true;
    }
}
