// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core;

public static class GraphicsPolicy
{
    // the machine drawing the scene, not a headset streaming from a PC - xlinka
    public static bool IsAndroid => Engine.CurrentPlatform == Platform.Android;
    public static bool AllowsScreenEffects => !IsAndroid;
    public static bool AllowsReflectionProbes => !IsAndroid;
    public static bool AllowsUpscaling => !IsAndroid;
    public static bool AllowsFoveation => !IsAndroid;
    public static bool UsesMobileShadows => IsAndroid;

    public static int MaxAntiAliasing => IsAndroid ? 2 : 8;
    public static int MaxTextureSize => IsAndroid ? 2048 : 0;
    public static float MaxRenderScale => IsAndroid ? (Engine.IsHandheld ? 1f : 1.3f) : SettingsCatalog.RenderScale.Max;
    public static float MinMeshLodThreshold => IsAndroid ? 2f : SettingsCatalog.MeshLodThreshold.Min;
    public static float MaxLodBias => IsAndroid ? 1f : SettingsCatalog.LodBias.Max;
    public static float MaxShadowDistanceScale => IsAndroid ? 1f : SettingsCatalog.ShadowDistanceScale.Max;

    public static int LimitAntiAliasing(int value) => IsAndroid ? System.Math.Min(value, MaxAntiAliasing) : value;
    public static int LimitTextureSize(int value)
        => IsAndroid && (value <= 0 || value > MaxTextureSize) ? MaxTextureSize : value;
    public static float LimitRenderScale(float value) => IsAndroid ? System.Math.Min(value, MaxRenderScale) : value;
    public static float LimitMeshLodThreshold(float value) => IsAndroid ? System.Math.Max(value, MinMeshLodThreshold) : value;
    public static float LimitLodBias(float value) => IsAndroid ? System.Math.Min(value, MaxLodBias) : value;
    public static float LimitShadowDistanceScale(float value) => IsAndroid ? System.Math.Min(value, MaxShadowDistanceScale) : value;
    public static int LimitShadowQuality(int value) => UsesMobileShadows ? 0 : value;
    public static int LimitShadowedLights(int value) => UsesMobileShadows ? 0 : value;

    // a phone already renders below panel resolution so its adaptive floor goes off that same base - xlinka
    public static float DynamicResolutionFloor(float floor, float panelScale)
        => IsAndroid && Engine.IsHandheld ? floor * panelScale : floor;

    // the frame rate adaptive resolution aims for, the lowest cap really holding frames back. vsync that waits for
    // the display holds them at its refresh, a limit above that is never reached and aiming at it only throws pixels
    // away -xlinka
    public static double DynamicResolutionTargetFps(int frameCap, double refreshHz, bool vsyncHolds)
    {
        double target = frameCap > 0 ? frameCap : refreshHz;
        if (vsyncHolds && refreshHz > 0.0 && refreshHz < target)
            target = refreshHz;
        return System.Math.Max(target, 30.0);
    }
}
