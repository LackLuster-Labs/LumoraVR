// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net.NetworkInformation;

namespace Lumora.Device.Shared;

// burned in addresses of wired and wireless adapters only. anything software made is skipped by the address bit,
// the description check catches the virtual ones that copy a real looking address
internal static class NetworkAdapters
{
    private static readonly string[] VirtualWords = { "virtual", "vpn", "tap", "tunnel", "loopback", "hyper-v", "bluetooth", "pseudo" };

    public static List<string> Read()
    {
        var found = new List<string>();
        foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (adapter.NetworkInterfaceType is not (NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211
                    or NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.FastEthernetT))
                continue;
            var description = adapter.Description ?? string.Empty;
            bool isVirtual = false;
            foreach (var word in VirtualWords)
            {
                if (description.Contains(word, StringComparison.OrdinalIgnoreCase))
                {
                    isVirtual = true;
                    break;
                }
            }
            if (isVirtual)
                continue;
            var address = adapter.GetPhysicalAddress().GetAddressBytes();
            if (DeviceJunk.IsLocalMac(address))
                continue;
            found.Add(Convert.ToHexString(address));
        }
        return found;
    }

    // linux sysfs, only interfaces backed by a device folder are real hardware
    public static List<string> ReadSysfs(string root)
    {
        var found = new List<string>();
        var dir = Path.Combine(root, "sys", "class", "net");
        if (!Directory.Exists(dir))
            return found;
        foreach (var adapter in Directory.EnumerateDirectories(dir))
        {
            if (!Directory.Exists(Path.Combine(adapter, "device")))
                continue;
            var text = Files.ReadFirstLine(Path.Combine(adapter, "address"));
            if (text == null)
                continue;
            var parts = text.Split(':');
            if (parts.Length != 6)
                continue;
            var bytes = new byte[6];
            bool ok = true;
            for (int i = 0; i < 6; i++)
                ok &= byte.TryParse(parts[i], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out bytes[i]);
            if (ok && !DeviceJunk.IsLocalMac(bytes))
                found.Add(Convert.ToHexString(bytes));
        }
        return found;
    }
}
