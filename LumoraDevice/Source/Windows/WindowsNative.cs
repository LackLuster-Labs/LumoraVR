// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Lumora.Device.Windows;

internal static class WindowsNative
{
    public const uint FirmwareRsmb = 0x52534D42;
    public const uint IoctlStorageQueryProperty = 0x002D1400;
    public const uint OpenExisting = 3;
    public const uint ShareReadWrite = 0x1 | 0x2;

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern uint GetSystemFirmwareTable(uint provider, uint tableId, byte[]? buffer, uint size);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint disposition,
        uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool DeviceIoControl(SafeFileHandle device, uint code, byte[] input, int inputSize, byte[] output,
        int outputSize, out int returned, IntPtr overlapped);

    public const string PlatformProvider = "Microsoft Platform Crypto Provider";
    public const int OverwriteKey = 0x80;
    public const int IdentityKeyUsage = 0x8;

    [DllImport("ncrypt.dll", CharSet = CharSet.Unicode)]
    public static extern int NCryptOpenStorageProvider(out IntPtr provider, string name, int flags);

    [DllImport("ncrypt.dll", CharSet = CharSet.Unicode)]
    public static extern int NCryptOpenKey(IntPtr provider, out IntPtr key, string name, int legacySpec, int flags);

    [DllImport("ncrypt.dll", CharSet = CharSet.Unicode)]
    public static extern int NCryptCreatePersistedKey(IntPtr provider, out IntPtr key, string algorithm, string name,
        int legacySpec, int flags);

    [DllImport("ncrypt.dll")]
    public static extern int NCryptFinalizeKey(IntPtr key, int flags);

    [DllImport("ncrypt.dll")]
    public static extern int NCryptDeleteKey(IntPtr key, int flags);

    [DllImport("ncrypt.dll")]
    public static extern int NCryptFreeObject(IntPtr handle);

    [DllImport("ncrypt.dll", CharSet = CharSet.Unicode)]
    public static extern int NCryptGetProperty(IntPtr handle, string property, byte[]? output, int size, out int result, int flags);

    [DllImport("ncrypt.dll", CharSet = CharSet.Unicode)]
    public static extern int NCryptSetProperty(IntPtr handle, string property, byte[] input, int size, int flags);

    public static byte[]? Property(IntPtr handle, string name)
    {
        if (NCryptGetProperty(handle, name, null, 0, out int size, 0) != 0 || size <= 0)
            return null;
        var buffer = new byte[size];
        if (NCryptGetProperty(handle, name, buffer, size, out size, 0) != 0)
            return null;
        if (size != buffer.Length)
            Array.Resize(ref buffer, size);
        return buffer;
    }
}
