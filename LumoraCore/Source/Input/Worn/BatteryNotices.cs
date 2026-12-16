// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Core.Input.Worn;

// one notice per device at low battery, again only after it was charged. ShowOnly levels never notify - xlinka
public sealed class BatteryNotices
{
    public const int Low = 15;
    private const int Charged = 25;

    public static BatteryNotices Current { get; } = new();

    private readonly HashSet<string> _told = new(StringComparer.Ordinal);

    public WornDevice? Next(WornDevices? worn)
    {
        if (worn == null)
            return null;
        var all = worn.All;
        for (int i = 0; i < all.Count; i++)
        {
            var device = all[i];
            var battery = device.Battery;
            if (!battery.Known || battery.ShowOnly)
                continue;
            if (battery.Charging || (battery.HasLevel ? battery.Percent >= Charged : battery.Step >= BatteryStep.Medium))
            {
                _told.Remove(device.Key);
                continue;
            }
            bool low = battery.HasLevel ? battery.Percent <= Low : battery.Step == BatteryStep.Empty;
            if (low && !device.SwitchedOff && _told.Add(device.Key))
                return device;
        }
        return null;
    }

    public void Forget() => _told.Clear();
}
