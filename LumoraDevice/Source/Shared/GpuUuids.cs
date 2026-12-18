// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Lumora.Device.Shared;

// the driver's management library knows each card's uuid. looked up by export, no import table entry, so a
// machine without the driver just gets nothing instead of a load failure - xlinka
internal static unsafe class GpuUuids
{
    private const int UuidBuffer = 96;

    public static List<string> Read()
    {
        var found = new List<string>();
        if (!TryLoad(out var library))
            return found;
        try
        {
            if (!NativeLibrary.TryGetExport(library, "nvmlInit_v2", out var init)
                || !NativeLibrary.TryGetExport(library, "nvmlShutdown", out var shutdown)
                || !NativeLibrary.TryGetExport(library, "nvmlDeviceGetCount_v2", out var count)
                || !NativeLibrary.TryGetExport(library, "nvmlDeviceGetHandleByIndex_v2", out var byIndex)
                || !NativeLibrary.TryGetExport(library, "nvmlDeviceGetUUID", out var uuid))
                return found;

            if (((delegate* unmanaged<int>)init)() != 0)
                return found;
            try
            {
                uint devices = 0;
                if (((delegate* unmanaged<uint*, int>)count)(&devices) != 0)
                    return found;
                var buffer = stackalloc byte[UuidBuffer];
                for (uint i = 0; i < devices && i < 8; i++)
                {
                    IntPtr device = IntPtr.Zero;
                    if (((delegate* unmanaged<uint, IntPtr*, int>)byIndex)(i, &device) != 0)
                        continue;
                    if (((delegate* unmanaged<IntPtr, byte*, uint, int>)uuid)(device, buffer, UuidBuffer) != 0)
                        continue;
                    var span = new ReadOnlySpan<byte>(buffer, UuidBuffer);
                    int end = span.IndexOf((byte)0);
                    found.Add(Encoding.ASCII.GetString(span.Slice(0, end < 0 ? UuidBuffer : end)));
                }
            }
            finally
            {
                ((delegate* unmanaged<int>)shutdown)();
            }
        }
        catch (Exception)
        {
            // a driver that throws is a driver with no uuid for us
        }
        finally
        {
            NativeLibrary.Free(library);
        }
        return found;
    }

    private static bool TryLoad(out IntPtr library)
    {
        library = IntPtr.Zero;
        if (!OperatingSystem.IsWindows())
            return false;
        var system = Environment.GetFolderPath(Environment.SpecialFolder.System);
        var path = Path.Combine(system, "nvml.dll");
        return File.Exists(path) && NativeLibrary.TryLoad(path, out library);
    }

    // the same uuid the library gives, from the driver's proc files, no library needed
    public static List<string> ReadProc(string root)
    {
        var found = new List<string>();
        var dir = Path.Combine(root, "proc", "driver", "nvidia", "gpus");
        if (!Directory.Exists(dir))
            return found;
        foreach (var gpu in Directory.EnumerateDirectories(dir))
        {
            var info = Path.Combine(gpu, "information");
            if (!File.Exists(info))
                continue;
            foreach (var line in File.ReadLines(info))
            {
                int colon = line.IndexOf(':');
                if (colon > 0 && line.AsSpan(0, colon).Trim().Equals("GPU UUID", StringComparison.OrdinalIgnoreCase))
                    found.Add(line[(colon + 1)..].Trim());
            }
        }
        return found;
    }
}
