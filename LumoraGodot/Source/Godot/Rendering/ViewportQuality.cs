// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Godot;
using Lumora.Core;
using Lumora.Source.Godot.Bootstrap;

namespace Lumora.Source.Godot.Rendering;

public static class ViewportQuality
{
    // these multiply the runtimes recommended eye size which already has lens correction and the users runtime
    // resolution in it
    // 2x silently quadruples the pixel count on desktop, fuck that
    private const float DesktopXrRenderTargetMultiplier = 1.2f;
    // standalone eye-buffer density as measured on-device, don't stack viewport scaling on it
    private const float StandaloneXrRenderTargetMultiplier = 1.3f;
    // runtimes recommended size is already the panel, desktop VR titles run it at 1.0-1.2x with 4x MSAA
    // 1.5x is 2.25x the pixels, with 8x MSAA and FXAA a 3080 Ti held 40-50 fps in a near-empty home. shite -xlinka
    private const float DesktopXrSupersampleScale = 1.0f;
    // no supersampling, the swapchain itself is bigger with the multiplier above. both costs double for a downsample
    // the compositor undoes anyway -xlinka
    private const float StandaloneXrSupersampleScale = 1.0f;

    // Steam Frame uses its runtime-recommended eye size without the Pico 1.3 multiplier. Pimax already includes its Render Quality setting, so skip the additional desktop multiplier. - xlinka
    internal static float DefaultRenderTargetMultiplier => HeadsetDeviceMode.IsSteamFrame ? 1.0f
        : AndroidDeviceMode.IsHeadset ? StandaloneXrRenderTargetMultiplier
        : Lumora.Source.Godot.Bootstrap.OpenXRRuntimeReport.ActiveKind == Lumora.Source.Godot.Bootstrap.OpenXRRuntimeReport.RuntimeKind.Pimax ? 1.0f
        : DesktopXrRenderTargetMultiplier;

    // true when the running session got taken down to change the multiplier, wait till its actually gone before
    // calling Initialize() again
    public static bool ConfigureOpenXRBeforeInitialize(OpenXRInterface? xrInterface, Action<string>? log = null)
    {
        if (xrInterface == null)
            return false;

        var multiplier = DefaultRenderTargetMultiplier;

        if (xrInterface.IsInitialized())
        {
            // restarting Android OpenXR leaves the old session focused, apply resolution changes to the running session - xlinka
            return false;
        }

        xrInterface.RenderTargetSizeMultiplier = multiplier;
        log?.Invoke($"OpenXR quality: render target multiplier set to {multiplier:0.##} before initialization.");
        return false;
    }

    public static void ConfigureOpenXRAfterInitialize(OpenXRInterface? xrInterface, Viewport? viewport, Action<string>? log = null)
    {
        if (xrInterface == null || !xrInterface.IsInitialized())
        {
            log?.Invoke("OpenXR quality: skipped because OpenXR is not initialized.");
            return;
        }

        ApplyXrViewportDefaults(viewport);

        // Godot 4.7-dev4 can grow a running eye swapchain. Pico 4 measurements at 72 Hz/MSAA 2x: 1.3x took 13.3 ms; 1.4x took 14–18 ms. - xlinka
        if (HeadsetDeviceMode.IsHeadset)
        {
            float mult = DefaultRenderTargetMultiplier;
            if (System.Math.Abs(xrInterface.RenderTargetSizeMultiplier - mult) > 0.001f)
            {
                var before = xrInterface.GetRenderTargetSize();
                xrInterface.RenderTargetSizeMultiplier = mult;
                var after = xrInterface.GetRenderTargetSize();
                log?.Invoke($"OpenXR quality: render target multiplier {mult:0.##} applied; eye buffer {before.X:0}x{before.Y:0} -> {after.X:0}x{after.Y:0}");
            }
        }

        if (xrInterface == null)
            return;

        try
        {
            // Pico 4 foveation level 1 showed no GPU savings; level 2 blurred edges. Leave VRS strength alone here: Godot rejects values below 0.1. - xlinka
            xrInterface.FoveationDynamic = false;
            xrInterface.FoveationLevel = 0;
            xrInterface.FoveationWithSubsampledImages = false;
            ApplyFoveation(viewport, xrInterface);
        }
        catch (Exception ex)
        {
            log?.Invoke($"OpenXR quality: foveation/VRS override skipped ({ex.Message}).");
        }

        if (viewport is not SubViewport subViewport)
            return;

        try
        {
            var targetSize = xrInterface.GetRenderTargetSize();
            var width = Math.Max(1, (int)Math.Ceiling(targetSize.X));
            var height = Math.Max(1, (int)Math.Ceiling(targetSize.Y));
            var size = new Vector2I(width, height);

            if (subViewport.Size != size)
            {
                subViewport.Size = size;
                log?.Invoke($"OpenXR quality: XR viewport resized to {width}x{height}.");
            }
        }
        catch (Exception ex)
        {
            log?.Invoke($"OpenXR quality: render target size query skipped ({ex.Message}).");
        }
    }

