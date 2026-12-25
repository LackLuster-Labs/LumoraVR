// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Core.Assets;

public interface IAssetHook
{
    void Initialize(IAsset asset);

    void Unload();
}

public interface ITextureAssetHook : IAssetHook
{
    void UploadData(byte[] pixels, int width, int height, bool hasMipmaps);

    void SetWrapMode(TextureWrapMode wrapU, TextureWrapMode wrapV);

    bool IsValid { get; }

    // completes once the latest UploadData built the GPU texture, UploadData only QUEUES a main-thread build
    // asset awaits this before FullyLoaded so a material never binds while IsValid is false
    System.Threading.Tasks.Task WaitForUploadAsync();

    void UploadTexture(TextureUploadRequest request)
    {
        var levels = request.MipLevels;
        if (levels == null || levels.Length == 0)
            return;
        // UploadData is RGBA8 only, half floats would show noise, worse than nothing
        if (request.IsHdr)
            return;
        UploadData(levels[0], request.Width, request.Height, request.GenerateMipmaps || levels.Length > 1);
    }

    // true = queued and WaitForUploadAsync covers it. false = nothing queued, caller hands over pixels as usual
    System.Threading.Tasks.Task<bool> UploadCachedAsync(TextureUploadRequest request) => System.Threading.Tasks.Task.FromResult(false);
}

public sealed class TextureUploadRequest
{
    private byte[][] _mipLevels = System.Array.Empty<byte[]>();
    public byte[][] MipLevels { get => _mipLevels; init => _mipLevels = value; }

    public int Width { get; init; }
    public int Height { get; init; }

    public bool GenerateMipmaps { get; init; }

    public bool AllowBlockCompression { get; init; }

    // measured from the pixel scan so the renderer can pick a format without alpha
    public bool HasAlpha { get; init; }

    // only set when the importer or user marked it, drives normal-map-aware compression
    public bool IsNormalMap { get; init; }

    public bool? SRgb { get; init; }

    // true when MipLevels hold RGBA half floats not RGBA8, 8 bytes per texel
    // range above 1.0 is the point so the renderer can only pick a format that keeps it, BC6H, or none -xlinka
    public bool IsHdr { get; init; }

    // same key = same pixels and same compression intent. null skips the cache
    public string? CacheKey { get; init; }

    // null disables the cache
    public string? CacheDirectory { get; init; }

    // renderer reports the format it actually built, its mip count and resident bytes, never a guess
    public System.Action<TextureFormatKind, int, long>? Report { get; init; }

    // fires once the renderer has its own copy and CPU work is done, compression too, before the upload waits on main
    // callers pixels are free after this
    public System.Action? Prepared { get; init; }

    public void FinishPreparation()
    {
        // the queued upload still needs the metadata, keeping the pixels here doubles the memory
        _mipLevels = System.Array.Empty<byte[]>();
        Prepared?.Invoke();
    }
}

public interface IRenderTextureAssetHook : ITextureAssetHook
{
    void Configure(
        int width,
        int height,
        int cullMask,
        Math.color clearColor,
        Math.float3 cameraPosition,
        Math.floatQ cameraRotation,
        float orthographicSize);

    void SetRenderEnabled(bool enabled);

    void RequestRender();

    void SetCameraOverride(RenderCameraParameters? parameters);

    // next rendered frame read back and encoded as an image. null when there was nothing to read
    System.Threading.Tasks.Task<byte[]?> CaptureAsync(ImageEncoding encoding, float quality);

    // same frame as raw RGBA8, row 0 at the top
    System.Threading.Tasks.Task<PixelFrame?> CaptureRawAsync();
}

public sealed record PixelFrame(int Width, int Height, byte[] Rgba);

// position and rotation are GLOBAL, the rendering viewport doesnt sit under the cameras slot -xlinka
public readonly struct RenderCameraParameters
{
    public bool Perspective { get; init; }
    public float FieldOfView { get; init; }
    public float OrthographicSize { get; init; }
    public float NearClip { get; init; }
    public float FarClip { get; init; }

    public Math.float3 Position { get; init; }
    public Math.floatQ Rotation { get; init; }

    public int CullMask { get; init; }

    public Components.ClearMode Clear { get; init; }
    public Math.color BackgroundColor { get; init; }

    public bool RenderShadows { get; init; }
    public bool OcclusionCulling { get; init; }
    public bool Msaa { get; init; }
    public bool PostProcessing { get; init; }

    public bool WearerView { get; init; }
    public bool StudioLight { get; init; }

    // 0..1 from the bottom left, null draws the whole texture
    public Math.Rect? Viewport { get; init; }
    // cameras sharing a texture draw lowest depth first, higher ones go on top
    public float Depth { get; init; }
    public bool ScreenSpaceReflections { get; init; }
}

public interface IMeshAssetHook : IAssetHook
{
    void UploadMesh(Phos.PhosMesh mesh);

    bool IsValid { get; }
}

public interface IMaterialAssetHook : IAssetHook
{
    // true while an assigned texture hasnt reached the GPU yet, material shows null there and needs a re-apply once it lands
    bool HasTexturesStillArriving { get; }

    // comma separated, for the warning when the wait runs out
    string TexturesStillArriving { get; }

    void SetMaterialType(MaterialType type);

    void SetBlendMode(BlendMode mode);

