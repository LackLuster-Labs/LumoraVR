// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Runtime.InteropServices;
using Godot;

namespace Lumora.Godot.Debug;

// card memory = largest device-local heap, read from the driver once
// zero for a non-vulkan renderer or a driver that returns fuck all -xlinka
internal static class GraphicsCardMemory
{
    private const int DeviceLocal = 0x1;
    private const int MaxHeaps = 16;
    // driver struct: a count and 32 memory types of 8 bytes, then a count and 16 heaps of 16 bytes (size, flags)
    private const int CountOffset = 4 + 32 * 8;
    private const int HeapsOffset = CountOffset + 4;
    private const int HeapBytes = 16;
    private const int AnswerBytes = HeapsOffset + MaxHeaps * HeapBytes;

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void MemoryPropertiesCall(IntPtr physicalDevice, IntPtr properties);

    // render thread only cos from main the device returns nothing while it draws on its own thread
    public static long Total(RenderingDevice? rd)
    {
        IntPtr answer = IntPtr.Zero;
        try
        {
            if (rd == null || !string.Equals(RenderingServer.GetCurrentRenderingDriverName(), "vulkan", StringComparison.OrdinalIgnoreCase))
                return 0;
            ulong device = rd.GetDriverResource(RenderingDevice.DriverResource.PhysicalDevice, default, 0);
            if (device == 0 || !TryFind(out var ask))
                return 0;
            var call = Marshal.GetDelegateForFunctionPointer<MemoryPropertiesCall>(ask);
            answer = Marshal.AllocHGlobal(AnswerBytes);
            Marshal.Copy(new byte[AnswerBytes], 0, answer, AnswerBytes);
            call(new IntPtr((long)device), answer);
            int count = Math.Clamp(Marshal.ReadInt32(answer, CountOffset), 0, MaxHeaps);
            long largest = 0;
            for (int i = 0; i < count; i++)
            {
                long size = Marshal.ReadInt64(answer, HeapsOffset + i * HeapBytes);
                int flags = Marshal.ReadInt32(answer, HeapsOffset + i * HeapBytes + 8);
                if ((flags & DeviceLocal) != 0 && size > largest)
                    largest = size;
            }
            return largest;
        }
        catch (Exception)
        {
            return 0;
        }
        finally
        {
            if (answer != IntPtr.Zero)
                Marshal.FreeHGlobal(answer);
        }
    }

    private static bool TryFind(out IntPtr ask)
    {
        ask = IntPtr.Zero;
        string[] names = OperatingSystem.IsWindows() ? new[] { "vulkan-1.dll" }
            : OperatingSystem.IsAndroid() ? new[] { "libvulkan.so" }
            : new[] { "libvulkan.so.1", "libvulkan.so" };
        foreach (var name in names)
        {
            if (NativeLibrary.TryLoad(name, out var library) && NativeLibrary.TryGetExport(library, "vkGetPhysicalDeviceMemoryProperties", out ask))
                return true;
        }
        return false;
    }
}
