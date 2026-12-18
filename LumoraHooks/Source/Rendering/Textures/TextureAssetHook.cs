// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using Godot;
using Lumora.Core;
using Lumora.Core.Assets;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Godot.Hooks;

[ImplementableHook(typeof(TextureAsset))]
public partial class TextureAssetHook : AssetHook, ITextureAssetHook, IGodotTexture
{
    private ImageTexture _godotTexture = null!;
    private TextureWrapMode _wrapU = TextureWrapMode.Repeat;
    private TextureWrapMode _wrapV = TextureWrapMode.Repeat;

    // completed at the END of the deferred BuildTexture when _godotTexture exists
    // TextureAsset.LoadSelf awaits it before reporting loaded so a material cant bind this texture while its null -xlinka
    private System.Threading.Tasks.TaskCompletionSource<bool> _uploadTcs = null!;

    // bumping this invalidates every cached blob
    private const int GpuCacheVersion = 3;

    // handing the texture out keeps it whole for good, whatever takes it outside a material binding draws it where
    // the streaming sweep cant see. materials take it through BoundTexture -xlinka
    public ImageTexture GodotTexture
    {
        get
        {
            KeepWhole();
            return _godotTexture;
        }
    }

    public Texture2D GodotTexture2D
    {
        get
        {
            KeepWhole();
            return _godotTexture;
        }
    }

    internal Texture2D BoundTexture => _godotTexture;

    public bool IsValid => _godotTexture != null;

    public void UploadData(byte[] pixels, int width, int height, bool hasMipmaps)
    {
        // called inline on the asset-load thread, RenderingServer creation must go to main
        // TCS lets LoadSelf wait for the GPU texture, else a material binds a null albedo in the gap, white body -xlinka
        var tcs = NewUploadTcs();
        System.Threading.Interlocked.Increment(ref _contentVersion);
        System.Threading.Interlocked.Increment(ref _uploadsQueued);
        MainThreadWork.PostPicture($"texture build {width}x{height}", () =>
        {
            try { BuildTexture(pixels, width, height, hasMipmaps); }
            finally
            {
                System.Threading.Interlocked.Increment(ref _uploadsBuilt);
                tcs.TrySetResult(true);
            }
        }, pixels.LongLength);

        // QUEUED VERSUS BUILT. LoadSelf waits on this TCS so a stalled deferred build leaves every texture loading
        // forever and every material binding null, silently, lovely
        // two counters expose the gap -xlinka
        int queued = System.Threading.Volatile.Read(ref _uploadsQueued);
        if (queued <= 3 || queued % 25 == 0)
        {
            LumoraLogger.Debug($"TextureAssetHook: GPU uploads queued={queued} built={System.Threading.Volatile.Read(ref _uploadsBuilt)}");
        }
    }

    public void UploadTexture(TextureUploadRequest request)
    {
        var levels = request.MipLevels;
        if (levels == null || levels.Length == 0 || request.Width <= 0 || request.Height <= 0)
        {
            // returns without queuing a TCS so WaitForUploadAsync completes instantly over a hook with no texture,
            // the asset reports loaded and every material binds a null albedo
            LumoraLogger.Warn($"TextureAssetHook.UploadTexture: refused - levels={(levels?.Length ?? -1)} "
                            + $"size={request.Width}x{request.Height}; no GPU texture will exist.");
            return;
        }

        var tcs = NewUploadTcs();
        int serial = System.Threading.Interlocked.Increment(ref _uploadSerial);
        int version = System.Threading.Interlocked.Increment(ref _contentVersion);
        System.Threading.Interlocked.Increment(ref _uploadsQueued);
        System.Threading.Tasks.Task.Run(async () =>
        {
            Image image = null!;
            bool onDisk = false;
            try
            {
                image = PrepareImage(request, out onDisk);
            }
            catch (Exception ex)
            {
                LumoraLogger.Error($"TextureAssetHook: failed to prepare {request.Width}x{request.Height} texture: {ex.Message}");
            }
            // In VR keep the decode slot until the worker has submitted the copy. Otherwise
            // every waiting upload can hold another full native image behind the frame limit.
            bool paced = Lumora.Core.Engine.PaceVrLoads;
            if (!paced)
                request.FinishPreparation();
            try
            {
                await Deliver(request, image, tcs, serial, version, onDisk, paced).ConfigureAwait(false);
            }
            finally
            {
                if (paced)
                    request.FinishPreparation();
            }
        });
    }

    // the renderer's compressed copy of exactly this request, read on a worker and queued like any upload
    public System.Threading.Tasks.Task<bool> UploadCachedAsync(TextureUploadRequest request)
    {
        string cachePath = ForceCpuEncoder ? null! : GetCachePath(request);
        if (cachePath == null)
            return System.Threading.Tasks.Task.FromResult(false);
        return System.Threading.Tasks.Task.Run(async () =>
        {
            if (!TryReadCache(request, cachePath, out var image))
                return false;
            var tcs = NewUploadTcs();
            int serial = System.Threading.Interlocked.Increment(ref _uploadSerial);
            int version = System.Threading.Interlocked.Increment(ref _contentVersion);
            System.Threading.Interlocked.Increment(ref _uploadsQueued);
            await Deliver(request, image, tcs, serial, version, true, Lumora.Core.Engine.PaceVrLoads).ConfigureAwait(false);
            return true;
        });
    }

    // applied in request order, an older upload arriving late gets dropped, never put over a newer one
    private int _uploadSerial;
    private int _appliedSerial;

