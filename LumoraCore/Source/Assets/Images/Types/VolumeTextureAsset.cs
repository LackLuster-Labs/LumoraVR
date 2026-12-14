// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Threading.Tasks;
using Lumora.Core.Math;

namespace Lumora.Core.Assets;

public sealed record VolumeTextureVariantDescriptor(bool GenerateMipmaps) : IAssetVariantDescriptor
{
    public static readonly VolumeTextureVariantDescriptor Default = new(GenerateMipmaps: false);
}

public sealed class VolumeTextureUpload
{
    public VolumeTexels Texels { get; init; } = null!;

    // the texels hold colours in sRGB, as an 8-bit grade or a picture's slices do
    public bool SRgb { get; init; }

    public Action<long>? Report { get; init; }
}

public interface IVolumeTextureAssetHook : IAssetHook
{
    bool IsValid { get; }

    // builds the GPU texture off the caller's thread, every level the texels hold goes up
    void Upload(VolumeTextureUpload upload);

    // completes once the latest Upload has built the GPU resource
    Task WaitForUploadAsync();
}

// retain CPU texels for sampling from any thread and upload a separate GPU copy - xlinka
public sealed class VolumeTextureAsset : ImplementableAsset<IVolumeTextureAssetHook>
{
    private VolumeTexels? _texels;

    public VolumeTexels? Texels => _texels;

    public int Width => _texels?.Width ?? 0;
    public int Height => _texels?.Height ?? 0;
    public int Depth => _texels?.Depth ?? 0;

    public int MipLevels => _texels?.Levels ?? 0;

    public bool SRgb { get; private set; }

    // CPU bytes, every level
    public long MemorySize => _texels?.ByteSize ?? 0;

    // null until the renderer reports
    public long? GpuBytes { get; private set; }

    // stored file size before unpacking, 0 for a procedural volume
    public long FileBytes { get; private set; }

    protected override async Task LoadSelf()
    {
        var descriptor = TargetVariant as VolumeTextureVariantDescriptor ?? VolumeTextureVariantDescriptor.Default;
        var bytes = await AssetManager.RequestGather(AssetURL).ConfigureAwait(false);
        if (bytes == null || bytes.Length == 0)
        {
            FailLoad($"No volume texture data gathered for {AssetURL}");
            return;
        }

        var (texels, srgb, problem) = await DecodeOffThread(() =>
        {
            if (!VolumeTextureFile.TryDecode(bytes, out var decoded, out bool colour, out var why) || decoded == null)
                return ((VolumeTexels?)null, false, why);
            return (descriptor.GenerateMipmaps ? decoded.WithMips() : decoded, colour, string.Empty);
        }).ConfigureAwait(false);
        if (texels == null)
        {
            FailLoad($"Could not read volume texture {AssetURL}: {problem}");
            return;
        }

        FileBytes = bytes.LongLength;
        SetTexels(texels, srgb);
        if (Hook != null)
            await Hook.WaitForUploadAsync().ConfigureAwait(false);
    }

    public void SetTexels(VolumeTexels? texels, bool srgb = false)
    {
        _texels = texels;
        SRgb = srgb;
        GpuBytes = null;
        Version++;
        if (texels == null)
            return;
        Hook?.Upload(new VolumeTextureUpload
        {
            Texels = texels,
            SRgb = srgb,
            Report = bytes => GpuBytes = bytes,
        });
    }

    public static VolumeTextureAsset FromTexels(VolumeTexels texels, bool srgb = false)
    {
        var asset = new VolumeTextureAsset();
        asset.InitializeDynamic();
        asset.SetTexels(texels, srgb);
        return asset;
    }

    public override void Unload()
    {
        _texels = null;
        GpuBytes = null;
        FileBytes = 0;
        base.Unload();
    }
}
