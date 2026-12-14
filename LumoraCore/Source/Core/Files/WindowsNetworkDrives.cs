// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace Lumora.Core.Files;

// read only, nothing here maps, connects or remembers
// wine stubs bits of these and a stub fails like an absent server so every call ends in an empty result
public static class WindowsNetworkDrives
{
    private const int NoError = 0;
    private const int ErrorMoreData = 234;
    private const int ErrorNoMoreItems = 259;

    private const int ResourceRemembered = 3;
    private const int ResourceTypeDisk = 1;

    private const int ShareTypeMask = 0xFF;
    private const int ShareDisk = 0;
    private const uint ShareSpecial = 0x80000000;
    private const int MaxPreferredLength = -1;

    [DllImport("mpr.dll", CharSet = CharSet.Unicode, EntryPoint = "WNetGetConnectionW")]
    private static extern int WNetGetConnection(string localName, StringBuilder remoteName, ref int length);

    [DllImport("mpr.dll", CharSet = CharSet.Unicode, EntryPoint = "WNetOpenEnumW")]
    private static extern int WNetOpenEnum(int scope, int type, int usage, IntPtr resource, out IntPtr handle);

    [DllImport("mpr.dll", CharSet = CharSet.Unicode, EntryPoint = "WNetEnumResourceW")]
    private static extern int WNetEnumResource(IntPtr handle, ref int count, IntPtr buffer, ref int bufferSize);

    [DllImport("mpr.dll", EntryPoint = "WNetCloseEnum")]
    private static extern int WNetCloseEnum(IntPtr handle);

    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int NetShareEnum(string serverName, int level, out IntPtr buffer, int preferredMax, out int entriesRead, out int totalEntries, IntPtr resumeHandle);

    [DllImport("netapi32.dll")]
    private static extern int NetApiBufferFree(IntPtr buffer);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NetResource
    {
        public int Scope;
        public int Type;
        public int DisplayType;
        public int Usage;
        public string? LocalName;
        public string? RemoteName;
        public string? Comment;
        public string? Provider;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShareInfo1
    {
        public string Name;
        public uint Type;
        public string Remark;
    }

    public static string? TargetOf(string letter)
    {
        if (!OperatingSystem.IsWindows())
            return null;
        try
        {
            int length = 512;
            var remote = new StringBuilder(length);
            return WNetGetConnection(letter, remote, ref length) == NoError ? remote.ToString() : null;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    public static List<(string Letter, string Target)> Remembered()
    {
        var found = new List<(string, string)>();
        if (!OperatingSystem.IsWindows())
            return found;
        IntPtr handle = IntPtr.Zero;
        IntPtr buffer = IntPtr.Zero;
        try
        {
            if (WNetOpenEnum(ResourceRemembered, ResourceTypeDisk, 0, IntPtr.Zero, out handle) != NoError)
                return found;
            int size = 16 * 1024;
            buffer = Marshal.AllocHGlobal(size);
            int stride = Marshal.SizeOf<NetResource>();
            while (true)
            {
                int count = -1;
                int room = size;
                int result = WNetEnumResource(handle, ref count, buffer, ref room);
                if (result == ErrorNoMoreItems || (result != NoError && result != ErrorMoreData))
                    break;
                if (result == ErrorMoreData)
                {
                    Marshal.FreeHGlobal(buffer);
                    buffer = IntPtr.Zero;
                    size = room;
                    buffer = Marshal.AllocHGlobal(size);
                    continue;
                }
                for (int i = 0; i < count; i++)
                {
                    var resource = Marshal.PtrToStructure<NetResource>(buffer + i * stride);
                    if (!string.IsNullOrEmpty(resource.LocalName) && !string.IsNullOrEmpty(resource.RemoteName))
                        found.Add((resource.LocalName!.TrimEnd('\\'), resource.RemoteName!));
                }
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
        }
        finally
        {
            if (buffer != IntPtr.Zero)
                Marshal.FreeHGlobal(buffer);
            if (handle != IntPtr.Zero)
            {
                try { WNetCloseEnum(handle); }
                catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { }
            }
        }
        return found;
    }

    public static List<string> SharesOn(string server)
    {
        var shares = new List<string>();
        if (!OperatingSystem.IsWindows())
            return shares;
        IntPtr buffer = IntPtr.Zero;
        try
        {
            int result = NetShareEnum(server, 1, out buffer, MaxPreferredLength, out int read, out _, IntPtr.Zero);
            if (result != NoError && result != ErrorMoreData)
                throw new System.IO.IOException($"The server {server} did not list its shares (error {result}).");
            int stride = Marshal.SizeOf<ShareInfo1>();
            for (int i = 0; i < read; i++)
            {
                var share = Marshal.PtrToStructure<ShareInfo1>(buffer + i * stride);
                if ((share.Type & ShareTypeMask) == ShareDisk && (share.Type & ShareSpecial) == 0 && !string.IsNullOrEmpty(share.Name))
                    shares.Add(share.Name);
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            throw new System.IO.IOException("Listing a server's shares isn't available here. Type the share too.");
        }
        finally
        {
            if (buffer != IntPtr.Zero)
            {
                try { NetApiBufferFree(buffer); }
                catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { }
            }
        }
        return shares;
    }
}
