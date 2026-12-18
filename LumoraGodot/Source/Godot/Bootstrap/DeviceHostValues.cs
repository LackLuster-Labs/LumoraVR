// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Device;

namespace Lumora.Source.Godot.Bootstrap;

// the identifiers only the engine can reach without native code of our own: on Android the OS unique id is the
// per app ANDROID_ID, on a Mac it is the machine's serial number. both stay raw only until DeviceTraits hashes them.
// desktop Windows and Linux read their own in LumoraDevice. call on the main thread, the Android one goes through JNI
internal static class DeviceHostValues
{
    public static IEnumerable<KeyValuePair<string, string?>> Read()
    {
        var values = new List<KeyValuePair<string, string?>>();
        try
        {
            if (OperatingSystem.IsAndroid())
            {
                values.Add(new(DeviceKinds.AndroidId, global::Godot.OS.GetUniqueId()));
                values.Add(new(DeviceKinds.HardwareProfile, DeviceReader.Profile(global::Godot.OS.GetProcessorName(), global::Godot.OS.GetModelName(), null)));
            }
            else if (OperatingSystem.IsMacOS())
            {
                values.Add(new(DeviceKinds.MacSerial, global::Godot.OS.GetUniqueId()));
                values.Add(new(DeviceKinds.HardwareProfile, DeviceReader.Profile(global::Godot.OS.GetProcessorName(), global::Godot.OS.GetModelName(), null)));
            }
        }
        catch (Exception)
        {
            // nothing from the engine, the rest still goes
        }
        return values;
    }
}