    public static void ApplyXrViewportDefaults(Viewport? viewport)
    {
        if (viewport == null)
            return;

        try
        {
            bool standalone = HeadsetDeviceMode.IsHeadset;
            viewport.Scaling3DMode = Viewport.Scaling3DModeEnum.Bilinear;
            viewport.Scaling3DScale = standalone ? StandaloneXrSupersampleScale : DesktopXrSupersampleScale;
            viewport.FsrSharpness = 1.0f;
            // Scaled mobile buffers lose the cheap 4x MSAA path, so use 2x without full-resolution FXAA. PC headsets may override the 2x default in settings. - xlinka
            // Keep debanding for headset sky gradients. - xlinka
            ApplyHeadsetAntiAliasing(viewport);
            viewport.UseTaa = false;
            viewport.UseDebanding = true;
            viewport.TextureMipmapBias = 0f;
            viewport.AnisotropicFilteringLevel = standalone
                ? Viewport.AnisotropicFiltering.Anisotropy4X
                : Viewport.AnisotropicFiltering.Anisotropy16X;
            // same setting as the desktop window, the headset viewport is a separate one and would sit at the project
            // default otherwise
            viewport.MeshLodThreshold = EngineSettings.MeshLodThreshold;
            ApplyFoveation(viewport, null);

            if (standalone)
            {
                RenderingServer.DirectionalShadowAtlasSetSize(2048, true);
                RenderingServer.DirectionalSoftShadowFilterSetQuality(RenderingServer.ShadowQuality.Hard);
                RenderingServer.PositionalSoftShadowFilterSetQuality(RenderingServer.ShadowQuality.Hard);
                viewport.PositionalShadowAtlasSize = 1024;
                Lumora.Core.Logging.Logger.Debug("OpenXR quality: standalone shadows set to hard, directional atlas 2048, positional atlas 1024.");

            }
        }
        catch (Exception ex)
        {
            GD.PushWarning($"OpenXR quality: viewport defaults skipped ({ex.Message}).");
        }
    }

    public static void ApplyRenderScale(Viewport viewport, float scale)
    {
        if (viewport == null)
            return;

        viewport.Scaling3DMode = Viewport.Scaling3DModeEnum.Bilinear;
        viewport.Scaling3DScale = scale;
    }

    // the window is only a preview while a headset is on and at the monitor's own size it eats 2.4-3.7 ms of every
    // two-eye frame, so hold it to about 720p worth of pixels and upscale -xlinka
    private const float DesktopMirrorPixelBudget = 1280f * 720f;

