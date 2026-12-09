// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Runtime.InteropServices;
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

    // an HDR cube holds linear half floats. an LDR one comes as sRGB bytes and the toon cube slots sample with no
    // sRGB view, so they read those bytes as light and the cube comes out washed bright. LDR faces go linear here
    // into half floats instead, the light every sampler then reads, the sRGB hinted ones too since these formats have
    // no sRGB view to decode through
    // HDR goes BC6H where the chip and the build allow, all six or none since a cube holds one format. LDR goes up as
    // RGB9E5, four bytes a texel like the bytes it came as, since BC6H takes seconds a cube and an LDR cube never
    // waited for packing before. faces with alpha stay half floats, the toon cube blend reads alpha and neither
    // packed format keeps it -xlinka
    private static global::Godot.Collections.Array<Image> BuildImages(byte[][] faces, int size, bool mipmaps, bool hdr)
    {
        var images = new global::Godot.Collections.Array<Image>();
        for (int i = 0; i < 6; i++)
        {
            var data = hdr ? faces[i] : Linear(faces[i], size);
            var image = Image.CreateFromData(size, size, false, Image.Format.Rgbah, data);
            if (mipmaps)
                image.GenerateMipmaps();
            images.Add(image);
        }
        if (!hdr && HasAlpha(faces, size))
            return images;

        Func<Image, bool> pack = hdr ? TextureAssetHook.TryCompressHdr : ToRgb9e5;
        var packed = PackEach(images, pack);
        if (packed == null)
            return images;
        foreach (var image in images)
            image.Dispose();
        return packed;
    }

    private static bool ToRgb9e5(Image copy)
    {
        copy.Convert(Image.Format.Rgbe9995);
        return copy.GetFormat() == Image.Format.Rgbe9995;
    }

    private static global::Godot.Collections.Array<Image>? PackEach(global::Godot.Collections.Array<Image> images, Func<Image, bool> pack)
    {
        var packed = new global::Godot.Collections.Array<Image>();
        foreach (var image in images)
        {
            var copy = (Image)image.Duplicate();
            if (!pack(copy) || (packed.Count > 0 && copy.GetFormat() != packed[0].GetFormat()))
            {
                copy.Dispose();
                foreach (var done in packed)
                    done.Dispose();
                return null;
            }
            packed.Add(copy);
        }
        return packed;
    }

    private static readonly ushort[] SrgbHalf = HalfTable(srgb: true);
    private static readonly ushort[] UnitHalf = HalfTable(srgb: false);

    private static ushort[] HalfTable(bool srgb)
    {
        var table = new ushort[256];
        for (int i = 0; i < 256; i++)
        {
            float c = i / 255f;
            if (srgb)
                c = c <= 0.04045f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f);
            table[i] = BitConverter.HalfToUInt16Bits((Half)c);
        }
        return table;
    }

    // sRGB colour to linear half floats, alpha is linear already
    private static byte[] Linear(byte[] rgba, int size)
    {
        int count = size * size * 4;
        var half = new byte[count * 2];
        var target = MemoryMarshal.Cast<byte, ushort>(half.AsSpan());
        for (int i = 0; i < count; i += 4)
        {
            target[i] = SrgbHalf[rgba[i]];
            target[i + 1] = SrgbHalf[rgba[i + 1]];
            target[i + 2] = SrgbHalf[rgba[i + 2]];
            target[i + 3] = UnitHalf[rgba[i + 3]];
        }
        return half;
    }

    private static bool HasAlpha(byte[][] faces, int size)
    {
        int count = size * size * 4;
        foreach (var face in faces)
        {
            for (int i = 3; i < count; i += 4)
            {
                if (face[i] != 255)
                    return true;
            }
        }
        return false;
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
