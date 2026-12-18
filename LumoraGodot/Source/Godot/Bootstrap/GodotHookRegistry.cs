// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;
using Lumora.Core.Assets;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Source.Godot.Bootstrap;

public static class GodotHookRegistry
{
    public static void IdentifyDevice()
    {
        Lumora.Core.Engine.CurrentPlatform = global::Godot.OS.GetName() switch
        {
            "Android" => Lumora.Core.Platform.Android,
            "Windows" or "UWP" => Lumora.Core.Platform.Windows,
            "Linux" or "FreeBSD" or "NetBSD" or "OpenBSD" or "BSD" => Lumora.Core.Platform.Linux,
            _ => Lumora.Core.Platform.Other,
        };
        Lumora.Core.Engine.IsHandheld = AndroidDeviceMode.IsPhone;
        Lumora.Core.Engine.IsSteamFrameStandalone = HeadsetDeviceMode.IsSteamFrame;
    }

    public static void RegisterAll()
    {
        IdentifyDevice();
        var hookAssembly = typeof(Lumora.Godot.Hooks.SlotHook).Assembly;

        int componentHooks = World.HookTypes.RegisterFromAssembly(hookAssembly);
        int assetHooks = AssetHookRegistry.RegisterFromAssembly(hookAssembly);

        if (HeadsetDeviceMode.IsSteamFrame)
            LumoraLogger.Log($"Device: Steam Frame standalone (Linux), renderer='{(global::Godot.RenderingServer.GetCurrentRenderingMethod())}'");

        var formats = Lumora.Godot.Hooks.TextureAssetHook.QueryDeviceFormats();
        Lumora.Core.Assets.TextureGpuCache.CompressionTag = Lumora.Godot.Hooks.TextureAssetHook.CompressionTag();
        Lumora.Core.Assets.TextureGpuCache.BlockWriter = Lumora.Godot.Hooks.TextureAssetHook.WriteBlockCache;
        Lumora.Godot.Hooks.MeshLodCache.RegisterSealing();
        Lumora.Godot.Hooks.TextureAssetHook.RegisterCacheFormat();
        Lumora.Godot.Hooks.MeshLodCache.RegisterFormat();
        Lumora.Godot.Hooks.GpuTextureVariants.Install();
        Lumora.Godot.Hooks.ComputePhysics.Install();

        LumoraLogger.Log($"GodotHookRegistry: registered {componentHooks} component hooks, {assetHooks} asset hooks via reflection "
            + $"(texture formats: {formats}, cache tag: {Lumora.Core.Assets.TextureGpuCache.CompressionTag})");
    }
}