    public static void ApplyDesktopMirrorDefaults(Viewport viewport)
    {
        // msaa not post aa, post aa blurs small world-space ui lettering to shit, msaa keeps the msdf text edges
        var size = viewport.GetVisibleRect().Size;
        float pixels = System.Math.Max(1f, size.X * size.Y);
        float scale = System.Math.Clamp(System.MathF.Sqrt(DesktopMirrorPixelBudget / pixels), 0.25f, 1f);
        viewport.Scaling3DMode = scale < 0.999f ? Viewport.Scaling3DModeEnum.Fsr : Viewport.Scaling3DModeEnum.Bilinear;
        viewport.Scaling3DScale = scale;
        viewport.Msaa3D = Viewport.Msaa.Msaa2X;
        viewport.ScreenSpaceAA = Viewport.ScreenSpaceAAEnum.Disabled;
        viewport.UseTaa = false;
    }

    public static void ApplyAntiAliasing(Viewport viewport, int mode)
    {
        if (viewport == null)
            return;

        mode = EngineSettings.SnapAntiAliasing(mode);
        // clear the previous algorithm too, not only enable the new one
        viewport.UseTaa = false;
        viewport.ScreenSpaceAA = mode == 1 ? Viewport.ScreenSpaceAAEnum.Fxaa : Viewport.ScreenSpaceAAEnum.Disabled;
        viewport.Msaa3D = mode switch
        {
            2 => Viewport.Msaa.Msaa2X,
            4 => Viewport.Msaa.Msaa4X,
            8 => Viewport.Msaa.Msaa8X,
            _ => Viewport.Msaa.Disabled,
        };
    }

    public static void ApplyHeadsetQuality(Viewport? viewport, OpenXRInterface? xrInterface)
    {
        if (viewport == null)
            return;
        ApplyHeadsetAntiAliasing(viewport);
        ApplyFoveation(viewport, xrInterface);
    }

    // the eyes' anti-aliasing. standalone stays at 2x, its tiled gpu resolves that inside the pass for next to nothing.
    // only written when it differs, a write on a live headset remakes the eye buffers -xlinka
    private static void ApplyHeadsetAntiAliasing(Viewport viewport)
    {
        int mode = HeadsetDeviceMode.IsHeadset ? 2 : EngineSettings.HeadsetAntiAliasing;
        var msaa = mode switch
        {
            2 => Viewport.Msaa.Msaa2X,
            4 => Viewport.Msaa.Msaa4X,
            8 => Viewport.Msaa.Msaa8X,
            _ => Viewport.Msaa.Disabled,
        };
        var screenAa = mode == 1 ? Viewport.ScreenSpaceAAEnum.Fxaa : Viewport.ScreenSpaceAAEnum.Disabled;
        if (viewport.Msaa3D != msaa)
            viewport.Msaa3D = msaa;
        if (viewport.ScreenSpaceAA != screenAa)
            viewport.ScreenSpaceAA = screenAa;
    }

    // opt-in PC foveation requires VRS, unsupported cards keep full rate - xlinka
    // radius is a percentage of the eye, strength controls the falloff - xlinka
    private static void ApplyFoveation(Viewport? viewport, OpenXRInterface? xrInterface)
    {
        if (viewport == null)
            return;
        int level = HeadsetDeviceMode.IsHeadset ? 0 : EngineSettings.FoveatedRendering;
        if (level > 0 && xrInterface != null)
        {
            (float radius, float strength) = level switch
            {
                1 => (40f, 0.5f),
                2 => (30f, 1.0f),
                _ => (20f, 1.6f),
            };
            if (System.Math.Abs(xrInterface.VrsMinRadius - radius) > 0.01f)
                xrInterface.VrsMinRadius = radius;
            if (System.Math.Abs(xrInterface.VrsStrength - strength) > 0.01f)
                xrInterface.VrsStrength = strength;
        }
        var mode = level > 0 ? Viewport.VrsModeEnum.XR : Viewport.VrsModeEnum.Disabled;
        var update = level > 0 ? Viewport.VrsUpdateModeEnum.Always : Viewport.VrsUpdateModeEnum.Disabled;
        if (viewport.VrsMode != mode)
            viewport.VrsMode = mode;
        if (viewport.VrsUpdateMode != update)
            viewport.VrsUpdateMode = update;
    }
}
