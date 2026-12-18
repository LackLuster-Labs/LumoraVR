// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using Lumora.Device.Shared;

namespace Lumora.Device.Linux;

// plain file reads, root is / natively and the Z: drive under a Windows build in a prefix, which is the only way
// that build sees the real machine. the dmi serials and the TPM device are root only on nearly every distro, they
// get read when they happen to be readable and skipped quietly otherwise - xlinka
internal static class LinuxReader
{
    private static readonly string[] DiskPrefixes = { "nvme-", "ata-" };

    public static void Read(DeviceReport report, string root)
    {
        DeviceReader.Timed(report, "machine-id", () =>
        {
            var id = Files.ReadFirstLine(Path.Combine(root, "etc", "machine-id"))
                ?? Files.ReadFirstLine(Path.Combine(root, "var", "lib", "dbus", "machine-id"));
            report.Add(DeviceKinds.MachineIdFile, id);
        });

        DeviceReader.Timed(report, "disks", () =>
        {
            foreach (var serial in DiskSerials(root))
                report.Add(DeviceKinds.DiskSerial, serial);
        });

        DeviceReader.Timed(report, "gpu", () =>
        {
            foreach (var uuid in GpuUuids.ReadProc(root))
                report.Add(DeviceKinds.GpuUuid, uuid);
        });

        DeviceReader.Timed(report, "dmi", () =>
        {
            var dmi = Path.Combine(root, "sys", "class", "dmi", "id");
            report.Add(DeviceKinds.SystemUuid, Files.ReadFirstLine(Path.Combine(dmi, "product_uuid")));
            report.Add(DeviceKinds.SystemSerial, Files.ReadFirstLine(Path.Combine(dmi, "product_serial")));
            report.Add(DeviceKinds.BoardSerial, Files.ReadFirstLine(Path.Combine(dmi, "board_serial")));
            if (Directory.Exists(Path.Combine(root, "sys", "class", "tpm", "tpm0")))
                report.Hint("tpm-present");
            report.Add(DeviceKinds.HardwareProfile, DeviceReader.Profile(Cpu(root),
                Files.ReadFirstLine(Path.Combine(dmi, "board_name")), Files.ReadFirstLine(Path.Combine(dmi, "product_name"))));
        });

        DeviceReader.Timed(report, "nic", () =>
        {
            foreach (var address in NetworkAdapters.ReadSysfs(root))
                report.Add(DeviceKinds.NetworkAdapter, address);
        });
    }

    // udev names fixed disks <bus>-<model>_<serial>, spaces already swapped for underscores, so the serial is past the
    // last one. partitions, wwn, eui and usb names are the same disks again or removable ones
    private static List<string> DiskSerials(string root)
    {
        var found = new List<string>();
        var dir = Path.Combine(root, "dev", "disk", "by-id");
        if (!Directory.Exists(dir))
            return found;
        foreach (var path in Directory.EnumerateFileSystemEntries(dir))
        {
            var name = Path.GetFileName(path);
            if (name.Contains("-part", StringComparison.Ordinal) || name.StartsWith("nvme-eui.", StringComparison.Ordinal)
                || name.StartsWith("nvme-nvme.", StringComparison.Ordinal))
                continue;
            bool fixedDisk = false;
            foreach (var prefix in DiskPrefixes)
                fixedDisk |= name.StartsWith(prefix, StringComparison.Ordinal);
            if (!fixedDisk)
                continue;
            int end = name.Length;
            int cut = name.LastIndexOf('_');
            // newer udev adds _1 style namespace names next to the plain one
            if (cut > 0 && cut == name.Length - 2 && char.IsDigit(name[^1]))
            {
                end = cut;
                cut = name.LastIndexOf('_', cut - 1);
            }
            if (cut > 0 && cut < end - 1)
                found.Add(name[(cut + 1)..end]);
        }
        return found;
    }

    private static string? Cpu(string root)
    {
        var text = Files.ReadAll(Path.Combine(root, "proc", "cpuinfo"));
        if (text == null)
            return null;
        foreach (var line in text.Split('\n'))
        {
            int colon = line.IndexOf(':');
            if (colon > 0 && line.AsSpan(0, colon).Trim().Equals("model name", StringComparison.Ordinal))
                return line[(colon + 1)..].Trim();
        }
        return null;
    }
}
