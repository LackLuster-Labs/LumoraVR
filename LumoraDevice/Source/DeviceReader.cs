// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using Lumora.Device.Linux;
using Lumora.Device.Shared;
using Lumora.Device.Windows;

namespace Lumora.Device;

// blocking, tens to hundreds of ms on a slow TPM, so call it off the main thread. every reader is on its own,
// one that throws costs its own rows and nothing else
public static class DeviceReader
{
    public static DeviceReport Read(string platform, IEnumerable<KeyValuePair<string, string?>>? extra = null, bool tpm = true)
    {
        var report = new DeviceReport(platform);
        var total = Stopwatch.StartNew();
        if (extra != null)
        {
            foreach (var (kind, raw) in extra)
                report.Add(kind, raw);
        }

        switch (platform)
        {
            case DeviceKinds.Windows:
                if (OperatingSystem.IsWindows())
                    WindowsReader.Read(report, wine: false, tpm);
                break;
            case DeviceKinds.Wine:
                if (OperatingSystem.IsWindows())
                    WindowsReader.Read(report, wine: true, tpm: false);
                LinuxReader.Read(report, "Z:" + System.IO.Path.DirectorySeparatorChar);
                break;
            case DeviceKinds.Linux:
                LinuxReader.Read(report, "/");
                break;
            case DeviceKinds.MacOs:
                Timed(report, "nic", () =>
                {
                    foreach (var address in NetworkAdapters.Read())
                        report.Add(DeviceKinds.NetworkAdapter, address);
                });
                break;
        }

        report.TotalMs = total.Elapsed.TotalMilliseconds;
        return report;
    }

    internal static void Timed(DeviceReport report, string name, Action read)
    {
        var watch = Stopwatch.StartNew();
        try
        {
            read();
        }
        catch (Exception)
        {
            // nothing from this reader, the rest still go
        }
        report.Timings[name] = watch.Elapsed.TotalMilliseconds;
    }

    // cpu, board, product and memory rounded to 4 GB so a driver reserving a bit more doesnt move it
    public static string? Profile(string? cpu, string? board, string? product)
    {
        long bytes = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        long gigabytes = (bytes + (2L << 30)) / (4L << 30) * 4;
        if (string.IsNullOrWhiteSpace(cpu) && string.IsNullOrWhiteSpace(board) && string.IsNullOrWhiteSpace(product))
            return null;
        return string.Join("|", cpu ?? "", board ?? "", product ?? "", gigabytes.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }
}
