// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Runtime.Versioning;
using Lumora.Device.Shared;
using Microsoft.Win32;

namespace Lumora.Device.Windows;

[SupportedOSPlatform("windows")]
internal static class WindowsReader
{
    public static void Read(DeviceReport report, bool wine, bool tpm)
    {
        SmbiosTable? table = null;
        DeviceReader.Timed(report, "smbios", () =>
        {
            table = SmbiosTable.Read();
            if (table == null)
                return;
            report.Add(DeviceKinds.SystemUuid, table.SystemUuid);
            report.Add(DeviceKinds.SystemSerial, table.SystemSerial);
            report.Add(DeviceKinds.BoardSerial, table.BoardSerial);
        });

        DeviceReader.Timed(report, "disks", () =>
        {
            foreach (var serial in StorageSerials.Read())
                report.Add(DeviceKinds.DiskSerial, serial);
        });

        if (tpm && !wine)
        {
            DeviceReader.Timed(report, "tpm", () =>
            {
                var modulus = TpmAttestationKey.ReadEndorsement(out _);
                if (modulus != null && report.Add(DeviceKinds.TpmEndorsement, TpmAttestationKey.EndorsementText(modulus)))
                    report.Hint("tpm");
            });
        }

        if (!wine)
        {
            DeviceReader.Timed(report, "gpu", () =>
            {
                foreach (var uuid in GpuUuids.Read())
                    report.Add(DeviceKinds.GpuUuid, uuid);
            });
            DeviceReader.Timed(report, "nic", () =>
            {
                foreach (var address in NetworkAdapters.Read())
                    report.Add(DeviceKinds.NetworkAdapter, address);
            });
        }

        DeviceReader.Timed(report, "registry", () =>
        {
            using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using (var crypto = machine.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography"))
                report.Add(DeviceKinds.MachineGuid, crypto?.GetValue("MachineGuid") as string);
            using (var version = machine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
            {
                if (version?.GetValue("InstallDate") is int installed && installed != 0)
                    report.Add(DeviceKinds.OsInstall, ((uint)installed).ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
            string? cpu;
            using (var processor = machine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0"))
                cpu = processor?.GetValue("ProcessorNameString") as string;
            report.Add(DeviceKinds.HardwareProfile, DeviceReader.Profile(cpu, table?.BoardProduct, table?.SystemProduct));
        });
    }
}
