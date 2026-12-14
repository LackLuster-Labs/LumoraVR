// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Assets;

public class RenderTexture : TextureAsset
{
    public bool RenderEnabled { get; private set; } = true;
    public int RenderWidth { get; private set; } = 1024;
    public int RenderHeight { get; private set; } = 1024;
    public int CullMask { get; private set; }
    public color ClearColor { get; private set; } = new color(0f, 0f, 0f, 0f);
    public float3 CameraPosition { get; private set; }
    public floatQ CameraRotation { get; private set; } = floatQ.Identity;
    public float OrthographicSize { get; private set; } = 1f;

    public void Configure(
        int width,
        int height,
        int cullMask,
        color clearColor,
        float3 cameraPosition,
        floatQ cameraRotation,
        float orthographicSize)
    {
        RenderWidth = width < 1 ? 1 : width;
        RenderHeight = height < 1 ? 1 : height;
        CullMask = cullMask;
        ClearColor = clearColor;
        CameraPosition = cameraPosition;
        CameraRotation = cameraRotation;
        OrthographicSize = orthographicSize <= 0f ? 1f : orthographicSize;
        Version++;

        var hook = Hook as IRenderTextureAssetHook;
        hook?.Configure(
            RenderWidth, RenderHeight, CullMask, ClearColor,
            CameraPosition, CameraRotation, OrthographicSize);
        if (CameraOverride.HasValue)
            hook?.SetCameraOverride(CameraOverride);
    }

    // retain camera parameters before the hook exists and reapply them in Configure - xlinka
    public RenderCameraParameters? CameraOverride { get; private set; }

    public void SetCameraOverride(RenderCameraParameters? parameters)
    {
        CameraOverride = parameters;
        (Hook as IRenderTextureAssetHook)?.SetCameraOverride(parameters);
    }

    // paused, the viewport and its texture stay alive so consumers keep a valid if stale image
    public void SetRenderEnabled(bool enabled)
    {
        if (RenderEnabled == enabled) return;
        RenderEnabled = enabled;
        (Hook as IRenderTextureAssetHook)?.SetRenderEnabled(enabled);
    }

    // next frame it renders, as an image. null with no renderer behind it
    public System.Threading.Tasks.Task<byte[]?> CaptureAsync(ImageEncoding encoding, float quality)
        => Hook is IRenderTextureAssetHook hook ? hook.CaptureAsync(encoding, quality) : System.Threading.Tasks.Task.FromResult<byte[]?>(null);

    public System.Threading.Tasks.Task<PixelFrame?> CaptureRawAsync()
        => Hook is IRenderTextureAssetHook hook ? hook.CaptureRawAsync() : System.Threading.Tasks.Task.FromResult<PixelFrame?>(null);

    public void RequestRender()
    {
        if (!RenderEnabled) return;
        (Hook as IRenderTextureAssetHook)?.RequestRender();
    }
}
