// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core;

namespace Lumora.Fluids;

// Android and standalone Frame are view only because simulation exceeds their GPU budget - xlinka
// load all types anyway so every peer computes the same protocol hash - xlinka
public static class FluidPlatform
{
    public const string ForwardPlus = "forward_plus";
    public const string Mobile = "mobile";
    public const string Compatibility = "gl_compatibility";

    public static bool Reported { get; private set; }

    // bumped by every Report. anything that picked by renderer before the report, like a material picking its Mobile
    // shader, compares its copy or listens to Changed and picks again
    public static int Version { get; private set; }

    public static event Action? Changed;

    public static string RenderingMethod { get; private set; } = string.Empty;

    public static bool HasRenderingDevice { get; private set; }

    public static bool IsMobileRenderer => RenderingMethod == Mobile;

    public static bool SimulationAllowed => !Engine.IsMobilePlatform && !Engine.IsSteamFrameStandalone;

    // status line reason simulation is off here, empty when allowed
    public static string StandaloneReason => Engine.IsSteamFrameStandalone ? "Frame" : Engine.IsMobilePlatform ? "Android" : string.Empty;

    public static string RendererName => RenderingMethod switch
    {
        ForwardPlus => "Forward+",
        Mobile => "Mobile",
        Compatibility => "Compatibility",
        "" => "no renderer",
        _ => RenderingMethod,
    };

    public static void Report(string renderingMethod, bool hasRenderingDevice)
    {
        RenderingMethod = renderingMethod ?? string.Empty;
        HasRenderingDevice = hasRenderingDevice;
        Reported = true;
        Version++;
        Changed?.Invoke();
    }
}
