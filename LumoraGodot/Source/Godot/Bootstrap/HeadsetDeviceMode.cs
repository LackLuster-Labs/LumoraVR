// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using Godot;

namespace Lumora.Source.Godot.Bootstrap;

// the machine running Lumora, not a headset streaming from it. a Frame controller profile or SteamVR runtime name
// alone doesnt tell you where rendering happens
public static class HeadsetDeviceMode
{
    private static bool? _steamFrame;
    public static bool IsSteamFrame => _steamFrame ??= DetectSteamFrame();
    public static bool IsHeadset => AndroidDeviceMode.IsHeadset || IsSteamFrame;

    private static bool DetectSteamFrame()
    {
        if (!OS.HasFeature("linux")) return false;
        if (OS.HasFeature("steam_frame") || LaunchArgs.HasFlag("--steam-frame")) return true;
        if (IsFrameModel(OS.GetModelName())) return true;
        // godot can report a generic model on Linux, fucking useless. these files identify local hardware even with
        // an x86_64 build under FEX
        // process architecture isnt a device identifier
        foreach (var path in new[] { "/sys/firmware/devicetree/base/model", "/proc/device-tree/model", "/sys/class/dmi/id/product_name" })
        {
            try
            {
                using var reader = File.OpenText(path);
                char[] buffer = new char[256];
                if (IsFrameModel(new string(buffer, 0, reader.Read(buffer, 0, buffer.Length)))) return true;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        // board files can hide in Steams runtime container and Steam calls the Frame a Deck, bloody brilliant. model
        // reads GenericDevice
        // Frame renderer is Turnip Adreno through FEX, Deck is AMD, only the Frame is Qualcomm so the GPU decides -xlinka
        return IsFrameGpu(RenderingServer.GetVideoAdapterVendor()) || IsFrameGpu(RenderingServer.GetVideoAdapterName());
    }

    private static bool IsFrameGpu(string? gpu)
        => gpu?.Contains("Adreno", StringComparison.OrdinalIgnoreCase) == true
            || gpu?.Contains("Qualcomm", StringComparison.OrdinalIgnoreCase) == true;

    internal static bool IsFrameModel(string? model)
        => model?.Contains("Steam Frame", StringComparison.OrdinalIgnoreCase) == true
            || model?.Contains("SteamFrame", StringComparison.OrdinalIgnoreCase) == true;
}