    private async System.Threading.Tasks.Task Deliver(TextureUploadRequest request, Image? image, System.Threading.Tasks.TaskCompletionSource<bool> tcs, int serial,
        int version, bool onDisk, bool paced)
    {
        long uploadBytes = image?.GetDataSize() ?? 0;
        Rid built = default;
        ImageTexture? holder = null;
        if (image != null && !RefreshesInPlace(image))
            (built, holder) = await BuildOffMainAsync(image, System.Threading.Volatile.Read(ref _godotTexture) == null, paced).ConfigureAwait(false);
        string uploadLabel = image == null ? $"texture upload {request.Width}x{request.Height}"
            : $"texture upload {image.GetWidth()}x{image.GetHeight()} {image.GetFormat()} {uploadBytes >> 10} KB{(built.IsValid ? " (built off the main thread)" : "")}";
        MainThreadWork.PostPicture(uploadLabel, () =>
        {
            try
            {
                if (image != null && serial < _appliedSerial)
                {
                    if (built.IsValid)
                        RenderingServer.FreeRid(built);
                    image.Dispose();
                }
                else if (image != null && built.IsValid)
                {
                    _appliedSerial = serial;
                    ResetStream();
                    if (_godotTexture == null && holder != null)
                    {
                        _godotTexture = holder;
                        holder = null;
                    }
                    AdoptBuilt(built, image);
                    ReportUpload(request, image);
                    RecordStream(request, image, version, onDisk);
                    image.Dispose();
                    asset?.NotifyBackingReady();
                }
                else if (image != null && TryUpdateInPlace(image))
                {
                    _appliedSerial = serial;
                    ResetStream();
                    request.Report?.Invoke(MapFormat(image.GetFormat()), image.HasMipmaps() ? image.GetMipmapCount() + 1 : 1, image.GetDataSize());
                    image.Dispose();
                }
                else if (image != null)
                {
                    _appliedSerial = serial;
                    ResetStream();
                    Adopt(image);
                    ReportUpload(request, image);
                    RecordStream(request, image, version, onDisk);
                    // dispose here, the finalizer holds the native buffer till the next collection, tens of MB for a 4k map
                    image.Dispose();

                    // THE GPU TEXTURE EXISTS ONLY AS OF THIS LINE
                    // earlier materials hold null and the load notification already fired at decode, nothing else
                    // follows -xlinka
                    asset?.NotifyBackingReady();
                }
                else
                {
                    KeepStreamThroughFailedUpload(version);
                }
            }
            catch (Exception ex)
            {
                LumoraLogger.Error($"TextureAssetHook: failed to build texture: {ex.Message}");
            }
            finally
            {
                // another upload gave this picture its handle first
                holder?.Dispose();
                int done = System.Threading.Interlocked.Increment(ref _uploadsBuilt);
                int queued = System.Threading.Volatile.Read(ref _uploadsQueued);
                if (done <= 3 || done % 25 == 0 || queued - done > 20)
                    LumoraLogger.Debug($"TextureAssetHook: GPU uploads queued={queued} built={done} valid={IsValid}");
                tcs.TrySetResult(true);
            }
        }, built.IsValid ? 0 : uploadBytes);
    }

    // texture creation can block on staging memory or GPU upload lanes even for small images, so worker builds go
    // one at a time and handles swap on main. same shape refreshes stay in place, Android and renderers without a
    // RenderingDevice use the main upload queue - xlinka
    private static readonly System.Threading.SemaphoreSlim _offMainTurn = new(1, 1);
    private static int _offMain;

    private static void LearnOffMain()
    {
        if (System.Threading.Volatile.Read(ref _offMain) == 0)
            System.Threading.Volatile.Write(ref _offMain,
                OS.GetName() != "Android" && RenderingServer.GetRenderingDevice() != null ? 1 : -1);
    }

    // holder = a stub to hang the first picture on, so a hook with no texture yet makes none on the main thread
    private static async System.Threading.Tasks.Task<(Rid Built, ImageTexture? Holder)> BuildOffMainAsync(Image image, bool holder, bool paced)
    {
        if (!OffMainReady)
            return (default, null);
        if (paced)
            await MainThreadWork.ReservePictureAsync(image.GetDataSize()).ConfigureAwait(false);
        await _offMainTurn.WaitAsync().ConfigureAwait(false);
        try
        {
            return OffMainReady ? MakeOffMain(image, holder) : (default, null);
        }
        finally
        {
            _offMainTurn.Release();
        }
    }

    private static (Rid Built, ImageTexture? Holder) MakeOffMain(Image image, bool holder)
    {
        Rid built;
        try
        {
            built = RenderingServer.Texture2DCreate(image);
        }
        catch (Exception ex)
        {
            System.Threading.Volatile.Write(ref _offMain, -1);
            LumoraLogger.Warn($"TextureAssetHook: making a texture off the main thread failed ({ex.Message}); every texture is made on the main thread from now on");
            return (default, null);
        }
        if (!built.IsValid || !holder)
            return (built, null);
        try
        {
            using var stub = Image.CreateEmpty(1, 1, false, Image.Format.Rgba8);
            return (built, ImageTexture.CreateFromImage(stub));
        }
        catch (Exception)
        {
            return (built, null);
        }
    }

    // read off the main thread, a stale answer only costs a build or a main thread fallback
    private bool RefreshesInPlace(Image image)
        => !image.IsCompressed() && System.Threading.Volatile.Read(ref _godotTexture) != null
           && _shape == (image.GetWidth(), image.GetHeight(), image.GetFormat(), image.HasMipmaps());

    private void AdoptBuilt(Rid built, Image image)
    {
        if (_godotTexture == null)
        {
            using var stub = Image.CreateEmpty(1, 1, false, Image.Format.Rgba8);
            _godotTexture = ImageTexture.CreateFromImage(stub);
        }
        RenderingServer.TextureReplace(_godotTexture.GetRid(), built);
        _godotTexture.SetSizeOverride(new Vector2I(image.GetWidth(), image.GetHeight()));
        _godotTexture.EmitChanged();
        // what the renderer holds now, the handle still keeps the stubs format so a refresh goes through the server
        _shape = (image.GetWidth(), image.GetHeight(), image.GetFormat(), image.HasMipmaps());
        NoteHeld(image.GetDataSize());
    }

    // WHAT THE PICTURES HOLD ON THE CARD
    // textures made from pictures only, render targets shadows and probes are the rest of the renderers texture
    // memory. main thread only -xlinka
    private static long _heldTotal;
    private static int _heldCount;
    private long _heldBytes;