    void SetCulling(Culling culling);

    void SetFloat(string property, float value);

    void SetInt(string property, int value);

    void SetBool(string property, bool value);

    void SetColor(string property, Math.colorHDR value);

    void SetFloat2(string property, Math.float2 value);

    // sets AND flushes just this float2 to the live material, no full ApplyChanges re-pushing every bloody property
    // for per-frame hot paths like scroll clip_offset -xlinka
    void ApplyFloat2Now(string property, Math.float2 value);

    void ApplyStagedNow(string property);

    void SetFloat3(string property, Math.float3 value);

    void SetFloat4(string property, Math.float4 value);

    void SetTexture(string property, TextureAsset texture);

    // int2/int3/int4, float2x2/float3x3/float4x4, flat float[] and int[] runs, colorHDR[] and TextureAsset[] for
    // uniform arrays, see CustomShaderMaterial
    void SetUniform(string property, object value);

    void SetCustomShader(string shaderPath);

    void SetCustomShaderSource(string shaderSource);

    // compiled shader still on its way, nothing to draw with until then
    bool ShaderStillArriving { get; }

    // shader material with no shader, one still compiling or a failed build, renderer draws that plain white
    bool DrawsWithoutShader { get; }

    // chained pass source like the outline hull, empty drops the pass
    void SetNextPassShaderSource(string shaderSource);

    // a custom shaders own extra passes in draw order, render state already written into each source. every pass
    // reads the same values as the main one, empty takes them all off
    // passLayers, when given, is one more value per pass, poi_fur_layer, so passes sharing a source still differ, fur
    // shells at their heights
    void SetCustomPassSources(IReadOnlyList<string> shaderSources, IReadOnlyList<float>? passLayers);

    void SetCubemap(string property, CubemapAsset cubemap);

    // called before UpdateMaterial
    void Clear();

    void ApplyChanges(Action callback);

    object GodotMaterial { get; }

    // copy shared by identical materials, for renderers that only draw with it
    object SharedGodotMaterial { get; }

    MaterialWear Wear { get; }

    // -1 = default queue
    int RenderQueue { get; }

    bool IsValid { get; }
}

public interface IFontAssetHook : IAssetHook
{
    bool IsValid { get; }

    TextureAsset? AtlasTexture { get; }

    // format comes from the extension .ttf/.otf/.woff, face picks one font of a collection file -xlinka
    void LoadFromFile(string path, int face = 0);

    // for fonts the asset database keeps sealed. name keys the glyph cache -xlinka
    void LoadFromData(byte[] data, string name);

    // false if the codepoint isn't rasterized at this size yet, request and retry -xlinka
    bool TryGetGlyph(int codepoint, float size, out GlyphMetrics metrics, out Math.Rect uvRect);

    // adds the codepoint to the atlas at this size, async-friendly -xlinka
    void RequestGlyph(int codepoint, float size);

    // the same with the drawing done on the glyph thread, the glyph lands a frame or more later and reads as pending
    // till then. for text that rebuilds itself when its font moves -xlinka
    void RequestGlyphInBackground(int codepoint, float size);

    // asked for in the background and not landed yet
    bool GlyphPending(int codepoint);

    float GetLineHeight(float size);
    float GetAscent(float size);
    float GetDescent(float size);
    float GetKerning(int leftCodepoint, int rightCodepoint, float size);

    // MSDF range, pixels of distance encoded around each glyph edge
    // shader uses it to scale signed distance into screen-space pixels -xlinka
    int PixelRange { get; }

    // bumped on every glyph added to the atlas. atlas never repacks so a shaped run stays valid till this changes and
    // text shaping caches on it -xlinka
    int CacheGeneration { get; }

    // bumped only when a glyph already in the atlas can come back different: the atlas grew and every uv moved, the
    // font reloaded or reset, or a stored glyph was replaced. a glyph added on its own leaves it alone -xlinka
    int AtlasEpoch { get; }

    // the one glyph the font shapes a run of codepoints into, an emoji cluster. key goes to TryGetGlyph and
    // RequestGlyph like a codepoint, -1 - glyph id. false while it's being worked out or when the font doesn't make one
    // glyph of it, ClusterPending tells those apart
    bool TryGetCluster(string cluster, out int key)
    {
        key = 0;
        return false;
    }

    bool ClusterPending(string cluster) => false;

    // works the cluster out in the background, it lands a frame or more later
    void RequestCluster(string cluster) { }
}

public interface IMaterialPropertyBlockAssetHook : IAssetHook
{
    void SetFloat(string property, float value);
    void SetInt(string property, int value);
    void SetBool(string property, bool value);
    void SetColor(string property, Math.colorHDR value);
    void SetFloat2(string property, Math.float2 value);
    void SetFloat3(string property, Math.float3 value);
    void SetFloat4(string property, Math.float4 value);
    void SetTexture(string property, TextureAsset texture);
    void Clear();
    void ApplyChanges(Action callback);
    object ApplyToMaterial(object baseMaterial, MaterialType materialType, int materialVersion);
    bool IsValid { get; }
}

public enum TextureWrapMode
{
    Repeat,
    Clamp,
    Mirror,
    ClampToBorder,
    // mirrored once about each edge, clamped past that
    MirrorOnce,
    // defer to the material slot on that axis
    Slot
}
