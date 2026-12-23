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

    // a server has no eyes: slots, colliders, bodies and joints only. nothing that draws, uploads a picture or a mesh
    // or builds a material gets a hook there, the data model and every asset address stay as they are - xlinka
    private static readonly System.Type[] ServerHooks =
    {
        typeof(Lumora.Godot.Hooks.SlotHook),
        typeof(Lumora.Godot.Hooks.PhysicsColliderHook),
        typeof(Lumora.Godot.Hooks.RigidBodyHook),
        typeof(Lumora.Godot.Hooks.CharacterControllerHook),
        typeof(Lumora.Godot.Hooks.PhysicsJointHook),
        typeof(Lumora.Godot.Hooks.RagdollHook),
        typeof(Lumora.Godot.Hooks.RespawnPlaneHook),
    };

    public static bool ServerKeeps(System.Type hook) => System.Array.IndexOf(ServerHooks, hook) >= 0;

    public static void RegisterAll()
    {
        IdentifyDevice();
        var hookAssembly = typeof(Lumora.Godot.Hooks.SlotHook).Assembly;
        bool server = Lumora.Core.Engine.IsDedicatedServer;
        System.Func<System.Type, bool>? keep = server ? ServerKeeps : null;

        int componentHooks = World.HookTypes.RegisterFromAssembly(hookAssembly, keep);
        int assetHooks = AssetHookRegistry.RegisterFromAssembly(hookAssembly, keep);
        if (server)
        {
            LumoraLogger.Log($"GodotHookRegistry: server, {componentHooks} hooks for slots and physics, nothing that draws");
            return;
        }

        if (HeadsetDeviceMode.IsSteamFrame)
            LumoraLogger.Log($"Device: Steam Frame standalone (Linux), renderer='{(global::Godot.RenderingServer.GetCurrentRenderingMethod())}'");

        var formats = Lumora.Godot.Hooks.TextureAssetHook.QueryDeviceFormats();
        Lumora.Core.Assets.TextureGpuCache.CompressionTag = Lumora.Godot.Hooks.TextureAssetHook.CompressionTag();
        Lumora.Core.Assets.TextureGpuCache.BlockWriter = Lumora.Godot.Hooks.TextureAssetHook.WriteBlockCache;
        Lumora.Core.Assets.TextureGpuCache.Family = Lumora.Godot.Hooks.TextureAssetHook.ReadyCopyFamily();
        Lumora.Godot.Hooks.MeshLodCache.RegisterSealing();
        Lumora.Godot.Hooks.TextureAssetHook.RegisterCacheFormat();
        Lumora.Godot.Hooks.MeshLodCache.RegisterFormat();
        Lumora.Godot.Hooks.GpuTextureVariants.Install();
        Lumora.Godot.Hooks.ComputePhysics.Install();

        LumoraLogger.Log($"GodotHookRegistry: registered {componentHooks} component hooks, {assetHooks} asset hooks via reflection "
            + $"(texture formats: {formats}, cache tag: {Lumora.Core.Assets.TextureGpuCache.CompressionTag})");
    }
}