    private void NoteHeld(long bytes)
    {
        long was = _heldBytes;
        _heldBytes = bytes;
        System.Threading.Interlocked.Add(ref _heldTotal, bytes - was);
        if (was == 0 && bytes > 0)
            System.Threading.Interlocked.Increment(ref _heldCount);
        else if (was > 0 && bytes == 0)
            System.Threading.Interlocked.Decrement(ref _heldCount);
    }

    public static string DescribeHeld() =>
        $"{System.Threading.Volatile.Read(ref _heldCount)} pictures {System.Threading.Volatile.Read(ref _heldTotal) >> 20} MB of them, {DescribeStreamed()}";

    // completes once the deferred BuildTexture has run and the GPU texture exists -xlinka
    private static int _uploadsQueued;
    private static int _uploadsBuilt;

    public System.Threading.Tasks.Task WaitForUploadAsync()
    {
        var tcs = _uploadTcs;
        if (tcs != null)
            return tcs.Task;

        // no upload was ever queued so this returns done over a hook with no texture
        // the asset reports loaded, the material binds a null albedo and the object stays white all session, the
        // exact shit this await prevents
        if (!_warnedNoUpload)
        {
            _warnedNoUpload = true;
            LumoraLogger.Warn("TextureAssetHook.WaitForUploadAsync: nothing was ever queued for this "
                            + "texture, so the wait returns immediately over a hook with no GPU texture.");
        }
        return System.Threading.Tasks.Task.CompletedTask;
    }

    private bool _warnedNoUpload;

    private System.Threading.Tasks.TaskCompletionSource<bool> NewUploadTcs()
    {
        var tcs = new System.Threading.Tasks.TaskCompletionSource<bool>(
            System.Threading.Tasks.TaskCreationOptions.RunContinuationsAsynchronously);
        _uploadTcs = tcs;
        return tcs;
    }

    // OFF-THREAD IMAGE PREPARATION

    // onDisk = the compressed copy of exactly this picture is in the cache now, read from there or written there
    private static Image PrepareImage(TextureUploadRequest request, out bool onDisk)
    {
        onDisk = false;
        var levels = request.MipLevels;
        int width = request.Width;
        int height = request.Height;

        // a cached compressed blob skips everything, same key = same pixels and compression intent
        // a forced CPU encoder run neither reads nor writes the cache so it measures the encoder and leaves no blobs
        string cachePath = ForceCpuEncoder ? null! : GetCachePath(request);
        if (cachePath != null && TryReadCache(request, cachePath, out var cached))
        {
            onDisk = true;
            return cached;
        }

        if (request.AllowBlockCompression && !UsePlatformEncoder && CpuEncoderFits(request))
        {
            var direct = TryCpuEncodeLevels(request, out var blocks);
            if (direct != null)
            {
                try
                {
                    if (cachePath != null)
                        onDisk = TryWriteCache(cachePath, direct.GetWidth(), direct.GetHeight(), direct.GetFormat(), direct.HasMipmaps(), blocks!);
                }
                finally
                {
                    // the picture holds its own copy and the cache file is written
                    PixelBuffers.Return(blocks);
                }
                return direct;
            }
        }

        Image image = BuildSourceImage(levels, width, height, request.GenerateMipmaps,
            request.IsHdr ? Image.Format.Rgbah : Image.Format.Rgba8);

        if (request.AllowBlockCompression)
        {
            bool compressed = UsePlatformEncoder && TryCompress(image, request);
            if (!compressed && CpuEncoderFits(request))
            {
                var encoded = TryCpuEncode(image, request);
                if (encoded != null)
                {
                    image.Dispose();
                    image = encoded;
                    compressed = true;
                }
            }
            if (compressed && cachePath != null)
                onDisk = TryWriteCache(cachePath, image);
        }

        return image;
    }

    // CPU encoders stay available in exports, BC1/BC3 or ETC2 RGB/RGBA8 picked from device support and family
    // preference. HDR skips these LDR encoders
    // missing platform encoders get remembered per mode. LUMORA_TEXTURE_ENCODER=platform asks for them, =cpu also
    // skips the disk cache - xlinka
    private static int _missingEncoders;
    private static int _cpuEncodeCount;
    private static long _cpuEncodeTicks;
    private static bool _cpuEncoderAnnounced;

    private static readonly bool ForceCpuEncoder =
        string.Equals(System.Environment.GetEnvironmentVariable("LUMORA_TEXTURE_ENCODER"), "cpu", StringComparison.OrdinalIgnoreCase);

    private static readonly bool UsePlatformEncoder =
        string.Equals(System.Environment.GetEnvironmentVariable("LUMORA_TEXTURE_ENCODER"), "platform", StringComparison.OrdinalIgnoreCase);

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(int, int, bool, Image.Format), long[]> _blockLayouts = new();

    private static bool CpuBcFamily => Device.S3tc && !Device.PreferMobileFamily;

    private static bool CpuEncoderFits(TextureUploadRequest request)
        => !request.IsHdr && (CpuBcFamily || Device.Etc2);

    private static Image.Format CpuFormat(TextureUploadRequest request, int width, int height)
    {
        if (!CpuBcFamily)
            return request.HasAlpha ? Image.Format.Etc2Rgba8 : Image.Format.Etc2Rgb8;
        if (request.HasAlpha)
            return Image.Format.Dxt5;
        // BC3 adds alpha to the same colour block as BC1. Spend the extra bytes on colour
        // precision where supported, without doubling the cost of large avatar textures.
        return Device.Bptc && (long)width * height <= 1024 * 1024 ? Image.Format.BptcRgba : Image.Format.Dxt1;
    }

