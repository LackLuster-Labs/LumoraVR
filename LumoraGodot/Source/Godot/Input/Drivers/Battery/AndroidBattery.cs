// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Godot;
using Lumora.Core.Input.Worn;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Source.Godot.Input.Drivers;

// for builds that run on the headset itself. the Android battery service needs no permission and answers in well under
// a millisecond
internal static class AndroidBattery
{
    // BatteryManager.BATTERY_PROPERTY_CAPACITY
    private const int Capacity = 4;
    private static GodotObject? _manager;
    private static bool _failed;

    public static BatteryState Read()
    {
        if (_failed)
            return BatteryState.Unknown;
        try
        {
            if (_manager == null)
            {
                if (!global::Godot.Engine.HasSingleton("AndroidRuntime"))
                    return Give(null);
                var activity = global::Godot.Engine.GetSingleton("AndroidRuntime").Call("getActivity").AsGodotObject();
                _manager = activity?.Call("getSystemService", "batterymanager").AsGodotObject();
                if (_manager == null)
                    return Give(null);
            }
            int percent = _manager.Call("getIntProperty", Capacity).AsInt32();
            bool charging = _manager.Call("isCharging").AsBool();
            return percent is > 0 and <= 100 ? BatteryState.Of(percent / 100f, charging) : BatteryState.Unknown;
        }
        catch (Exception ex)
        {
            return Give(ex);
        }
    }

    private static BatteryState Give(Exception? ex)
    {
        _failed = true;
        LumoraLogger.Log($"Battery: Android does not say how full the headset is ({ex?.GetType().Name ?? "no battery service"})");
        return BatteryState.Unknown;
    }
}
