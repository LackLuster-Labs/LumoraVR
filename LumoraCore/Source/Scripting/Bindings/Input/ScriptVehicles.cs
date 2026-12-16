// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Input.Actions;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// null means nobody is at the controls and everything rests
// with no seat wired it only goes by this world being in front - xlinka
internal static class ScriptVehicles
{
    public static FlyingActions? Flying(ScriptContext ctx, Slot? seat) => Reading(ctx, seat, static map => map.Flying.Set)?.Flying;

    public static DrivingActions? Driving(ScriptContext ctx, Slot? seat) => Reading(ctx, seat, static map => map.Driving.Set)?.Driving;

    public static DigitalAction? Button(ScriptContext ctx, Slot? seat, int number)
        => number is >= 1 and <= VehicleButtonActions.Count
            ? Reading(ctx, seat, static map => map.VehicleButtons.Set)?.VehicleButtons.Buttons[number - 1] : null;

    public static string DeviceWord(InputActionSet? set)
        => set == null ? string.Empty : Engine.Current?.InputInterface?.Actions?.Vehicles.InHand.Word(set) ?? string.Empty;

    // works without sitting in the seat, a sign in the cockpit has to show these before anyone gets in
    public static string ButtonName(ScriptContext ctx, int number)
        => ScriptInput.Of(ctx)?.Actions is { } map && number is >= 1 and <= VehicleButtonActions.Count
            ? map.Vehicles.InHand.PressName(map.VehicleButtons.Buttons[number - 1]) : string.Empty;

    private static InputBindingMap? Reading(ScriptContext ctx, Slot? seat, Func<InputBindingMap, InputActionSet> which)
    {
        var map = ScriptInput.Of(ctx)?.Actions;
        if (map == null)
            return null;
        object who = ctx.World;
        if (!ctx.TookUnwired)
        {
            if (!ScriptReads.Visible(ctx, seat) || seat!.GetComponent<Seat>() is not { IsDestroyed: false, IsLocalUserSeated: true } chair)
                return null;
            who = chair;
        }
        // the free camera flies on the same bloody keys, so the plane holds its throttle and lets go of the rest - xlinka
        map.Vehicles.NoteRead(which(map), who, paused: Seat.ReleaseKeysBusy(ctx.World));
        return map;
    }

    // for the tip over a port while building. there is no seat to sit in yet so it reads as if unwired - xlinka
    public static object? Preview(World? world, Type node, string port, int number)
    {
        if (world is not { Focus: World.WorldFocus.Focused } || Engine.Current?.InputInterface?.Actions is not { } map)
            return null;
        if (node == typeof(FlightControls))
        {
            map.Vehicles.NoteRead(map.Flying.Set, world, paused: false);
            var flying = map.Flying;
            return port switch
            {
                "roll" => flying.Roll.Value,
                "pitch" => flying.Pitch.Value,
                "yaw" => flying.Yaw.Value,
                "throttle" => flying.Throttle.Value,
                "brake" => flying.Brake.Value,
                "look" => flying.Look.Value,
                "fire" => flying.Fire.Held,
                "secondFire" => flying.SecondFire.Held,
                "gear" => flying.Gear.Held,
                "flaps" => flying.Flaps.Held,
                "device" => map.Vehicles.InHand.Word(flying.Set),
                _ => null,
            };
        }
        if (node == typeof(DrivingControls))
        {
            map.Vehicles.NoteRead(map.Driving.Set, world, paused: false);
            var driving = map.Driving;
            return port switch
            {
                "steering" => driving.Steering.Value,
                "accelerator" => driving.Accelerator.Value,
                "brake" => driving.Brake.Value,
                "clutch" => driving.Clutch.Value,
                "handbrake" => driving.Handbrake.Held,
                "gearUp" => driving.GearUp.Held,
                "gearDown" => driving.GearDown.Held,
                "horn" => driving.Horn.Held,
                "device" => map.Vehicles.InHand.Word(driving.Set),
                _ => null,
            };
        }
        if (node != typeof(VehicleButton) || number is < 1 or > VehicleButtonActions.Count)
            return null;
        map.Vehicles.NoteRead(map.VehicleButtons.Set, world, paused: false);
        var button = map.VehicleButtons.Buttons[number - 1];
        return port switch
        {
            "held" => button.Held,
            "name" => map.Vehicles.InHand.PressName(button),
            _ => null,
        };
    }
}
