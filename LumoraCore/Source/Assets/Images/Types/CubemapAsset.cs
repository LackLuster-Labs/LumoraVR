// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Threading.Tasks;
using Lumora.Core.Math;

namespace Lumora.Core.Assets;

// layer order must match the renderer - xlinka
public enum CubemapFace
{
    PositiveX = 0,
    NegativeX = 1,
    PositiveY = 2,
    NegativeY = 3,
    PositiveZ = 4,
    NegativeZ = 5,
}

// face size 0 = size picked from source image, shared by every auto request
public sealed record CubemapVariantDescriptor(
    int FaceSize,
    bool GenerateMipmaps,
    CubemapLayout Layout = CubemapLayout.Panorama) : IAssetVariantDescriptor
{
    public static readonly CubemapVariantDescriptor Default = new(FaceSize: 0, GenerateMipmaps: true);
}

public sealed class CubemapUploadRequest
{
    // 6 faces in CubemapFace order, FaceSize^2 texels each
    // RGBA8, or half-float RGBA at 8 bytes a texel linear when Hdr is set
    public byte[][] Faces { get; init; } = Array.Empty<byte[]>();

    public bool Hdr { get; init; }

    // faces are always square and all the same size
    public int FaceSize { get; init; }

    public bool GenerateMipmaps { get; init; }

    public Action<long>? Report { get; init; }
}

public interface ICubemapAssetHook : IAssetHook
{
    bool IsValid { get; }

    void UploadCubemap(CubemapUploadRequest request);

    // completes once the latest UploadCubemap has really built the GPU resource
    // uploads only queue a deferred main thread build so a URL instance awaits this before reporting loaded
    // or a sky or probe binds a null cubemap in the gap and nothing rebinds it, fucking lovely
    Task WaitForUploadAsync();
}

public class CubemapAsset : ImplementableAsset<ICubemapAssetHook>
{
    public const int MinFaceSize = 8;

    // per face cap, six faces at this size is 384 MB of RGBA8 before mips
    public const int MaxFaceSize = 4096;

    private byte[][] _faces = Array.Empty<byte[]>();
    private int _faceSize;
    private bool _hasMipmaps;
    private bool _hdr;

    public int FaceSize => _faceSize;

    // CubemapFace order, empty until data is set
    public byte[][] Faces => _faces;

    public bool HasMipmaps => _hasMipmaps;

    // half-float RGBA, linear, values above 1 kept
    public bool IsHdr => _hdr;

    public long MemorySize
    {
        get
        {
            long total = 0;
            foreach (var face in _faces)
                total += face?.LongLength ?? 0;
            return total;
        }
    }

    // null until the renderer reports
    public long? GpuBytes { get; private set; }

    // null for procedural data
    public (int Width, int Height)? SourceSize { get; private set; }

    // how the picture was read, Auto already settled, null for procedural data
    public CubemapLayout? SourceLayout { get; private set; }

    // computed on arrival cos the faces get let go once theyre handed to the renderer
    public SphericalHarmonicsL2? Radiance { get; private set; }