    private static void EncodeLevel(Image.Format target, byte[] source, int offset, int width, int height,
        bool perceptual, byte[] destination, int start)
    {
        if (target is Image.Format.Etc2Rgb8 or Image.Format.Etc2Rgba8)
        {
            var etc = target == Image.Format.Etc2Rgba8 ? Etc2Compressor.Format.Etc2Rgba : Etc2Compressor.Format.Etc2Rgb;
            Etc2Compressor.EncodeLevel(source, offset, width, height, etc, destination, start);
            return;
        }
        var format = target switch
        {
            Image.Format.BptcRgba => BlockCompressor.Format.Bc7Opaque,
            Image.Format.Dxt5 => BlockCompressor.Format.Bc3,
            Image.Format.Dxt1 => BlockCompressor.Format.Bc1,
            _ => throw new System.ArgumentOutOfRangeException(nameof(target))
        };
        BlockCompressor.EncodeLevel(source, offset, width, height, format, perceptual, destination, start);
    }

    private static Image? TryCpuEncode(Image image, TextureUploadRequest request)
    {
        try
        {
            int width = image.GetWidth();
            int height = image.GetHeight();
            if (width < 4 || height < 4)
                return null;
            if (image.IsCompressed())
                return null;
            if (image.GetFormat() != Image.Format.Rgba8)
                image.Convert(Image.Format.Rgba8);

            // block formats need a whole number of blocks at the top level so stretch to the next multiple of four
            bool mipmaps = image.HasMipmaps();
            if ((width & 3) != 0 || (height & 3) != 0)
            {
                width = (width + 3) & ~3;
                height = (height + 3) & ~3;
                image.Resize(width, height, Image.Interpolation.Bilinear);
                if (mipmaps && !image.HasMipmaps())
                    image.GenerateMipmaps();
            }

            var target = CpuFormat(request, width, height);
            var layout = BlockLayout(width, height, mipmaps, target, MapFormat(target).BlockBytes());
            if (layout == null)
                return null;
            int levels = layout.Length - 1;
            int sourceLevels = mipmaps ? image.GetMipmapCount() + 1 : 1;
            if (levels > sourceLevels)
                return null;

            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            byte[] source = Lumora.Godot.Helpers.GodotImageLoader.PixelsOf(image);
            var destination = PixelBuffers.Rent(checked((int)layout[levels]));
            Image? encoded;
            try
            {
                for (int level = 0; level < levels; level++)
                {
                    int levelWidth = System.Math.Max(1, width >> level);
                    int levelHeight = System.Math.Max(1, height >> level);
                    int sourceOffset = level == 0 ? 0 : (int)image.GetMipmapOffset(level);
                    EncodeLevel(target, source, sourceOffset, levelWidth, levelHeight, !request.IsNormalMap, destination, (int)layout[level]);
                }
                encoded = Image.CreateFromData(width, height, mipmaps, target, destination);
            }
            finally
            {
                // both copied into the picture's own memory or no longer wanted
                PixelBuffers.Return(source);
                PixelBuffers.Return(destination);
            }
            if (encoded == null || encoded.IsEmpty() || encoded.GetFormat() != target)
            {
                encoded?.Dispose();
                return null;
            }

            long elapsed = System.Diagnostics.Stopwatch.GetTimestamp() - started;
            int count = System.Threading.Interlocked.Increment(ref _cpuEncodeCount);
            long ticks = System.Threading.Interlocked.Add(ref _cpuEncodeTicks, elapsed);
            if (!_cpuEncoderAnnounced)
            {
                _cpuEncoderAnnounced = true;
                LumoraLogger.Log($"TextureAssetHook: {(UsePlatformEncoder ? "no platform block encoder in this build" : "block encoder")}{(ForceCpuEncoder ? " (forced, no disk cache)" : string.Empty)}; "
                               + $"CPU compression, first texture uses {target}");
            }
            if (count <= 3 || count % 25 == 0)
            {
                LumoraLogger.Debug($"TextureAssetHook: CPU block encode #{count} {width}x{height} {target} in "
                                 + $"{elapsed * 1000.0 / System.Diagnostics.Stopwatch.Frequency:0} ms "
                                 + $"(all so far {ticks * 1000.0 / System.Diagnostics.Stopwatch.Frequency:0} ms)");
            }
            return encoded;
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"TextureAssetHook: CPU block encode failed, keeping {image.GetFormat()}: {ex.Message}");
            return null;
        }
    }

    // upload pixels go straight to the encoder to dodge two extra mip chain copies, matches the godot box filter and
    // null falls back to the image path - xlinka
    private static Image? TryCpuEncodeLevels(TextureUploadRequest request, out byte[]? blocks)
    {
        blocks = null;
        try
        {
            var levels = request.MipLevels;
            int width = request.Width;
            int height = request.Height;
            if (request.IsHdr || width < 4 || height < 4 || (width & 3) != 0 || (height & 3) != 0)
                return null;
            if (levels[0] == null || levels[0].LongLength < (long)width * height * 4)
                return null;

            int full = FullMipCount(width, height);
            bool chain = levels.Length > 1 && levels.Length == full;
            bool mipmaps = chain || request.GenerateMipmaps || levels.Length > 1;
            if (chain)
            {
                for (int level = 0; level < full; level++)
                {
                    if (levels[level] == null || levels[level].LongLength < (long)System.Math.Max(1, width >> level) * System.Math.Max(1, height >> level) * 4)
                        return null;
                }
            }

            var target = CpuFormat(request, width, height);
            var layout = BlockLayout(width, height, mipmaps, target, MapFormat(target).BlockBytes());
            if (layout == null)
                return null;
            int count = layout.Length - 1;
            if (count > (mipmaps ? full : 1))
                return null;

            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            // from PixelBuffers, the caller hands it back once the cache file is written
            var destination = PixelBuffers.Rent(checked((int)layout[count]));

            // made levels take turns in one buffer, each is read once for the next level and its blocks. rented, a
            // fresh one per picture was a third of its pixels again in large garbage - xlinka
            // exact size from PixelBuffers, the shared pool rounded a 4k one up to 32 MB and let it go on its own clock
            byte[]? made = null;
            int firstBytes = System.Math.Max(1, width >> 1) * System.Math.Max(1, height >> 1) * 4;
            if (mipmaps && !chain && count > 1)
                made = PixelBuffers.Rent(firstBytes + System.Math.Max(1, width >> 2) * System.Math.Max(1, height >> 2) * 4);

            byte[] source = levels[0];
            int sourceOffset = 0;
            for (int level = 0; level < count; level++)
            {
                int levelWidth = System.Math.Max(1, width >> level);
                int levelHeight = System.Math.Max(1, height >> level);
                if (level > 0 && chain)
                {
                    source = levels[level];
                    sourceOffset = 0;
                }
                else if (level > 0)
                {
                    int into = (level & 1) == 1 ? 0 : firstBytes;
                    HalveRgba(source, sourceOffset, System.Math.Max(1, width >> (level - 1)), System.Math.Max(1, height >> (level - 1)), made!, into);
                    source = made!;
                    sourceOffset = into;
                }
                EncodeLevel(target, source, sourceOffset, levelWidth, levelHeight, !request.IsNormalMap, destination, (int)layout[level]);
            }
            PixelBuffers.Return(made);

            var encoded = Image.CreateFromData(width, height, mipmaps, target, destination);
            if (encoded == null || encoded.IsEmpty() || encoded.GetFormat() != target)
            {
                encoded?.Dispose();
                PixelBuffers.Return(destination);
                return null;
            }
            blocks = destination;

            long elapsed = System.Diagnostics.Stopwatch.GetTimestamp() - started;
            int done = System.Threading.Interlocked.Increment(ref _cpuEncodeCount);
            long ticks = System.Threading.Interlocked.Add(ref _cpuEncodeTicks, elapsed);
            if (!_cpuEncoderAnnounced)
            {
                _cpuEncoderAnnounced = true;
                LumoraLogger.Log($"TextureAssetHook: block encoder{(ForceCpuEncoder ? " (forced, no disk cache)" : string.Empty)}; "
                               + $"CPU compression, first texture uses {target}");
            }
            if (done <= 3 || done % 25 == 0)
            {
                LumoraLogger.Debug($"TextureAssetHook: CPU block encode #{done} {width}x{height} {target} in "
                                 + $"{elapsed * 1000.0 / System.Diagnostics.Stopwatch.Frequency:0} ms "
                                 + $"(all so far {ticks * 1000.0 / System.Diagnostics.Stopwatch.Frequency:0} ms)");
            }
            return encoded;
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"TextureAssetHook: CPU block encode from the pixels failed, trying the picture path: {ex.Message}");
            blocks = null;
            return null;
        }
    }

    // Image.generate_mipmaps for RGBA8 byte for byte, each texel the rounded mean of a 2x2 box, an odd last row or
    // column left out and a one-texel edge read twice
    private static void HalveRgba(byte[] source, int sourceOffset, int width, int height, byte[] destination, int destinationOffset)
    {
        int halfWidth = System.Math.Max(width >> 1, 1);
        int halfHeight = System.Math.Max(height >> 1, 1);
        int right = width == 1 ? 0 : 4;
        int down = height == 1 ? 0 : width * 4;
        for (int y = 0; y < halfHeight; y++)
        {
            int up = sourceOffset + y * 2 * down;
            int below = up + down;
            int at = destinationOffset + y * halfWidth * 4;
            for (int x = 0; x < halfWidth; x++)
            {
                for (int c = 0; c < 4; c++)
                    destination[at + c] = (byte)((source[up + c] + source[up + right + c] + source[below + c] + source[below + right + c] + 2) >> 2);
                at += 4;
                up += right * 2;
                below += right * 2;
            }
        }
    }

    private static long[]? BlockLayout(int width, int height, bool mipmaps, Image.Format target, int blockBytes)
    {
        var key = (width, height, mipmaps, target);
        if (_blockLayouts.TryGetValue(key, out var known))
            return known;

        using var probe = Image.CreateEmpty(width, height, mipmaps, target);
        if (probe == null || probe.IsEmpty() || probe.GetFormat() != target)
            return null;
        int levels = mipmaps ? probe.GetMipmapCount() + 1 : 1;
        var layout = new long[levels + 1];
        for (int level = 1; level < levels; level++)
            layout[level] = probe.GetMipmapOffset(level);
        layout[levels] = probe.GetDataSize();
        for (int level = 0; level < levels; level++)
        {
            long expected = (long)BlockCompressor.BlocksAcross(System.Math.Max(1, width >> level))
                * BlockCompressor.BlocksAcross(System.Math.Max(1, height >> level)) * blockBytes;
            if (layout[level + 1] - layout[level] != expected)
                return null;
        }

        _blockLayouts[key] = layout;
        return layout;
    }

    private static Image BuildSourceImage(byte[][] levels, int width, int height, bool generateMipmaps, Image.Format format)
    {
        // a supplied chain is only usable as is when it runs to 1x1, the layout the renderer expects in one buffer
        // a partial chain isnt an error, send the base level and let the renderer fill the rest
        int fullLevels = FullMipCount(width, height);
        if (levels.Length > 1 && levels.Length == fullLevels)
        {
            long total = 0;
            foreach (var level in levels)
                total += level?.LongLength ?? 0;

            // every byte written, the picture takes its own copy and this one goes round again
            var packed = PixelBuffers.Rent(checked((int)total));
            try
            {
                int offset = 0;
                foreach (var level in levels)
                {
                    if (level == null)
                        continue;
                    Buffer.BlockCopy(level, 0, packed, offset, level.Length);
                    offset += level.Length;
                }
                return Image.CreateFromData(width, height, true, format, packed);
            }
            finally
            {
                PixelBuffers.Return(packed);
            }
        }

        var image = Image.CreateFromData(width, height, false, format, levels[0]);
        if (generateMipmaps || levels.Length > 1)
            image.GenerateMipmaps();
        return image;
    }

    // ask RenderingServer.HasOsFeature once on main before uploads, OS or CPU architecture says nothing about which
    // formats work. encoder availability gets checked on its own - xlinka
    public sealed class DeviceFormats
    {
        public bool S3tc;
        public bool Bptc;
        public bool Etc2;
        public bool Astc;
        public bool PreferMobileFamily;
        public bool Queried;

        public override string ToString()
        {
            var parts = new System.Collections.Generic.List<string>(4);
            if (S3tc) parts.Add("s3tc");
            if (Bptc) parts.Add("bptc");
            if (Etc2) parts.Add("etc2");
            if (Astc) parts.Add("astc");
            return parts.Count == 0 ? "none" : string.Join("-", parts);
        }
    }

    private static readonly object _deviceLock = new();
    private static DeviceFormats _device = new();

    public static DeviceFormats Device
    {
        get
        {
            var device = _device;
            if (device.Queried)
                return device;
            lock (_deviceLock)
            {
                if (!_device.Queried)
                    QueryDeviceFormats();
                return _device;
            }
        }
    }

    public static DeviceFormats QueryDeviceFormats()
    {
        var device = new DeviceFormats { Queried = true };
        try
        {
            device.S3tc = RenderingServer.HasOsFeature("s3tc");
            device.Bptc = RenderingServer.HasOsFeature("bptc");
            device.Etc2 = RenderingServer.HasOsFeature("etc2");
            device.Astc = RenderingServer.HasOsFeature("astc");
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"TextureAssetHook: could not query texture format support ({ex.Message}); uploading uncompressed");
        }
        device.PreferMobileFamily = OS.GetName() is "Android" or "iOS";
        lock (_deviceLock)
            _device = device;
        // known before the first picture so that one is made off the main thread too
        if (OS.GetThreadCallerId() == OS.GetMainThreadId())
            LearnOffMain();
        return device;
    }

    // part of the GPU cache key. bump when the choice below changes for the same inputs or a blob baked under the old
    // policy comes back under the new one, fragile -xlinka
    private const int FormatPolicyVersion = 4;

    public static string CompressionTag() => $"p{FormatPolicyVersion}-{Device}";

    private readonly record struct CompressAttempt(Image.CompressMode Mode, Image.UsedChannels Channels);

    // normal shaders sample RGB so RG only compression is wrong for them. ASTC 8x8 at 2 bpp is skipped, HDR stays
    // RGBAH when theres no BC6H - xlinka
    private static System.Collections.Generic.List<CompressAttempt> PlanCompression(TextureUploadRequest request, DeviceFormats device)
    {
        var plan = new System.Collections.Generic.List<CompressAttempt>(3);
        bool needsFourth = request.HasAlpha || request.IsNormalMap;
        var channels = request.HasAlpha ? Image.UsedChannels.Rgba : Image.UsedChannels.Rgb;

        if (request.IsHdr)
        {
            if (device.Bptc)
                plan.Add(new CompressAttempt(Image.CompressMode.Bptc, Image.UsedChannels.Rgb));
            return plan;
        }

        void DesktopFamily()
        {
            if (needsFourth)
            {
                if (device.Bptc) plan.Add(new CompressAttempt(Image.CompressMode.Bptc, channels));
                if (device.S3tc) plan.Add(new CompressAttempt(Image.CompressMode.S3Tc, channels));
            }
            else
            {
                if (device.S3tc) plan.Add(new CompressAttempt(Image.CompressMode.S3Tc, channels));
                if (device.Bptc) plan.Add(new CompressAttempt(Image.CompressMode.Bptc, channels));
            }
        }

        void MobileFamily()
        {
            if (needsFourth)
            {
                if (device.Astc) plan.Add(new CompressAttempt(Image.CompressMode.Astc, channels));
                if (device.Etc2) plan.Add(new CompressAttempt(Image.CompressMode.Etc2, channels));
            }
            else
            {
                if (device.Etc2) plan.Add(new CompressAttempt(Image.CompressMode.Etc2, channels));
                if (device.Astc) plan.Add(new CompressAttempt(Image.CompressMode.Astc, channels));
            }
        }

        if (device.PreferMobileFamily)
        {
            MobileFamily();
            DesktopFamily();
        }
        else
        {
            DesktopFamily();
            MobileFamily();
        }
        return plan;
    }

    // block-compress in place. true only when the format changed, a device that cant compress keeps the uncompressed
    // image and the load still works
    private static bool TryCompress(Image image, TextureUploadRequest request)
    {
        // under one full block theres nothing to compress and godot rejects it outright
        if (image.GetWidth() < 4 || image.GetHeight() < 4)
            return false;

        var plan = PlanCompression(request, Device);
        if (plan.Count == 0)
            return false;

        try
        {
            var before = image.GetFormat();
            bool tried = false;
            foreach (var attempt in plan)
            {
                int bit = 1 << (int)attempt.Mode;
                if ((System.Threading.Volatile.Read(ref _missingEncoders) & bit) != 0)
                    continue;
                tried = true;
                // an encoder not in this build errors and leaves the image alone, either sign moves to the next attempt
                var error = image.CompressFromChannels(attempt.Mode, attempt.Channels, Image.AstcFormat.Format4X4);
                if (image.GetFormat() != before)
                    return true;
                if (error == Error.Unavailable
                    && (System.Threading.Interlocked.Or(ref _missingEncoders, bit) & bit) == 0)
                    LumoraLogger.Log($"TextureAssetHook: this build has no {attempt.Mode} encoder; not asking again");
            }

            if (tried)
                LumoraLogger.Debug($"TextureAssetHook: no encoder in this build for {plan[0].Mode} on {image.GetWidth()}x{image.GetHeight()}; keeping {before}");
            return false;
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"TextureAssetHook: compression failed, keeping {image.GetFormat()}: {ex.Message}");
            return false;
        }
    }

    private static int FullMipCount(int width, int height)
    {
        int levels = 1;
        int w = System.Math.Max(1, width), h = System.Math.Max(1, height);
        while (w > 1 || h > 1)
        {
            w = System.Math.Max(1, w >> 1);
            h = System.Math.Max(1, h >> 1);
            levels++;
        }
        return levels;
    }

    // MACHINE-LOCAL COMPRESSED CACHE

    private static string GetCachePath(TextureUploadRequest request)
    {
        if (!request.AllowBlockCompression
            || string.IsNullOrEmpty(request.CacheKey)
            || string.IsNullOrEmpty(request.CacheDirectory))
            return null!;
        // name shared with the engine side, it probes this path to see if a rung is already compressed
        // a private copy of the naming here would make every probe miss silently, fragile -xlinka
        return TextureGpuCache.FileFor(request.CacheDirectory!, request.CacheKey!);
    }

    // the cache budget reads the head of an older blob with this, one TryReadCache would refuse goes on the next trim
    public static void RegisterCacheFormat() => CacheFolder.SetFormat(CacheFolder.Gpu, "gpu" + GpuCacheVersion, IsCurrentBlob);

    // version, width, height, format, mipmaps, data length, the header TryWriteCache puts down
    private static bool IsCurrentBlob(ReadOnlySpan<byte> head, long length)
    {
        const int HeaderBytes = 4 + 4 + 4 + 4 + 1 + 4;
        if (head.Length < HeaderBytes || BitConverter.ToInt32(head) != GpuCacheVersion)
            return false;
        int width = BitConverter.ToInt32(head[4..]);
        int height = BitConverter.ToInt32(head[8..]);
        int data = BitConverter.ToInt32(head[17..]);
        return width > 0 && height > 0 && data > 0 && data <= length - HeaderBytes;
    }

    // sealed blob or a pre-sealing one under its plain name, the background pass seals those
    private static bool TryReadCache(TextureUploadRequest request, string path, out Image image)
    {
        image = null!;
        try
        {
            CacheUse.Touch(path);
            if (!File.Exists(path))
            {
                var legacy = TextureGpuCache.LegacyFileFor(request.CacheDirectory!, request.CacheKey!);
                CacheUse.Touch(legacy);
                if (!File.Exists(legacy))
                    return false;
                path = legacy;
            }

            using var stream = Lumora.Nexus.Storage.SealedFile.OpenAny(path);
            using var reader = new BinaryReader(stream);
            if (reader.ReadInt32() != GpuCacheVersion)
                return false;

            int width = reader.ReadInt32();
            int height = reader.ReadInt32();
            var format = (Image.Format)reader.ReadInt32();
            bool mipmaps = reader.ReadBoolean();
            int length = reader.ReadInt32();
            if (width <= 0 || height <= 0 || length <= 0 || length > stream.Length - stream.Position)
                return false;

            // the blocks only live till the picture has its own copy
            var data = PixelBuffers.Rent(length);
            try
            {
                int got = 0;
                while (got < length)
                {
                    int read = reader.Read(data, got, length - got);
                    if (read <= 0)
                        return false;
                    got += read;
                }
                image = Image.CreateFromData(width, height, mipmaps, format, data);
            }
            finally
            {
                PixelBuffers.Return(data);
            }
            return image != null;
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"TextureAssetHook: unreadable compressed cache '{path}': {ex.Message}");
            return false;
        }
    }

    private static bool TryWriteCache(string path, Image image)
    {
        var data = Lumora.Godot.Helpers.GodotImageLoader.PixelsOf(image);
        if (data == null || data.Length == 0)
            return false;
        try
        {
            return TryWriteCache(path, image.GetWidth(), image.GetHeight(), image.GetFormat(), image.HasMipmaps(), data);
        }
        finally
        {
            PixelBuffers.Return(data);
        }
    }

    public static bool WriteBlockCache(string path, int width, int height, TextureFormatKind format, bool mipmaps, byte[] blocks)
    {
        if (ForceCpuEncoder || !CpuBcFamily || blocks == null || width < 4 || height < 4 || (width & 3) != 0 || (height & 3) != 0)
            return false;
        Image.Format target;
        int blockBytes;
        switch (format)
        {
            case TextureFormatKind.BC1_RGB:
                target = Image.Format.Dxt1;
                blockBytes = 8;
                break;
            case TextureFormatKind.BC3_RGBA:
                target = Image.Format.Dxt5;
                blockBytes = 16;
                break;
            default:
                return false;
        }
        var layout = BlockLayout(width, height, mipmaps, target, blockBytes);
        if (layout == null || layout[layout.Length - 1] != blocks.LongLength)
            return false;
        return TryWriteCache(path, width, height, target, mipmaps, blocks);
    }

    private static bool TryWriteCache(string path, int width, int height, Image.Format format, bool mipmaps, byte[] data)
    {
        string? temp = null;
        CacheUse.Touch(path);
        try
        {
            // write beside then move, a crash mid-write cant leave a truncated blob that loads as a texture
            // temp name is per write, two loads of one texture finish together and a shared name fails with the file
            // in use ffs -xlinka
            temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            using (var stream = Lumora.Nexus.Storage.SealedFile.Create(temp))
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(GpuCacheVersion);
                writer.Write(width);
                writer.Write(height);
                writer.Write((int)format);
                writer.Write(mipmaps);
                writer.Write(data.Length);
                writer.Write(data);
            }
            File.Move(temp, path, true);
            temp = null;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && File.Exists(path))
        {
            // the other write of this key landed first and a load has it open, same bytes
            return true;
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"TextureAssetHook: could not cache compressed texture '{path}': {ex.Message}");
            return false;
        }
        finally
        {
            if (temp != null)
            {
                try { File.Delete(temp); } catch { }
            }
        }
    }

    // MAIN-THREAD RESOURCE CREATION

    // keep the SAME texture resource for the assets life, materials hold it and a swap leaves each on a disposed
    // handle
    // SetImage swaps behind the same handle, size and format changes and all. no dispose-and-recreate -xlinka
    private void Adopt(Image image)
    {
        LearnOffMain();
        if (_godotTexture == null)
            _godotTexture = ImageTexture.CreateFromImage(image);
        else
            _godotTexture.SetImage(image);
        _shape = (image.GetWidth(), image.GetHeight(), image.GetFormat(), image.HasMipmaps());
        NoteHeld(image.GetDataSize());
    }

    // the platform texture doesnt expose whether it has mips, brilliant, so track what it was built from
    private (int Width, int Height, Image.Format Format, bool Mips) _shape;

    // A PROCEDURAL PICTURE THAT CHANGES IS NOT A NEW TEXTURE. -xlinka
    private static int _updatedInPlace;

    // through the server, the handles own record is the stubs after a swap and its update refuses any other shape
    private bool TryUpdateInPlace(Image image)
    {
        var texture = _godotTexture;
        if (texture == null || image.IsCompressed() || _shape != (image.GetWidth(), image.GetHeight(), image.GetFormat(), image.HasMipmaps()))
            return false;
        RenderingServer.Texture2DUpdate(texture.GetRid(), image, 0);
        texture.EmitChanged();
        System.Threading.Interlocked.Increment(ref _updatedInPlace);
        return true;
    }

    private static readonly System.Collections.Generic.Dictionary<Image.Format, (int Count, long Bytes)> _uploadedByFormat = new();
    private static int _uploadsTallied;

    private static void Tally(TextureUploadRequest request, Image image, long bytes)
    {
        var format = image.GetFormat();
        int tallied;
        string totals = string.Empty;
        lock (_uploadedByFormat)
        {
            _uploadedByFormat.TryGetValue(format, out var had);
            _uploadedByFormat[format] = (had.Count + 1, had.Bytes + bytes);
            tallied = ++_uploadsTallied;
            if (tallied % 25 == 0)
                totals = string.Join(", ", System.Linq.Enumerable.Select(_uploadedByFormat, kv => $"{kv.Key} {kv.Value.Count} = {kv.Value.Bytes >> 20} MB"));
        }
        if (!image.IsCompressed() && bytes >= 1L << 20)
            LumoraLogger.Debug($"TextureAssetHook: {image.GetWidth()}x{image.GetHeight()} went to the GPU as {format}, {bytes >> 20} MB: "
                            + $"compression allowed {request.AllowBlockCompression}, hdr {request.IsHdr}, alpha {request.HasAlpha}, "
                            + $"normal map {request.IsNormalMap}, CPU encoder fits {CpuEncoderFits(request)}, forced CPU {ForceCpuEncoder}");
        if (totals.Length > 0)
            LumoraLogger.Debug($"TextureAssetHook: {tallied} uploads so far: {totals}; {System.Threading.Volatile.Read(ref _updatedInPlace)} generated pictures refreshed in place");
    }

    private void ReportUpload(TextureUploadRequest request, Image image)
    {
        // GetDataSize not GetData, that one marshals the whole chain into a managed array on the main thread just for
        // its bloody length
        long bytes = image.GetDataSize();
        Tally(request, image, bytes);
        if (request.Report == null)
            return;
        int mipCount = image.HasMipmaps() ? image.GetMipmapCount() + 1 : 1;
        request.Report(MapFormat(image.GetFormat()), mipCount, bytes);
    }

    private static TextureFormatKind MapFormat(Image.Format format) => format switch
    {
        Image.Format.Rgba8 => TextureFormatKind.RGBA8,
        Image.Format.Rgb8 => TextureFormatKind.RGB8,
        Image.Format.Rg8 => TextureFormatKind.RG8,
        Image.Format.R8 => TextureFormatKind.R8,
        Image.Format.Dxt1 => TextureFormatKind.BC1_RGB,
        Image.Format.Dxt5 => TextureFormatKind.BC3_RGBA,
        Image.Format.RgtcR => TextureFormatKind.BC4_R,
        Image.Format.RgtcRg => TextureFormatKind.BC5_RG,
        Image.Format.BptcRgba => TextureFormatKind.BC7_RGBA,
        Image.Format.BptcRgbf or Image.Format.BptcRgbfu => TextureFormatKind.BC6H_RGB,
        Image.Format.Etc2Rgb8 => TextureFormatKind.ETC2_RGB8,
        Image.Format.Etc2Rgba8 => TextureFormatKind.ETC2_RGBA8,
        Image.Format.Astc4X4 => TextureFormatKind.ASTC_4x4,
        Image.Format.Rgbah => TextureFormatKind.RGBA16F,
        _ => TextureFormatKind.Unknown,
    };

    private void BuildTexture(byte[] pixels, int width, int height, bool hasMipmaps)
    {
        int expectedRgbaSize = width * height * 4;

        Image image;

        if (width > 0 && height > 0 && pixels.Length == expectedRgbaSize)
        {
            // raw RGBA8 pixel data, create without mipmaps first since we only have base level data
            image = Image.CreateFromData(width, height, false, Image.Format.Rgba8, pixels);

            // KTX and DDS arrive block-compressed with a mip chain, the renderer errors on generating mips for those
            if (hasMipmaps && !image.IsCompressed())
            {
                image.GenerateMipmaps();
            }
        }
        else
        {
            image = new Image();
            var error = Lumora.Godot.Helpers.GodotImageLoader.Load(image, pixels);

            if (error != Error.Ok)
            {
                image.Dispose();
                GD.PrintErr($"TextureAssetHook: Failed to decode image data ({error})");
                return;
            }

            if (hasMipmaps && !image.IsCompressed())
            {
                image.GenerateMipmaps();
            }
        }

        ResetStream();
        Adopt(image);
        image.Dispose();
    }

    // godot 4 sets wrap mode on the material/sampler, not the texture, these are only stored
    public void SetWrapMode(TextureWrapMode wrapU, TextureWrapMode wrapV)
    {
        _wrapU = wrapU;
        _wrapV = wrapV;
    }

    public TextureWrapMode WrapModeU => _wrapU;

    public TextureWrapMode WrapModeV => _wrapV;

    public override void Unload()
    {
        ResetStream();
        if (_godotTexture != null)
        {
            _godotTexture.Dispose();
            _godotTexture = null!;
        }
        NoteHeld(0);
    }
}
