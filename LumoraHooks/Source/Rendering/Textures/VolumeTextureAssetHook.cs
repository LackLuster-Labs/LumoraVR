// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Threading.Tasks;
using Godot;
using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Math;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Godot.Hooks;

// the engine takes a 3D texture as one image a slice, every slice of a level before the next levels, levels halving
// to 1x1x1 when there are mips and no image carrying mips of its own. VolumeTexels already holds that chain so slices
// get cut off the world thread and only the build waits for the main one -xlinka
[ImplementableHook(typeof(VolumeTextureAsset))]
public sealed class VolumeTextureAssetHook : AssetHook, IVolumeTextureAssetHook
{
    private ImageTexture3D _texture = null!;
    private TaskCompletionSource<bool> _uploadTcs = null!;

    // null before the first upload lands
    public ImageTexture3D GodotTexture => _texture;

    public bool IsValid => _texture != null && GodotObject.IsInstanceValid(_texture);

    public void Upload(VolumeTextureUpload upload)
    {
        var texels = upload.Texels;
        if (texels == null)
            return;
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _uploadTcs = tcs;
        Task.Run(() =>
        {
            global::Godot.Collections.Array<Image> images = null!;
            long bytes = texels.ByteSize;
            try
            {
                images = BuildImages(texels);
            }
            catch (Exception ex)
            {
                LumoraLogger.Error($"VolumeTextureAssetHook: failed to prepare {texels.Width}x{texels.Height}x{texels.Depth}: {ex.Message}");
            }

            MainThreadWork.Post("volume texture build", () =>
            {
                try
                {
                    if (images != null && ReferenceEquals(_uploadTcs, tcs))
                    {
                        Adopt(texels, images);
                        upload.Report?.Invoke(bytes);
                    }
                }
                catch (Exception ex)
                {
                    LumoraLogger.Error($"VolumeTextureAssetHook: failed to build the 3D texture: {ex.Message}");
                }
                finally
                {
                    if (images != null)
                    {
                        foreach (var image in images)
                            image.Dispose();
                    }
                    tcs.TrySetResult(true);
                }
            }, bytes);
        });
    }

    public Task WaitForUploadAsync() => _uploadTcs?.Task ?? Task.CompletedTask;

    private static Image.Format FormatOf(VolumeTexels texels)
        => texels.Format == VolumeTexelFormat.RgbaHalf ? Image.Format.Rgbah : Image.Format.Rgba8;

    private static global::Godot.Collections.Array<Image> BuildImages(VolumeTexels texels)
    {
        var format = FormatOf(texels);
        var images = new global::Godot.Collections.Array<Image>();
        for (int mip = 0; mip < texels.Levels; mip++)
        {
            var size = texels.LevelSize(mip);
            for (int z = 0; z < size.z; z++)
                images.Add(Image.CreateFromData(size.x, size.y, false, format, texels.SliceBytes(mip, z).ToArray()));
        }
        return images;
    }

    // a 3D texture keeps its size and format for life, so a new one replaces it
    private void Adopt(VolumeTexels texels, global::Godot.Collections.Array<Image> images)
    {
        var texture = new ImageTexture3D();
        var error = texture.Create(FormatOf(texels), texels.Width, texels.Height, texels.Depth, texels.HasMips, images);
        if (error != Error.Ok)
        {
            texture.Dispose();
            LumoraLogger.Error($"VolumeTextureAssetHook: the engine refused a {texels.Width}x{texels.Height}x{texels.Depth} "
                + $"{texels.Format} 3D texture with {texels.Levels} levels: {error}");
            return;
        }
        if (_texture != null && GodotObject.IsInstanceValid(_texture))
            _texture.Dispose();
        _texture = texture;
    }

    public override void Unload()
    {
        _uploadTcs = null!;
        if (_texture != null && GodotObject.IsInstanceValid(_texture))
            _texture.Dispose();
        _texture = null!;
    }
}