    // separate face images use the assembler and normal texture loading - xlinka
    protected override async Task LoadSelf()
    {
        var descriptor = TargetVariant as CubemapVariantDescriptor ?? CubemapVariantDescriptor.Default;

        var bytes = await AssetManager.RequestGather(AssetURL).ConfigureAwait(false);
        if (bytes == null || bytes.Length == 0)
        {
            FailLoad($"No image data gathered for {AssetURL}");
            return;
        }

        byte[]? picture;
        int width, height, sourceWidth, sourceHeight;
        bool hdr;
        try
        {
            hdr = TextureMetadata.DetectHdr(bytes);
            int cap = EngineSettings.MaxTextureSize;
            picture = hdr
                ? CappedImageDecoder.DecodeRgbaHalf(bytes, cap, out width, out height, out sourceWidth, out sourceHeight)
                : CappedImageDecoder.DecodeRgba(bytes, cap, out width, out height, out sourceWidth, out sourceHeight);
        }
        catch (Exception ex)
        {
            FailLoad($"Failed to decode cubemap picture {AssetURL}: {ex.Message}");
            return;
        }

        if (picture == null || width <= 0 || height <= 0)
        {
            FailLoad($"Failed to decode cubemap picture {AssetURL}: no pixels");
            return;
        }

        var layout = CubemapPicture.Resolve(descriptor.Layout, picture, width, height, hdr, sourceWidth, sourceHeight);
        SourceSize = (width, height);
        SourceLayout = layout;
        // never past what the picture holds. a bigger requested size only upsamples, and the texture-size cap turns
        // up as one
        // six faces of that is a shitload of memory, double for HDR
        int detail = CubemapPicture.DetailWidth(layout, width, height);
        int faceSize = System.Math.Min(CubemapProjector.ChooseFaceSize(descriptor.FaceSize, detail),
            CubemapProjector.SourceFaceSize(detail));
        var faces = layout != CubemapLayout.Panorama
            ? CubemapPicture.Project(picture, width, height, hdr, layout, faceSize)
            : hdr
                ? CubemapProjector.ProjectPanoramaHalf(picture, width, height, faceSize)
                : CubemapProjector.ProjectPanorama(picture, width, height, faceSize);

        SetFaces(faces, faceSize, descriptor.GenerateMipmaps, hdr);

        if (Hook != null)
            await Hook.WaitForUploadAsync().ConfigureAwait(false);
    }

    // faces must be square and all the same size, RGBA8 or half-float RGBA with hdr set
    public void SetFaces(byte[][] faces, int faceSize, bool mipmaps = true, bool hdr = false)
    {
        if (faces == null || faces.Length != 6)
            throw new ArgumentException("A cubemap needs exactly six faces", nameof(faces));
        if (faceSize < MinFaceSize)
            throw new ArgumentOutOfRangeException(nameof(faceSize), $"Face size must be at least {MinFaceSize}");

        int expected = faceSize * faceSize * (hdr ? 8 : 4);
        for (int i = 0; i < faces.Length; i++)
        {
            if (faces[i] == null || faces[i].Length < expected)
                throw new ArgumentException(
                    $"Face {(CubemapFace)i} is {faces[i]?.Length ?? 0} bytes, expected {expected}", nameof(faces));
        }

        _faces = faces;
        _faceSize = faceSize;
        _hasMipmaps = mipmaps;
        _hdr = hdr;
        try
        {
            Radiance = CubemapHarmonics.Project(faces, faceSize, hdr);
        }
        catch (Exception)
        {
            Radiance = null;
        }
        Version++;

        var hook = Hook;
        hook?.UploadCubemap(new CubemapUploadRequest
        {
            Faces = faces,
            FaceSize = faceSize,
            GenerateMipmaps = mipmaps,
            Hdr = hdr,
            Report = bytes => GpuBytes = bytes,
        });
        if (hook != null)
            _ = ReleaseFacesAfterUploadAsync(hook, Version);
    }

    // renderer builds the cube once and nothing else reads the faces so free them on upload, six big faces are
    // hundreds of MB
    // without a renderer the faces are the only copy and stay -xlinka
    private async Task ReleaseFacesAfterUploadAsync(ICubemapAssetHook hook, int version)
    {
        try
        {
            await hook.WaitForUploadAsync().ConfigureAwait(false);
        }
        catch (Exception)
        {
            return;
        }
        if (Version == version)
            _faces = Array.Empty<byte[]>();
    }

    public static CubemapAsset FromFaces(byte[][] faces, int faceSize, bool mipmaps = true)
    {
        var asset = new CubemapAsset();
        asset.InitializeDynamic();
        asset.SetFaces(faces, faceSize, mipmaps);
        return asset;
    }

    public override void Unload()
    {
        _faces = Array.Empty<byte[]>();
        _faceSize = 0;
        _hasMipmaps = false;
        _hdr = false;
        GpuBytes = null;
        SourceSize = null;
        SourceLayout = null;
        Radiance = null;
        base.Unload();
    }
}
