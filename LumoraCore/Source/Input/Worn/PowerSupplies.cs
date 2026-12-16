// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace Lumora.Core.Input.Worn;

// the batteries a Linux kernel lists under /sys/class/power_supply: the machine's own, and one for each wireless pad or
// mouse whose driver reports it. plain files, but a sleeping pad can hold a read up for seconds so never on the frame - xlinka
public static class PowerSupplies
{
    public const string Root = "/sys/class/power_supply";

    // vendor and product of the hid device behind it, 0 for the machine's own
    public readonly record struct Supply(string Name, bool OwnMachine, int Vendor, int Product, BatteryState Battery);

    public static List<Supply> Read(string root = Root)
    {
        var found = new List<Supply>();
        string[] entries;
        try
        {
            if (!Directory.Exists(root))
                return found;
            entries = Directory.GetDirectories(root);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return found;
        }
        foreach (string entry in entries)
        {
            if (!string.Equals(Line(entry, "type"), "Battery", StringComparison.OrdinalIgnoreCase))
                continue;
            // a pad says present 0 while it sleeps and its level is the last one it had
            if (Line(entry, "present") == "0")
                continue;
            string status = Line(entry, "status");
            bool charging = status is "Charging" or "Full";
            var battery = int.TryParse(Line(entry, "capacity"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int percent) && percent is >= 0 and <= 100
                ? BatteryState.Of(percent / 100f, charging)
                : BatteryState.Of(StepOf(Line(entry, "capacity_level")), charging);
            if (!battery.Known)
                continue;
            bool own = !string.Equals(Line(entry, "scope"), "Device", StringComparison.OrdinalIgnoreCase);
            int vendor = 0, product = 0;
            if (!own)
                ReadId(Path.Combine(entry, "device", "uevent"), out vendor, out product);
            found.Add(new Supply(Path.GetFileName(entry), own, vendor, product, battery));
        }
        return found;
    }

    // two pads of one kind cannot be told apart from here, then neither gets a level that may be the others
    public static BatteryState Of(List<Supply> supplies, int vendor, int product)
    {
        if (vendor == 0)
            return BatteryState.Unknown;
        BatteryState? only = null;
        foreach (var supply in supplies)
        {
            if (supply.OwnMachine || supply.Vendor != vendor || supply.Product != product)
                continue;
            if (only != null)
                return BatteryState.Unknown;
            only = supply.Battery;
        }
        return only ?? BatteryState.Unknown;
    }

    private static BatteryStep StepOf(string level) => level switch
    {
        "Critical" => BatteryStep.Empty,
        "Low" => BatteryStep.Low,
        "Normal" => BatteryStep.Medium,
        "High" or "Full" => BatteryStep.Full,
        _ => BatteryStep.Unknown,
    };

    // HID_ID=0005:0000054C:00000CE6, bus then vendor then product
    private static void ReadId(string path, out int vendor, out int product)
    {
        vendor = product = 0;
        try
        {
            foreach (string line in File.ReadLines(path))
            {
                if (!line.StartsWith("HID_ID=", StringComparison.Ordinal))
                    continue;
                string[] parts = line[7..].Trim().Split(':');
                if (parts.Length == 3 && int.TryParse(parts[1], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int v)
                    && int.TryParse(parts[2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int p))
                {
                    vendor = v;
                    product = p;
                }
                return;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static string Line(string entry, string file)
    {
        try
        {
            string path = Path.Combine(entry, file);
            return File.Exists(path) ? File.ReadAllText(path).Trim() : string.Empty;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return string.Empty;
        }
    }
}
