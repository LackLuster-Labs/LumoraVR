// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Threading.Tasks;
using Godot;
using Lumora.Core;
using Lumora.Core.Assets;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Godot.Hooks;

[ImplementableHook(typeof(CubemapAsset))]
public class CubemapAssetHook : AssetHook, ICubemapAssetHook
{
    private Cubemap _cubemap = null!;
    private TaskCompletionSource<bool> _uploadTcs = null!;

    // null before the first upload completes
    public Cubemap GodotCubemap => _cubemap;

    public bool IsValid => _cubemap != null && GodotObject.IsInstanceValid(_cubemap);

    public void UploadCubemap(CubemapUploadRequest request)
    {
        var faces = request.Faces;
        if (faces == null || faces.Length != 6 || request.FaceSize < CubemapAsset.MinFaceSize)
            return;

        var tcs = NewUploadTcs();
        Task.Run(() =>
        {
            global::Godot.Collections.Array<Image> images = null!;
            try
            {
                images = BuildImages(faces, request.FaceSize, request.GenerateMipmaps, request.Hdr);
            }
            catch (Exception ex)
            {
                LumoraLogger.Error($"CubemapAssetHook: failed to prepare {request.FaceSize} px faces: {ex.Message}");
            }

            MainThreadWork.Post("cubemap build", () =>
            {
                try
                {
                    if (images != null)
                    {
                        Adopt(images);
                        request.Report?.Invoke(MeasureBytes(images));
                        foreach (var image in images)
                            image.Dispose();
                    }
                }
                catch (Exception ex)
                {
                    LumoraLogger.Error($"CubemapAssetHook: failed to build cubemap: {ex.Message}");
                }
                finally { tcs.TrySetResult(true); }
            });
        });
    }

    public Task WaitForUploadAsync() => _uploadTcs?.Task ?? Task.CompletedTask;

    private TaskCompletionSource<bool> NewUploadTcs()
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _uploadTcs = tcs;
        return tcs;
    }

    // half-float faces stay half-float, an HDR cube sampled through source_color has no sRGB view to decode through
    // so it reads as the linear light it holds
    private static global::Godot.Collections.Array<Image> BuildImages(byte[][] faces, int size, bool mipmaps, bool hdr)
    {
        var format = hdr ? Image.Format.Rgbah : Image.Format.Rgba8;
        var images = new global::Godot.Collections.Array<Image>();
        for (int i = 0; i < 6; i++)
        {
            var image = Image.CreateFromData(size, size, false, format, faces[i]);
            if (mipmaps)
                image.GenerateMipmaps();
            images.Add(image);
        }
        return images;
    }

    private void Adopt(global::Godot.Collections.Array<Image> images)
    {
        // cubemaps cant change size or format in place, bollocks, so replace the resource. whatever holds the old one
        // keeps a valid texture till it re-reads
        if (_cubemap != null && GodotObject.IsInstanceValid(_cubemap))
            _cubemap.Dispose();

        _cubemap = new Cubemap();
        _cubemap.CreateFromImages(images);
    }

    private static long MeasureBytes(global::Godot.Collections.Array<Image> images)
    {
        long total = 0;
        foreach (var image in images)
            total += image.GetDataSize();
        return total;
    }

    public override void Unload()
    {
        if (_cubemap != null && GodotObject.IsInstanceValid(_cubemap))
            _cubemap.Dispose();
        _cubemap = null!;
    }
}
