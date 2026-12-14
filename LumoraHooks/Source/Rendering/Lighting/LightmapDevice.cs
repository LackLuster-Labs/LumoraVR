// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using Godot;
using Lumora.Core.Assets;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Godot.Hooks;

internal static unsafe class LightmapDevice
{
    // runs while the assembly loads, nothing in here may touch godot yet so it only hands the delegates over - xlinka
#pragma warning disable CA2255
    [ModuleInitializer]
    internal static void Link()
    {
        LightmapAsset.BlockCompression = CanCompress;
        LightmapAsset.BakeVideoMemory = FreeForBake;
    }
#pragma warning restore CA2255

    private static readonly object Gate = new();
    private static bool? _compress;

    // not every build has the bc6h encoder, a 4x4 test block tells us, without it bakes store uncompressed - xlinka
    public static bool CanCompress()
    {
        lock (Gate)
        {
            if (_compress is { } known) return known;
            bool works = false;
            try
            {
                using var probe = Image.CreateEmpty(4, 4, false, Image.Format.Rgbh);
                probe.Fill(new Color(0.5f, 1.5f, 2.5f));
                works = probe.Compress(Image.CompressMode.Bptc, Image.CompressSource.Generic) == Error.Ok && probe.IsCompressed()
                    && probe.GetFormat() is Image.Format.BptcRgbfu or Image.Format.BptcRgbf;
            }
            catch (Exception e) { LumoraLogger.Warn($"BakedLighting: block compression test failed: {e.Message}"); }
            _compress = works;
            LumoraLogger.Log(works ? "BakedLighting: bakes are stored block compressed (BC6H)"
                : "BakedLighting: this build has no BC6H encoder, bakes are stored uncompressed");
            return works;
        }
    }

    private static bool? _blocks;

    // most phone chips cant sample bc6h and the stock android build has no decoder for godot to fall back on, so the
    // atlas is decoded on load there. main thread, godot asks the device - xlinka
    public static bool SamplesBlocks()
    {
        lock (Gate)
            if (_blocks is { } known) return known;
        bool works;
        try
        {
            const RenderingDevice.TextureUsageBits usage = RenderingDevice.TextureUsageBits.SamplingBit | RenderingDevice.TextureUsageBits.CanUpdateBit;
            works = RenderingServer.GetRenderingDevice() is { } device
                ? device.TextureIsFormatSupportedForUsage(RenderingDevice.DataFormat.Bc6HUfloatBlock, usage)
                    && device.TextureIsFormatSupportedForUsage(RenderingDevice.DataFormat.Bc6HSfloatBlock, usage)
                : RenderingServer.HasOsFeature("bptc");
        }
        catch (Exception e)
        {
            LumoraLogger.Warn($"BakedLighting: could not ask the graphics chip about BC6H: {e.Message}");
            works = false;
        }
        lock (Gate) _blocks ??= works;
        if (!works) LumoraLogger.Log("BakedLighting: this graphics chip cannot sample BC6H, baked lighting is decoded as it loads");
        return works;
    }

    private static ulong _physical;
    private static int _budget;
    private static delegate* unmanaged<ulong, void*, void> _memoryProperties2;
    private static delegate* unmanaged<ulong, byte*, uint*, byte*, int> _deviceExtensions;

    private static int _asking;

    // main thread, and only when the renderer is on vulkan. the device hands its handles out on the thread that draws,
    // with the render on its own thread the read goes over there and lands a frame later - xlinka
    public static void Remember()
    {
        if (_physical != 0) return;
        try
        {
            if (RenderingServer.GetCurrentRenderingDriverName() != "vulkan") return;
            if (RenderingServer.IsOnRenderThread())
                ReadPhysical();
            else if (Interlocked.CompareExchange(ref _asking, 1, 0) == 0)
                RenderingServer.CallOnRenderThread(Callable.From(ReadPhysical));
        }
        catch (Exception e) { LumoraLogger.Warn($"BakedLighting: could not read the graphics card's memory: {e.Message}"); }
    }

