// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Text;

namespace Lumora.Device.Windows;

// opened with no access rights at all, the property query needs none, so no admin and no read of the disk itself
internal static class StorageSerials
{
    private const int MaxDrives = 16;

    // the storage bus types that are plugged in and out or not a real disk: usb, sd, mmc, virtual, file backed, spaces
    private static readonly HashSet<uint> SkipBus = new() { 7, 12, 13, 14, 15, 16 };

    public static List<string> Read()
    {
        var serials = new List<string>();
        // StorageDeviceProperty, PropertyStandardQuery, then the 1 byte AdditionalParameters padded out
        var query = new byte[12];
        var output = new byte[1024];
        for (int drive = 0; drive < MaxDrives; drive++)
        {
            using var handle = WindowsNative.CreateFileW(@"\\.\PhysicalDrive" + drive, 0, WindowsNative.ShareReadWrite,
                IntPtr.Zero, WindowsNative.OpenExisting, 0, IntPtr.Zero);
            if (handle.IsInvalid)
                continue;
            if (!WindowsNative.DeviceIoControl(handle, WindowsNative.IoctlStorageQueryProperty, query, query.Length,
                    output, output.Length, out int returned, IntPtr.Zero) || returned < 36)
                continue;
            bool removable = output[10] != 0;
            uint serialOffset = BitConverter.ToUInt32(output, 24);
            uint bus = BitConverter.ToUInt32(output, 28);
            if (removable || SkipBus.Contains(bus) || serialOffset == 0 || serialOffset >= returned)
                continue;
            int end = Array.IndexOf(output, (byte)0, (int)serialOffset, returned - (int)serialOffset);
            if (end < 0)
                end = returned;
            var serial = Encoding.ASCII.GetString(output, (int)serialOffset, end - (int)serialOffset);
            if (serial.Trim().Length > 0)
                serials.Add(serial);
        }
        return serials;
    }
}
