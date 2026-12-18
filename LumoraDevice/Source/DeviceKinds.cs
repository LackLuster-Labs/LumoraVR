// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Device;

// wire names, the server keys its weights on them. never rename one, add a new name instead
public static class DeviceKinds
{
    public const string TpmEndorsement = "tpm-ek";
    public const string SystemUuid = "smbios-uuid";
    public const string SystemSerial = "system-serial";
    public const string BoardSerial = "board-serial";
    public const string DiskSerial = "disk-serial";
    public const string GpuUuid = "gpu-uuid";
    public const string MacSerial = "mac-serial";
    public const string AndroidId = "android-id";

    public const string MachineGuid = "machine-guid";
    public const string MachineIdFile = "machine-id";
    public const string MachineKey = "machine-key";
    public const string NetworkAdapter = "nic";
    public const string OsInstall = "os-install";
    public const string HardwareProfile = "hw-profile";

    public const string Windows = "windows";
    public const string Linux = "linux";
    public const string MacOs = "macos";
    public const string Android = "android";
    public const string Wine = "wine";
}