    // render thread
    private static void ReadPhysical()
    {
        try
        {
            if (_physical != 0 || RenderingServer.GetRenderingDevice() is not { } device) return;
            ulong handle = device.GetDriverResource(RenderingDevice.DriverResource.PhysicalDevice, default, 0);
            if (handle == 0 || !Load()) return;
            lock (Gate) _physical = handle;
        }
        catch (Exception e) { LumoraLogger.Warn($"BakedLighting: could not read the graphics card's memory: {e.Message}"); }
        finally { Volatile.Write(ref _asking, 0); }
    }

    private static bool Load()
    {
        if (_memoryProperties2 != null) return true;
        string name = OperatingSystem.IsWindows() ? "vulkan-1.dll" : OperatingSystem.IsMacOS() ? "libvulkan.1.dylib" : "libvulkan.so.1";
        if (!NativeLibrary.TryLoad(name, out var library)
            || !NativeLibrary.TryGetExport(library, "vkGetPhysicalDeviceMemoryProperties2", out var properties)
            || !NativeLibrary.TryGetExport(library, "vkEnumerateDeviceExtensionProperties", out var extensions)) return false;
        _memoryProperties2 = (delegate* unmanaged<ulong, void*, void>)properties;
        _deviceExtensions = (delegate* unmanaged<ulong, byte*, uint*, byte*, int>)extensions;
        return true;
    }

    private static bool HasBudget(ulong physical)
    {
        uint count = 0;
        if (_deviceExtensions(physical, null, &count, null) != 0 || count == 0 || count > 4096) return false;
        var list = new byte[count * 260];
        fixed (byte* at = list)
            if (_deviceExtensions(physical, null, &count, at) != 0) return false;
        var wanted = "VK_EXT_memory_budget"u8;
        for (int i = 0; i < count; i++)
        {
            var entry = list.AsSpan(i * 260, 256);
            int end = entry.IndexOf((byte)0);
            if (end >= 0 && entry[..end].SequenceEqual(wanted)) return true;
        }
        return false;
    }

    // device local budget less what we already use, 3/4 of the heap with no budget ext, 0 when unknown - xlinka
    public static long FreeForBake()
    {
        ulong physical;
        lock (Gate) physical = _physical;
        // nobody called Remember yet, on main it asks now. with the render on its own thread the answer comes a frame
        // later and this bake goes without a budget - xlinka
        if (physical == 0 && OS.GetThreadCallerId() == OS.GetMainThreadId())
        {
            Remember();
            lock (Gate) physical = _physical;
        }
        if (physical == 0 || _memoryProperties2 == null) return 0;
        try
        {
            if (_budget == 0)
            {
                _budget = HasBudget(physical) ? 1 : 2;
                if (_budget == 2) LumoraLogger.Log("BakedLighting: the graphics driver gives no memory budget, a bake may use three quarters of the card");
            }
            bool budget = _budget == 1;
            // VkPhysicalDeviceMemoryProperties2 with the budget chained on, offsets by hand from the spec - xlinka
            var props = stackalloc byte[536];
            var budgets = stackalloc byte[272];
            new Span<byte>(props, 536).Clear();
            new Span<byte>(budgets, 272).Clear();
            *(uint*)props = 1000059006;
            *(uint*)budgets = 1000237000;
            if (budget) *(void**)(props + 8) = budgets;
            _memoryProperties2(physical, props);
            uint heaps = System.Math.Min(*(uint*)(props + 16 + 260), 16u);
            long best = 0;
            for (int i = 0; i < heaps; i++)
            {
                ulong size = *(ulong*)(props + 16 + 264 + i * 16);
                uint flags = *(uint*)(props + 16 + 264 + i * 16 + 8);
                if ((flags & 1) == 0) continue;
                long free = budget
                    ? (long)*(ulong*)(budgets + 16 + i * 8) - (long)*(ulong*)(budgets + 144 + i * 8)
                    : (long)(size * 3 / 4);
                best = System.Math.Max(best, System.Math.Max(0, free));
            }
            return best;
        }
        catch (Exception e)
        {
            LumoraLogger.Warn($"BakedLighting: could not read the graphics card's memory: {e.Message}");
            return 0;
        }
    }
}
