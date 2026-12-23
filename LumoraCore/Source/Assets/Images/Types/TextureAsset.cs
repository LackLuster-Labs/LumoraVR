// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Threading.Tasks;
using Lumora.Core.Logging;

namespace Lumora.Core.Assets;

public class TextureAsset : ImplementableAsset<ITextureAssetHook>
{
    private byte[] _pixelData = null!;
    private byte[][] _mipLevels = Array.Empty<byte[]>();
    // token for the bytes behind an address that doesn't name its content, part of the GPU cache key
    private string? _sourceToken;
    private int _width;
    private int _height;
    private bool _hasMipmaps;

    // longest edge in px of the best rung the renderer has, -1 = nothing delivered yet
    // only this plus the TryClaimRank check stops a progressive load going BACKWARDS, fragile as fuck
    private int _deliveredRank = -1;
    private readonly object _deliveryLock = new();

    // set for lumora addresses, the hash its variants are registered and filed under
    private string? _cloudHash;

    private System.Threading.CancellationTokenSource? _ladderCancel;

    private System.Threading.CancellationToken LadderToken =>
        System.Threading.LazyInitializer.EnsureInitialized(ref _ladderCancel, () => new System.Threading.CancellationTokenSource()).Token;

    // retain the delivered URI and decode settings so CPU pixels can be recovered after eviction - xlinka
    private sealed record ReadbackSource(string? BaseUri, string? VariantUri, TextureVariantId? Variant, bool Hdr,
        int Width, int Height, int Levels, int Version, int Cap, bool BundledIcon = false);

    private ReadbackSource? _readback;
    private TexturePixels? _heldSnapshot;

    // levels this load decoded that nothing outside it holds, they go back to PixelBuffers once the renderer has its
    // copy. never set for half floats, CappedImageDecoder shares those between loads -xlinka
    private bool _levelsOwned;

    public int Width => _width;

    // FrameSheet layout = frame count, frames per row, per-frame duration, average fps for players that run at one
    // speed
    // 1 frame and no fps for a still
    public int AnimationFrames { get; private set; } = 1;
    public int AnimationColumns { get; private set; } = 1;
    public float AnimationFps { get; private set; }
    public int[]? AnimationDurationsMs { get; private set; }

    // one frame's size in the file, independent of this machine's cap so it matches on every peer. Width/Height for a still
    public int FrameWidth => AnimationFrames > 1 && _frameWidth > 0 ? _frameWidth : _width;
    public int FrameHeight => AnimationFrames > 1 && _frameHeight > 0 ? _frameHeight : _height;
    private int _frameWidth;
    private int _frameHeight;

    public int AnimationFrameAt(double seconds) => AnimationFrames > 1 ? FrameSheet.FrameAt(AnimationDurationsMs, seconds) : 0;

    // frame rect on the sheet in UV, whole picture for a still
    public Math.Rect AnimationFrameRect(int frame) => FrameSheet.FrameRect(frame, AnimationFrames, AnimationColumns);

    public int Height => _height;

    public TextureProfile Profile => (TargetVariant as TextureVariantDescriptor)?.Profile ?? TextureProfile.Slot;

    // filter and wrap that override the material slot's. null wrap leaves both axes to the slot, a Slot axis just
    // that one
    // file textures carry it in their variant, anything else sets it through SetSampling
    public TextureFilter Filter => _filter ?? (TargetVariant as TextureVariantDescriptor)?.Filter ?? TextureFilter.Slot;
    public (TextureWrapMode U, TextureWrapMode V)? SlotWrap
    {
        get
        {
            var wrap = _wrap ?? (TargetVariant is TextureVariantDescriptor d ? (d.WrapU, d.WrapV) : (TextureWrapMode.Slot, TextureWrapMode.Slot));
            return wrap.Item1 == TextureWrapMode.Slot && wrap.Item2 == TextureWrapMode.Slot ? null : wrap;
        }
    }

    private TextureFilter? _filter;
    private (TextureWrapMode U, TextureWrapMode V)? _wrap;

    public void SetSampling(TextureFilter filter, TextureWrapMode wrapU, TextureWrapMode wrapV)
    {
        _filter = filter;
        _wrap = (wrapU, wrapV);
    }

    // procedural textures always hold pixels, loaded ones only until the renderer has its copy
    // read through TryGetPixels either way
    public bool HoldsPixels => _mipLevels.Length > 0 && _mipLevels[0] != null;

    public bool CanReadPixels => HoldsPixels || _readback != null;

    // mip levels a read returns. 1 = base only, the renderer may still generate mips from it
    public int ReadableLevels => HoldsPixels ? _mipLevels.Length : _readback?.Levels ?? 0;

    // null while decoding, a null starts the decode so a later call has pixels
    // always null on a camera or video texture
    public TexturePixels? TryGetPixels() => TexturePixelCache.TryGet(this);

    public Task<TexturePixels?> GetPixelsAsync() => TexturePixelCache.GetAsync(this);

    internal bool CanDecodeAgain => _readback != null;

    // a reader holding the levels keeps them out of PixelBuffers for good
    internal TexturePixels? HeldPixels()
    {
        lock (_deliveryLock)
        {
            var levels = _mipLevels;
            if (levels.Length == 0 || levels[0] == null)
                return null;
            var snapshot = _heldSnapshot;
            if (snapshot != null && ReferenceEquals(snapshot.Levels, levels))
                return snapshot;
            snapshot = new TexturePixels(levels, _width, _height, PixelFormat, Version);
            _heldSnapshot = snapshot;
            _levelsOwned = false;
            return snapshot;
        }
    }

    public bool HasMipmaps => _hasMipmaps;

    // RGBA8 except float sources, which are RGBA half. check this before reading pixels as bytes per channel -xlinka
    public TextureFormatKind PixelFormat { get; private set; } = TextureFormatKind.RGBA8;

    public long MemorySize
    {
        get
        {
            if (_mipLevels.Length > 1)
            {
                long total = 0;
                foreach (var level in _mipLevels)
                    total += level?.LongLength ?? 0;
                return total;
            }
            return _pixelData?.LongLength ?? 0;
        }
    }

    // null for a procedural texture that hasn't been analyzed
    public TextureMetadata? Metadata { get; private set; }

    // null when the source loaded directly
    public TextureVariantId? LoadedVariant { get; private set; }

    public bool IsVariant => LoadedVariant is { IsOriginal: false };

    // the picture's full size as recorded beside it, 0 until known
    // AvatarMemory needs what it would cost at full while a smaller rung is loaded
    public int SourceWidth { get; private set; }
    public int SourceHeight { get; private set; }

    public bool IsMSDF { get; set; }

    // matches the font's msdf_pixel_range, only used when IsMSDF
    public int MsdfPixelRange { get; set; } = 8;

    // WHERE A TEXTURE LOAD ACTUALLY ENDS
    // every exit logs itself so an "enter" with no matching exit is a hung load. capped for long sessions -xlinka
    private static int _traceCount;

    private long _traceStart;

    private void TraceLoad(string stage)
    {
        if (!Logger.EnableDebug)
            return;
        // ms since this texture's own enter, so a slow stage shows up on its own line
        if (_traceStart == 0)
            _traceStart = System.Diagnostics.Stopwatch.GetTimestamp();
        long ms = (System.Diagnostics.Stopwatch.GetTimestamp() - _traceStart) * 1000 / System.Diagnostics.Stopwatch.Frequency;

        // cap is STATIC and a few hundred UI textures load before any import
        // so a low cap is pissed away before the textures you care about even turn up -xlinka
        if (System.Threading.Interlocked.Increment(ref _traceCount) > 2500)
            return;
        var url = AssetURL?.OriginalString ?? "?";
        Logger.Debug($"TextureAsset[{(url.Length > 14 ? url.Substring(url.Length - 14) : url)}] +{ms}ms {stage}");
    }

    protected override async Task LoadSelf()
    {
        Loading(1);
        try
        {
            await LoadPictureAsync().ConfigureAwait(false);
        }
        finally
        {
            Loading(-1);
        }
    }

    private async Task LoadPictureAsync()
    {
        TraceLoad("enter");
        var descriptor = TargetVariant as TextureVariantDescriptor ?? TextureVariantDescriptor.Default;
        int cap = HardCap(descriptor);
        if (cap != descriptor.MaxSize)
            descriptor = descriptor with { MaxSize = cap };

        var db = Engine?.LocalDB;
        _cloudHash = AssetURL?.Scheme == Persistence.CloudAssetPacker.CloudScheme ? CloudVariants.HashOf(AssetURL) : null;
        var baseUri = AssetURL?.Scheme == "local" ? AssetURL.OriginalString
            : _cloudHash != null ? CloudVariants.BaseUri(db, _cloudHash) : null;
        bool cloudOnly = _cloudHash != null && (baseUri == null || !db!.Exists(baseUri));
        TextureMetadata? sourceMeta = null;

        if (db != null && baseUri != null)
        {
            // the only await before the source gather, meshes skip this step. a trace that stops between these two
            // lines hung here
            TraceLoad("asking for metadata");
            if (_cloudHash != null)
                await CloudVariants.EnsureMetadataAsync(db, baseUri, _cloudHash).ConfigureAwait(false);
            sourceMeta = await TextureVariantStore.TryLoadMetadataAsync(db, baseUri, AssetManager).ConfigureAwait(false);
            if (Logger.EnableDebug)
                TraceLoad($"metadata {(sourceMeta == null ? "none" : sourceMeta.Width + "x" + sourceMeta.Height)}");
            if (sourceMeta != null && TextureVariantStore.MayBeAnimated(db, baseUri, sourceMeta))
            {
                // metadata from before frame counts on a format that can animate, read the file once and the decode
                // records the count
                sourceMeta = null;
            }
            else if (sourceMeta == null || sourceMeta.Width <= 0)
            {
                if (!cloudOnly)
                    TextureVariantStore.EnsureGeneratedInBackground(db, baseUri, descriptor.IsNormalMap, descriptor.GenerateMipmaps, LadderToken);
                sourceMeta = null;
            }
            if (sourceMeta != null)
            {
                SourceWidth = sourceMeta.Width;
                SourceHeight = sourceMeta.Height;
            }
        }

        Task<byte[]>? prefetch = null;

        // ladder is RGBA8 stills only, HDR or animated sources load from their own bytes
        if (db != null && baseUri != null && sourceMeta != null && !sourceMeta.IsHdr && !sourceMeta.IsAnimated)
        {
            var chain = TextureLoadChain.Build(sourceMeta.Width, sourceMeta.Height, descriptor);
            if (_cloudHash != null && !chain.TrueForAll(id => id.IsOriginal || db.Exists(TextureVariantStore.GetVariantUri(baseUri, id.Storage)!)))
                await CloudVariants.ListAsync(_cloudHash).ConfigureAwait(false);
            for (int i = 0; i < chain.Count; i++)
            {
                var id = chain[i];
                if (id.IsOriginal || db.Exists(TextureVariantStore.GetVariantUri(baseUri, id.Storage)!))
                    continue;
                if (_cloudHash != null)
                {
                    chain[i] = CloudVariants.ReadableVariant(_cloudHash, id);
                    if (CloudVariants.IsRegistered(_cloudHash, chain[i])) continue;
                }
                var legacy = new TextureVariantId(id.MaxSize, id.Mipmaps, id.Compression, version: 1);
                if (db.Exists(TextureVariantStore.GetVariantUri(baseUri, legacy.Storage)!))
                    chain[i] = legacy;
            }
            var target = chain[chain.Count - 1];
            var targetUri = ResolveReachableVariantUri(db, baseUri, target);
            bool cached = SkipPreviewRungs(db, baseUri, target, sourceMeta, descriptor);

            // exact rung already compressed on this machine goes straight from that copy to the GPU, decoding first
            // is wasted work
            // a rung needs its own file here so its pixels can be read later. with ready copies on, a registered cloud
            // rung does too, a readback fetches it, and a rung target's copy only ever lands where its rung is registered
            if (cached && (target.IsOriginal || (targetUri != null && (db.Exists(targetUri) || (_cloudHash != null && GpuRungs.Reading))))
                && await InTurn(release => TryDeliverCachedAsync(db, baseUri, target, targetUri, sourceMeta, descriptor, release)).ConfigureAwait(false))
            {
                TraceLoad("exit: delivered from the GPU cache");
                return;
            }

            // a server only loads a picture something reads, straight to the exact one - xlinka
            bool previews = chain.Count > 1 && !cached && !Lumora.Core.Engine.IsDedicatedServer;

            // peer-owned or cloud with no local original = one gather at a time, small rung first, both at once share
            // a pipe
            // locally owned = gather is a disk read, start the exact one under the previews -xlinka
            bool remote = !TextureVariantStore.IsOwnedLocally(db, baseUri) || cloudOnly;
            if (previews && !remote)
                prefetch = targetUri != null ? GatherVariant(db, targetUri, target) : GatherSource(db, baseUri);

            if (previews)
            {
                bool delivered = false;
                for (int i = 0; i < chain.Count - 1; i++)
                {
                    using var ask = AskFor(sourceMeta, final: false);
                    delivered |= await TryDeliverVariantAsync(db, baseUri, chain[i], sourceMeta, descriptor, null, final: false)
                        .ConfigureAwait(false);
                }

                // every rung missing on an asset we own = an import older than the cheap rung. queue a fill so the
                // next load has a preview
                // generation is deduped, calling this a lot is free
                if (!delivered && !remote)
                    TextureVariantStore.EnsureGeneratedInBackground(db, baseUri, descriptor.IsNormalMap, descriptor.GenerateMipmaps, LadderToken);
            }

            // an original already on this machine is a disk read, never worth a download, and it may be prefetching
            if (!cached && cloudOnly && prefetch == null
                && await TryDeliverReadyCopyAsync(db, baseUri, target, targetUri, sourceMeta, descriptor).ConfigureAwait(false))
            {
                TraceLoad("exit: delivered the ready GPU copy");
                return;
            }

            if (Logger.EnableDebug)
                TraceLoad($"variant path previews={previews} targetUri={targetUri != null}");
            if (targetUri != null)
            {
                using var ask = AskFor(sourceMeta, final: true);
                var delivery = TryDeliverVariantAsync(db, baseUri, target, sourceMeta, descriptor, prefetch, final: true);
                prefetch = null;
                if (await delivery.ConfigureAwait(false))
                {
                    TraceLoad("exit: delivered variant");
                    return;
                }
            }
        }

        TraceLoad("gathering source");
        // a file already on this machine is read once a turn is free. read up front, every picture waiting for a turn
        // held its whole file, half a gigabyte of them at a big world's load peak. a transfer still starts at once -xlinka
        byte[]? bytes = null;
        bool downloaded = prefetch == null && db != null && baseUri != null && !db.Exists(baseUri);
        if (prefetch != null || db == null || baseUri == null || !db.Exists(baseUri))
        {
            using (AskFor(sourceMeta, final: true))
                bytes = await (prefetch ?? GatherSource(db, baseUri)).ConfigureAwait(false);
            prefetch = null;
            if (!Gathered(bytes))
                return;
            bytes = await HoldOrLeaveOnDisk(bytes!, db, baseUri).ConfigureAwait(false);
        }
        long held = bytes?.LongLength ?? 0;

        // the closure lives until upload, the decoder only needs the file till it's made the pixels
        try
        {
            await InTurn(async release =>
            {
                System.Threading.Interlocked.Add(ref _heldWaiting, -held);
                held = 0;
                if (bytes == null)
                {
                    using (AskFor(sourceMeta, final: true))
                        bytes = await GatherSource(db, baseUri).ConfigureAwait(false);
                    if (!Gathered(bytes))
                        return;
                }
                var delivery = DeliverSourceAsync(bytes!, descriptor, sourceMeta, baseUri, release);
                bytes = Array.Empty<byte>();
                await delivery.ConfigureAwait(false);
            }, downloaded ? this : null).ConfigureAwait(false);
        }
        finally
        {
            System.Threading.Interlocked.Add(ref _heldWaiting, -held);
        }
    }

    // A DOWNLOADED ORIGINAL WAITS ON DISK
    // a joiner's downloads land at once and every one held its whole file till a decode turn was free, the files of a
    // big world piled up in memory behind the six turns. up to this many bytes wait in memory, past it a download whose
    // copy is filed waits on disk and the turn reads it back like any picture already here -xlinka
    private static long _heldWaiting;
    private static long HeldWaitingCap => Lumora.Core.Engine.UseConstrainedResources ? 64L << 20 : 256L << 20;

    private async Task<byte[]?> HoldOrLeaveOnDisk(byte[] bytes, LocalDB? db, string? baseUri)
    {
        long size = bytes.LongLength;
        if (db != null && baseUri != null && DeliveryTurns.Free == 0
            && System.Threading.Interlocked.Read(ref _heldWaiting) + size > HeldWaitingCap)
        {
            if (_cloudHash != null)
                await CloudVariants.FiledAsync(_cloudHash).ConfigureAwait(false);
            if (db.Exists(baseUri))
                return null;
        }
        System.Threading.Interlocked.Add(ref _heldWaiting, size);
        return bytes;
    }

    private bool Gathered(byte[]? bytes)
    {
        if (Logger.EnableDebug)
            TraceLoad($"gathered {(bytes?.Length ?? -1)} bytes");
        if (bytes != null && bytes.Length > 0)
            return true;
        // a delivered preview is usable. failing the asset would pull it off screen for nothing, so stay on that rung
        if (_deliveredRank >= 0)
        {
            Logger.Warn($"TextureAsset: no source data for {AssetURL}; staying on the {_deliveredRank}px rung");
            AskAgainAfterBlip();
            return false;
        }
        FailLoad($"No image data gathered for {AssetURL}");
        return false;
    }

    private async Task DeliverSourceAsync(byte[] bytes, TextureVariantDescriptor descriptor, TextureMetadata? sourceMeta, string? baseUri,
        Action release)
    {
        bool normalMap = descriptor.IsNormalMap || (sourceMeta?.IsNormalMap ?? false);

        if (TextureMetadata.DetectHdr(bytes))
        {
            await LoadHdrSourceAsync(bytes, descriptor, normalMap, baseUri, sourceMeta).ConfigureAwait(false);
            return;
        }

        int width, height;
        FrameSheet? sheet;
        bool reduced = false;
        byte[]? rgba;
        try
        {
            // this runs on whatever shit thread finished the gather so pick the decode thread explicitly -xlinka
            var decoded = await DecodeOffThread(() => DecodePicture(bytes, descriptor.MaxSize, descriptor.BundledIcon)).ConfigureAwait(false);
            reduced = decoded.Reduced;
            rgba = decoded.Pixels;
            width = decoded.Width;
            height = decoded.Height;
            sheet = decoded.Sheet;
        }
        catch (Exception ex)
        {
            if (_deliveredRank >= 0)
            {
                Logger.Warn($"TextureAsset: cannot decode {AssetURL} ({ex.Message}); staying on the {_deliveredRank}px rung");
                return;
            }
            FailLoad($"Failed to decode image {AssetURL}: {ex.Message}");
            return;
        }

        if (rgba == null || width <= 0 || height <= 0)
        {
            if (_deliveredRank >= 0)
                return;
            FailLoad($"Failed to decode image {AssetURL}: no pixels");
            return;
        }

        int mipCount = descriptor.GenerateMipmaps ? TextureMetadata.FullMipCount(width, height) : 1;
        var metadata = TextureMetadata.Analyze(
            rgba, width, height, mipCount,
            bytes.LongLength,
            descriptor.GenerateMipmaps
                ? TextureMetadata.ComputeGpuBytes(TextureFormatKind.RGBA8, width, height, mipCount)
                : (long)width * height * 4,
            TextureMetadata.DetectSRgb(bytes),
            normalMap);
        if (sheet != null)
            metadata = metadata.WithFrames(TextureVariantStore.SourceFrames(bytes));

        // first analysis, file what this load measured for the next one. animated sources are filed at frame size
        var db = Engine?.LocalDB;
        if (sourceMeta == null && db != null && baseUri != null && TextureVariantStore.IsOwnedLocally(db, baseUri))
        {
            int sourceWidth = width, sourceHeight = height;
            if (sheet != null)
                (sourceWidth, sourceHeight) = (sheet.FrameWidth, sheet.FrameHeight);
            if (sheet != null || !reduced || ImageHeader.TryProbe(bytes, out _, out sourceWidth, out sourceHeight))
                _ = TextureVariantStore.RecordAnalysisAsync(db, baseUri, metadata, sourceWidth, sourceHeight);
        }

        // nothing on screen yet, push a small copy first so something shows while the full one is filtered and compressed
        var preview = _deliveredRank < 0 && sheet == null && !Lumora.Core.Engine.IsDedicatedServer ? SubmitPreview(rgba, width, height, metadata) : null;

        // reduced under the cap = the rung of that size, decoded from source
        var original = new TextureVariantId(reduced ? descriptor.MaxSize : 0, descriptor.GenerateMipmaps, descriptor.Compression);
        if (!TryClaimRank(System.Math.Max(width, height)))
        {
            if (sheet == null)
                PixelBuffers.Return(rgba);
            return;
        }

        _sourceToken = TextureGpuCache.NamesItsContent(AssetURL?.OriginalString) ? null : TextureGpuCache.SourceToken(bytes);
        bytes = Array.Empty<byte>();
        Metadata = metadata;
        LoadedVariant = original;

        SetAnimation(sheet);
        var prepared = NextPrepared();
        // a frame sheet's pixels belong to the sheet
        CheckRgba(rgba, width, height);
        Assign(new[] { rgba }, width, height, descriptor.GenerateMipmaps, TextureFormatKind.RGBA8, owned: sheet == null,
            generateMipmaps: descriptor.GenerateMipmaps);
        rgba = null;
        int version = Version;
        _readback = new ReadbackSource(baseUri, null, null, false, width, height, 1, version, descriptor.MaxSize, descriptor.BundledIcon);
        Hook?.SetWrapMode(descriptor.WrapU, descriptor.WrapV);

        // UploadData only QUEUES so returning first fires the one load-complete notification while Hook.IsValid is
        // false
        // the material then binds a null albedo, nothing re-binds it, fucking white body -xlinka
        if (Logger.EnableDebug)
            TraceLoad($"decoded {width}x{height}, awaiting GPU upload (hook={Hook != null})");
        if (Hook != null)
        {
            var landed = Hook.WaitForUploadAsync();
            if (preview != null)
            {
                await Task.WhenAny(preview, landed).ConfigureAwait(false);
                if (preview.IsCompleted && !landed.IsCompleted)
                    ReportPartiallyLoaded();
            }
            await LetGoAsync(prepared, landed, version, release).ConfigureAwait(false);
            await landed.ConfigureAwait(false);
        }
        ReleaseCpuCopy(version);
        TraceLoad("exit: uploaded");
    }

    // no edge comes out above cap, see CappedImageDecoder. animated sources become a FrameSheet under the same cap
    // fewer pixels per frame never fewer frames. a single-frame file decodes as a still, Sheet null
    internal static (byte[]? Pixels, int Width, int Height, FrameSheet? Sheet, bool Reduced) DecodePicture(byte[] bytes, int cap, bool icon)
    {
        if (icon && (cap <= 0 || cap >= 128) && TextureVariantStore.IconDecoder is { } decodeIcon
            && decodeIcon(bytes, out int width, out int height) is { } rgba
            && (cap <= 0 || System.Math.Max(width, height) <= cap))
            return (rgba, width, height, null, false);
        FrameSheet? sheet = null;
        var animated = TextureVariantStore.AnimatedDecoder;
        if (GifDecoder.IsGif(bytes) && GifDecoder.CountFrames(bytes, 2) > 1)
            sheet = GifDecoder.DecodeSheet(bytes, cap);
        else if (animated != null && WebpStill.CountFrames(bytes, 2) > 1)
            sheet = animated(bytes, cap);
        if (sheet != null && sheet.Frames > 1)
            return (sheet.Pixels, sheet.Width, sheet.Height, sheet, sheet.Reduced);
        var pixels = CappedImageDecoder.DecodeRgba(bytes, cap, out int w, out int h, out int sourceWidth, out int sourceHeight);
        return (pixels, w, h, null, w != sourceWidth || h != sourceHeight);
    }

    private void SetAnimation(FrameSheet? sheet)
    {
        bool animated = sheet != null && sheet.Frames > 1;
        _frameWidth = animated ? sheet!.FrameWidth : 0;
        _frameHeight = animated ? sheet!.FrameHeight : 0;
        AnimationColumns = animated ? sheet!.Columns : 1;
        AnimationDurationsMs = animated ? sheet!.DurationsMs : null;
        AnimationFps = animated ? sheet!.Fps : 0f;
        AnimationFrames = animated ? sheet!.Frames : 1;
    }

    // provider's cap clamped to this machine's. the setting is a memory ceiling, a requested size never gets past it
    private static int HardCap(TextureVariantDescriptor descriptor)
    {
        int ceiling = EngineSettings.MaxTextureSize;
        int asked = descriptor.MaxSize;
        return ceiling > 0 && (asked <= 0 || asked > ceiling) ? ceiling : asked;
    }

    // no ladder, preview rung or resolution cap, theyre RGBA8 mechanisms and an RGBA8 copy of a radiance map is
    // clipped
    // decode failure fails the load, the 8-bit fallback would put that shit clipped picture on screen -xlinka
    private async Task LoadHdrSourceAsync(byte[] bytes, TextureVariantDescriptor descriptor, bool normalMap, string? baseUri,
        TextureMetadata? sourceMeta)
    {
        int width, height, sourceWidth, sourceHeight;
        byte[]? half;
        try
        {
            var decoded = await DecodeOffThread(() =>
            {
                var pixels = CappedImageDecoder.DecodeRgbaHalf(bytes, descriptor.MaxSize, out int w, out int h, out int sw, out int sh);
                return (Pixels: pixels, Width: w, Height: h, SourceWidth: sw, SourceHeight: sh);
            }).ConfigureAwait(false);
            half = decoded.Pixels;
            width = decoded.Width;
            height = decoded.Height;
            sourceWidth = decoded.SourceWidth;
            sourceHeight = decoded.SourceHeight;
        }
        catch (Exception ex)
        {
            FailLoad($"Failed to decode HDR image {AssetURL}: {ex.Message}");
            return;
        }

        if (half == null || width <= 0 || height <= 0)
        {
            FailLoad($"Failed to decode HDR image {AssetURL}: no pixels");
            return;
        }
        bool reduced = width != sourceWidth || height != sourceHeight;

        int mipCount = descriptor.GenerateMipmaps ? TextureMetadata.FullMipCount(width, height) : 1;
        var metadata = TextureMetadata.AnalyzeHalf(
            half, width, height, mipCount,
            bytes.LongLength,
            TextureMetadata.ComputeGpuBytes(TextureFormatKind.RGBA16F, width, height, mipCount),
            normalMap);

        // filed from this decode so the import's ladder worker finds it and never decodes the picture again
        var db = Engine?.LocalDB;
        if (sourceMeta == null && db != null && baseUri != null && TextureVariantStore.IsOwnedLocally(db, baseUri))
            _ = TextureVariantStore.RecordAnalysisAsync(db, baseUri, metadata, sourceWidth, sourceHeight);

        if (!TryClaimRank(System.Math.Max(width, height)))
            return;

        _sourceToken = TextureGpuCache.NamesItsContent(AssetURL?.OriginalString) ? null : TextureGpuCache.SourceToken(bytes);
        Metadata = metadata;
        LoadedVariant = new TextureVariantId(reduced ? descriptor.MaxSize : 0, descriptor.GenerateMipmaps, descriptor.Compression);

        SetHdrImageData(half, width, height, descriptor.GenerateMipmaps);
        int version = Version;
        _readback = new ReadbackSource(baseUri, null, null, true, width, height, 1, version, descriptor.MaxSize);
        Hook?.SetWrapMode(descriptor.WrapU, descriptor.WrapV);

        if (Hook != null)
            await Hook.WaitForUploadAsync().ConfigureAwait(false);
        ReleaseCpuCopy(version);
    }

    private Task<byte[]> StartGather(Uri url) => AssetManager.RequestGather(url);

    // the first rung that gets anything on screen goes with the meshes, every later one is a better copy of something
    // already showing and waits behind whatever still shows nothing -xlinka
    private Lumora.Nexus.Cloud.Cdn.ContentAsk.Scope AskFor(TextureMetadata? sourceMeta, bool final)
    {
        var urgency = _deliveredRank < 0 ? Lumora.Nexus.Cloud.Cdn.ContentUrgency.FirstLook
            : final ? Lumora.Nexus.Cloud.Cdn.ContentUrgency.Final : Lumora.Nexus.Cloud.Cdn.ContentUrgency.Refine;
        return Lumora.Nexus.Cloud.Cdn.ContentAsk.Use(urgency, this, final ? sourceMeta?.SourceBytes ?? 0 : 0);
    }

    // A BLIP IS NOT A MISSING PICTURE
    // a cloud fetch that failed while the link or the service hiccuped left the picture on its small rung for the rest of
    // the run, 36 of them after one frozen join. ask again later each time and only once the service answers, till the
    // full one lands or the picture goes. a part the service says it hasn't stays where it is - xlinka
    private const int MostBlipRetries = 8;
    private int _blipRetries;

    private void AskAgainAfterBlip()
    {
        var hash = _cloudHash;
        if (hash == null || CloudVariants.IsMissing(hash))
            return;
        int attempt = System.Threading.Interlocked.Increment(ref _blipRetries);
        if (attempt > MostBlipRetries)
            return;
        var token = LadderToken;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(Lumora.Nexus.Cloud.Cdn.ContentCache.WaitAfter(attempt), token).ConfigureAwait(false);
                while (!Lumora.Nexus.Cloud.Cdn.Connectivity.IsOnline)
                    await Task.Delay(Lumora.Nexus.Cloud.Cdn.Connectivity.CheckInterval, token).ConfigureAwait(false);
                if (token.IsCancellationRequested || ActiveRequestCount == 0
                    || LoadState is not (AssetLoadState.PartiallyLoaded or AssetLoadState.FullyLoaded))
                    return;
                Logger.Debug($"TextureAsset: asking again for the full {AssetURL} (try {attempt}), it stayed on the {_deliveredRank}px rung");
                Loading(1);
                try
                {
                    using var ask = Lumora.Nexus.Cloud.Cdn.ContentAsk.Use(Lumora.Nexus.Cloud.Cdn.ContentUrgency.Final, this);
                    await LoadPictureAsync().ConfigureAwait(false);
                }
                finally
                {
                    Loading(-1);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                Logger.Warn($"TextureAsset: asking again for {AssetURL} failed: {ex.Message}");
            }
        });
    }

    // original. a cloud address has no machine to gather from, so use the local copy or fetch it from the service and keep it
    private Task<byte[]> GatherSource(LocalDB? db, string? baseUri)
    {
        if (_cloudHash == null)
            return StartGather(AssetURL!);
        if (db != null && baseUri != null && db.Exists(baseUri))
            return StartGather(new Uri(baseUri));
        return FetchCloudOriginal(db, _cloudHash);
    }

    // missing rung comes from the service for cloud textures, from the owner otherwise
    private Task<byte[]> GatherVariant(LocalDB db, string variantUri, TextureVariantId id) =>
        _cloudHash != null && !db.Exists(variantUri) ? FetchCloudVariant(_cloudHash, id) : StartGather(new Uri(variantUri));

    private static async Task<byte[]> FetchCloudOriginal(LocalDB? db, string hash) =>
        (await CloudVariants.FetchOriginalAsync(db, hash).ConfigureAwait(false))!;

    private static async Task<byte[]> FetchCloudVariant(string hash, TextureVariantId id) =>
        (await CloudVariants.FetchVariantAsync(hash, id).ConfigureAwait(false))!;

    private string? ResolveReachableVariantUri(LocalDB db, string baseUri, TextureVariantId id)
    {
        if (id.IsOriginal)
            return null;

        var uri = TextureVariantStore.GetVariantUri(baseUri, id.Storage);
        if (uri == null)
            return null;

        if (db.Exists(uri))
            return uri;

        // cloud rung is only worth fetching if the uploader registered it
        if (_cloudHash != null)
            return CloudVariants.IsRegistered(_cloudHash, id) ? uri : null;

        if (TextureVariantStore.IsOwnedLocally(db, baseUri) || Networking.Session.SessionAssetTransferer.ForLocalAsset(baseUri) == null)
            return null;

        return uri;
    }

    // a picture kept uncompressed has its renderer copy cached too, past a megapixel
    private bool SkipPreviewRungs(LocalDB db, string baseUri, TextureVariantId target, TextureMetadata sourceMeta, TextureVariantDescriptor descriptor)
    {
        if (descriptor.Compression is not (TextureCompressionKind.Block or TextureCompressionKind.None))
            return false;

        var (width, height) = target.ResolveSize(sourceMeta.Width, sourceMeta.Height);
        int mipCount = descriptor.GenerateMipmaps ? TextureMetadata.FullMipCount(width, height) : 1;
        string intent = TextureGpuCache.Intent(
            sourceMeta.HasAlpha, descriptor.IsNormalMap || sourceMeta.IsNormalMap, sourceMeta.IsHdr);
        // keyed like Upload, by the requested address
        // an address that doesn't name its content can't vouch for a cached blob before its bytes are read
        string uri = AssetURL?.OriginalString ?? baseUri;
        if (!TextureGpuCache.NamesItsContent(uri) && _sourceToken == null)
            return false;
        return TextureGpuCache.IsCached(db, CacheIdentity(uri), target, width, height, mipCount, intent);
    }

    private string CacheIdentity(string uri) => _sourceToken == null ? uri : uri + "#" + _sourceToken;

    // gather = a transfer already in flight for this rung's address, null to start one here
    private async Task<bool> TryDeliverVariantAsync(
        LocalDB db,
        string baseUri,
        TextureVariantId id,
        TextureMetadata sourceMeta,
        TextureVariantDescriptor descriptor,
        Task<byte[]>? gather,
        bool final)
    {
        var variantUri = gather != null ? TextureVariantStore.GetVariantUri(baseUri, id.Storage) : ResolveReachableVariantUri(db, baseUri, id);
        if (variantUri == null)
            return false;

        int rank = TextureLoadChain.Rank(id, System.Math.Max(sourceMeta.Width, sourceMeta.Height));
        if (rank <= _deliveredRank)
            return false;

        bool local = db.Exists(variantUri);
        byte[]? blob;
        try
        {
            blob = await (gather ?? GatherVariant(db, variantUri, id)).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Logger.Warn($"TextureAsset: variant fetch failed for {variantUri}: {ex.Message}");
            return false;
        }

        gather = null;
        return await InTurn(release =>
        {
            var delivery = DeliverVariantAsync(db, baseUri, id, sourceMeta, descriptor, blob, variantUri, local, rank, final, release);
            blob = null;
            return delivery;
        }, local ? null : this).ConfigureAwait(false);
    }

    private async Task<bool> DeliverVariantAsync(LocalDB db, string baseUri, TextureVariantId id, TextureMetadata sourceMeta,
        TextureVariantDescriptor descriptor, byte[]? blob, string variantUri, bool local, int rank, bool final, Action release)
    {
        var data = await DecodeOffThread(() => TextureVariantStore.Decode(blob)).ConfigureAwait(false);
        if (data == null)
        {
            if (blob != null && final)
                Logger.Warn($"TextureAsset: variant {id.Identifier} of {baseUri} is unreadable; using the source");
            return false;
        }

        // peer variants go into the cache under the SAME derived address so the next load finds them locally
        // the generic receive path would re-key by content hash and every session pulls it again, ffs -xlinka
        if (!local && blob != null)
        {
            await db.SaveDerivedAssetAsync(baseUri, id.Storage.Identifier, blob, TextureVariantStore.VariantExtension, received: true)
                .ConfigureAwait(false);
        }

        if (!TryClaimRank(rank))
        {
            foreach (var level in data.Levels)
                PixelBuffers.Return(level);
            return false;
        }

        Metadata = new TextureMetadata
        {
            Width = data.Width,
            Height = data.Height,
            ContentFormat = data.ContentFormat,
            HasAlpha = data.HasAlpha,
            MipCount = data.MipCount,
            SourceBytes = blob?.LongLength ?? 0,
            DecodedBytes = data.DecodedBytes,
            SRgb = sourceMeta.SRgb,
            IsNormalMap = descriptor.IsNormalMap || sourceMeta.IsNormalMap,
            VariantId = id.Identifier,
        };
        LoadedVariant = id;

        var prepared = NextPrepared();
        if (data.Levels.Length == 0)
            throw new ArgumentException("At least the base mip level is required");
        Assign(data.Levels, data.Width, data.Height, data.Levels.Length > 1, TextureFormatKind.RGBA8, owned: true, generateMipmaps: false);
        int version = Version;
        _readback = new ReadbackSource(baseUri, variantUri, id, false, data.Width, data.Height, data.Levels.Length, version, 0);
        blob = null;
        data = null;
        Hook?.SetWrapMode(descriptor.WrapU, descriptor.WrapV);

        if (Hook != null)
        {
            var landed = Hook.WaitForUploadAsync();
            await LetGoAsync(prepared, landed, version, release).ConfigureAwait(false);
            await landed.ConfigureAwait(false);
        }
        ReleaseCpuCopy(version);

        // only after the GPU texture exists, a re-bind while the hook is invalid binds fuck all and never retries
        if (!final)
            ReportPartiallyLoaded();

        return true;
    }

    // null when the image is small enough to go up whole as quickly
    // renderer applies uploads in request order, so this can't land over the full picture
    private Task? SubmitPreview(byte[] rgba, int width, int height, TextureMetadata metadata)
    {
        var hook = Hook;
        if (hook == null || System.Math.Max(width, height) <= TextureVariantId.PreviewSize * 2)
            return null;
        var (previewWidth, previewHeight) = BoxReducer.Fit(width, height, TextureVariantId.PreviewSize);
        var small = BoxReducer.Reduce(rgba, width, height, previewWidth, previewHeight);
        if (!TryClaimRank(System.Math.Max(previewWidth, previewHeight)))
            return null;
        hook.UploadTexture(new TextureUploadRequest
        {
            MipLevels = new[] { small },
            Width = previewWidth,
            Height = previewHeight,
            GenerateMipmaps = true,
            AllowBlockCompression = false,
            HasAlpha = metadata.HasAlpha,
            IsNormalMap = metadata.IsNormalMap,
            SRgb = metadata.SRgb,
        });
        return hook.WaitForUploadAsync();
    }

    // target rung from the renderer's cached copy, compressed or kept whole, no decode
    // false with nothing changed if that copy is missing or unreadable, the caller then delivers pixels as usual
    private async Task<bool> TryDeliverCachedAsync(LocalDB db, string baseUri, TextureVariantId target, string? targetUri,
        TextureMetadata sourceMeta, TextureVariantDescriptor descriptor, Action release)
    {
        var hook = Hook;
        int rank = TextureLoadChain.Rank(target, System.Math.Max(sourceMeta.Width, sourceMeta.Height));
        if (hook == null || rank <= _deliveredRank)
            return false;

        var (width, height) = target.ResolveSize(sourceMeta.Width, sourceMeta.Height);
        int mipCount = descriptor.GenerateMipmaps ? TextureMetadata.FullMipCount(width, height) : 1;
        bool normalMap = descriptor.IsNormalMap || sourceMeta.IsNormalMap;
        var metadata = new TextureMetadata
        {
            Width = width,
            Height = height,
            ContentFormat = sourceMeta.ContentFormat,
            HasAlpha = sourceMeta.HasAlpha,
            MipCount = mipCount,
            SourceBytes = sourceMeta.SourceBytes,
            DecodedBytes = TextureMetadata.ComputeGpuBytes(TextureFormatKind.RGBA8, width, height, mipCount),
            SRgb = sourceMeta.SRgb,
            IsNormalMap = normalMap,
            VariantId = target.IsOriginal ? null : target.Identifier,
        };
        var request = new TextureUploadRequest
        {
            Width = width,
            Height = height,
            GenerateMipmaps = descriptor.GenerateMipmaps,
            AllowBlockCompression = descriptor.Compression == TextureCompressionKind.Block,
            HasAlpha = metadata.HasAlpha,
            IsNormalMap = normalMap,
            SRgb = metadata.SRgb,
            CacheKey = TextureGpuCache.BuildKey(CacheIdentity(AssetURL?.OriginalString ?? baseUri), target, width, height, mipCount,
                TextureGpuCache.Intent(metadata.HasAlpha, normalMap, false)),
            CacheDirectory = db.GetGpuCachePath(),
            Report = ReportUploaded,
        };

        // set before the upload is queued, the renderer reports the format it built into these
        var hadMetadata = Metadata;
        var hadVariant = LoadedVariant;
        Metadata = metadata;
        LoadedVariant = target;
        if (!await hook.UploadCachedAsync(request).ConfigureAwait(false))
        {
            Metadata = hadMetadata;
            LoadedVariant = hadVariant;
            return false;
        }

        TryClaimRank(rank);
        int version;
        lock (_deliveryLock)
        {
            _width = width;
            _height = height;
            _hasMipmaps = mipCount > 1;
            PixelFormat = TextureFormatKind.RGBA8;
            version = ++Version;
        }
        _readback = target.IsOriginal
            ? new ReadbackSource(baseUri, null, null, false, width, height, 1, version, descriptor.MaxSize)
            : new ReadbackSource(baseUri, targetUri, target, false, width, height, mipCount, version, 0);
        hook.SetWrapMode(descriptor.WrapU, descriptor.WrapV);
        var landed = hook.WaitForUploadAsync();
        release();
        await landed.ConfigureAwait(false);
        return true;
    }

    // READY GPU COPY
    // a saved picture can have its whole chain in blocks already for this machine's format family, made by the machine
    // that saved it with the encoder and rule this upload uses. fetched, checked, filed in the gpu cache under this load's
    // own key and delivered like any cache hit, so streaming and the rest never know. anything off and the load carries
    // on as if there was none -xlinka
    private async Task<bool> TryDeliverReadyCopyAsync(LocalDB db, string baseUri, TextureVariantId target, string? targetUri,
        TextureMetadata sourceMeta, TextureVariantDescriptor descriptor)
    {
        try
        {
            return await DeliverReadyCopyAsync(db, baseUri, target, targetUri, sourceMeta, descriptor).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Logger.Warn($"TextureAsset: the ready GPU copy of {AssetURL} failed ({ex.Message}); loading it the usual way");
            return false;
        }
    }

    private async Task<bool> DeliverReadyCopyAsync(LocalDB db, string baseUri, TextureVariantId target, string? targetUri,
        TextureMetadata sourceMeta, TextureVariantDescriptor descriptor)
    {
        var hash = _cloudHash;
        var writer = TextureGpuCache.BlockWriter;
        var family = TextureGpuCache.Family;
        // a rung target's readback reads its registered rung, no rung address = no copy
        if (hash == null || writer == null || family == BlockFamily.None || Hook == null || !GpuRungs.Reading
            || Lumora.Core.Engine.IsDedicatedServer || descriptor.Compression != TextureCompressionKind.Block || !descriptor.GenerateMipmaps
            || (!target.IsOriginal && targetUri == null))
            return false;

        bool normalMap = descriptor.IsNormalMap || sourceMeta.IsNormalMap;
        var expect = GpuRungs.Expect(hash, family, target, sourceMeta.Width, sourceMeta.Height, sourceMeta.HasAlpha, normalMap);
        if (expect == null || TextureLoadChain.Rank(target, System.Math.Max(sourceMeta.Width, sourceMeta.Height)) <= _deliveredRank)
            return false;
        var listed = await CloudVariants.ListAsync(hash).ConfigureAwait(false);
        if (!listed.TryGetValue(expect.Id, out var info) || !GpuRungs.WorthFetching(family, info.Size, sourceMeta.SourceBytes))
            return false;

        byte[]? blob;
        using (AskFor(sourceMeta, final: true))
            blob = await CloudVariants.FetchPartAsync(hash, expect.Id, maxBytes: GpuRungFile.HeaderBytes + GpuRungFile.MaxPlainBytes).ConfigureAwait(false);
        if (blob == null)
            return false;

        return await InTurn(async release =>
        {
            var blocks = await DecodeOffThread(() => GpuRungFile.Read(blob, expect)).ConfigureAwait(false);
            blob = null;
            if (blocks == null)
                return false;
            // the same key TryDeliverCachedAsync reads with
            var key = TextureGpuCache.BuildKey(CacheIdentity(AssetURL?.OriginalString ?? baseUri), target, expect.Width, expect.Height,
                expect.Levels, TextureGpuCache.Intent(expect.HasAlpha, normalMap, false));
            var path = TextureGpuCache.GetPath(db, key);
            bool filed;
            try
            {
                filed = path != null && writer(path, expect.Width, expect.Height, expect.Format, true, blocks);
            }
            finally
            {
                PixelBuffers.Return(blocks);
            }
            return filed && await TryDeliverCachedAsync(db, baseUri, target, targetUri, sourceMeta, descriptor, release).ConfigureAwait(false);
        }).ConfigureAwait(false);
    }

    // DECODED PICTURES IN FLIGHT
    // turn held from decode till the renderer has its copy. gather takes none so a slow transfer never holds one
    // unbounded, decodes outrun uploads and a big world holds gigabytes decoded -xlinka
    private static DeliveryGate? _deliveryTurns;
    private static readonly System.Threading.SemaphoreSlim VrDeliveryTurns = new(2, 2);

    private static DeliveryGate DeliveryTurns => System.Threading.LazyInitializer.EnsureInitialized(ref _deliveryTurns,
        () => new DeliveryGate(Lumora.Core.Engine.UseConstrainedResources ? 2 : System.Math.Clamp(Environment.ProcessorCount / 2, 2, 6)));

    // the wait for the main thread GPU upload holds no turn, a delivery gives it back through release first
    // held through it six textures stuck behind an imports mesh builds blocked every other decode for bloody minutes -xlinka
    // ranked = a picture that came over the wire, it waits in line nearest first, see DeliveryGate. null keeps the line
    private static Task InTurn(Func<Action, Task> delivery, Lumora.Nexus.Cloud.Cdn.IContentRank? ranked = null) =>
        InTurn<bool>(async release =>
        {
            await delivery(release).ConfigureAwait(false);
            return true;
        }, ranked);

    private static async Task<T> InTurn<T>(Func<Action, Task<T>> delivery, Lumora.Nexus.Cloud.Cdn.IContentRank? ranked = null)
    {
        var turns = DeliveryTurns;
        await turns.EnterAsync(ranked).ConfigureAwait(false);
        // Check after the wait so queued downloads also slow down when a VR join starts.
        bool paced = Lumora.Core.Engine.PaceVrLoads;
        if (paced)
            await VrDeliveryTurns.WaitAsync().ConfigureAwait(false);
        int released = 0;
        void Release()
        {
            if (System.Threading.Interlocked.Exchange(ref released, 1) != 0)
                return;
            if (paced)
                VrDeliveryTurns.Release();
            turns.Release();
        }
        try
        {
            return await delivery(Release).ConfigureAwait(false);
        }
        finally
        {
            Release();
        }
    }

    // DOWNLOADED PICTURES DECODE NEAREST FIRST
    // a joiner's downloads all land in the first seconds and took the decode turns in the order they arrived, the
    // thing in front of you behind a picture across the map. a downloaded picture's place in the line goes to the
    // nearest downloaded one waiting, by the rank the renderers publish, read again at every turn so walking up moves a
    // picture forward. a picture already on disk keeps its place, so local loads go exactly as before, and nothing is
    // skipped, a far one gets its turn once the nearer ones are served -xlinka
    private sealed class DeliveryGate
    {
        private readonly object _lock = new();
        private readonly System.Collections.Generic.LinkedList<Waiter> _line = new();
        private int _free;

        public DeliveryGate(int turns) => _free = turns;

        public int Free
        {
            get
            {
                lock (_lock)
                    return _free;
            }
        }

        private sealed class Waiter(Lumora.Nexus.Cloud.Cdn.IContentRank? rank)
        {
            public readonly Lumora.Nexus.Cloud.Cdn.IContentRank? Rank = rank;
            public readonly TaskCompletionSource<bool> Granted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        public Task EnterAsync(Lumora.Nexus.Cloud.Cdn.IContentRank? rank)
        {
            lock (_lock)
            {
                if (_free > 0 && _line.Count == 0)
                {
                    _free--;
                    return Task.CompletedTask;
                }
                var waiter = new Waiter(rank);
                _line.AddLast(waiter);
                return waiter.Granted.Task;
            }
        }

        public void Release()
        {
            Waiter granted;
            lock (_lock)
            {
                var head = _line.First;
                if (head == null)
                {
                    _free++;
                    return;
                }
                if (head.Value.Rank != null)
                {
                    var pick = head;
                    double best = head.Value.Rank.Rank;
                    for (var node = head.Next; node != null; node = node.Next)
                    {
                        if (node.Value.Rank is { } rank && rank.Rank < best)
                        {
                            best = rank.Rank;
                            pick = node;
                        }
                    }
                    // the nearest takes the head's place, the head takes the nearest's, local ones never move
                    if (pick != head)
                        (head.Value, pick.Value) = (pick.Value, head.Value);
                }
                granted = head.Value;
                _line.RemoveFirst();
            }
            granted.Granted.TrySetResult(true);
        }
    }

    // renderer signals here when it has its own copy of the next upload and the CPU side can go
    private Action? _prepared;

    private Task NextPrepared()
    {
        var prepared = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _prepared = () => prepared.TrySetResult(true);
        return prepared.Task;
    }

    // a renderer that never signals is covered by landed, which implies prepared
    private async Task LetGoAsync(Task prepared, Task landed, int version, Action release)
    {
        await Task.WhenAny(prepared, landed).ConfigureAwait(false);
        ReleaseCpuCopy(version);
        release();
    }

    internal static Task LoadsIdle
    {
        get
        {
            lock (_idleLock)
                return _idle.Task;
        }
    }

    private static readonly object _idleLock = new();
    private static int _loading;
    private static TaskCompletionSource<bool> _idle = Idle();

    private static TaskCompletionSource<bool> Idle()
    {
        var idle = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        idle.SetResult(true);
        return idle;
    }

    private static void Loading(int change)
    {
        lock (_idleLock)
        {
            int was = _loading;
            _loading += change;
            if (was == 0 && _loading > 0)
                _idle = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            else if (was > 0 && _loading == 0)
                _idle.TrySetResult(true);
        }
    }

    // the renderer has its copy by now, see TextureUploadRequest.Prepared, so levels nothing else holds go round again
    private void ReleaseCpuCopy(int version)
    {
        if (AssetType != AssetType.Static || _readback == null)
            return;
        byte[][]? giveBack = null;
        lock (_deliveryLock)
        {
            if (Version != version)
                return;
            if (_levelsOwned && _heldSnapshot == null)
                giveBack = _mipLevels;
            _levelsOwned = false;
            _pixelData = null!;
            _mipLevels = Array.Empty<byte[]>();
            _heldSnapshot = null;
        }
        if (giveBack == null)
            return;
        foreach (var level in giveBack)
            PixelBuffers.Return(level);
    }

    // off the world thread, decode waits a delivery turn so mass reads don't all decode at once
    // null when the file is gone or decodes to a different size
    internal async Task<TexturePixels?> DecodeAgainAsync()
    {
        var source = _readback;
        if (source == null)
            return null;
        var db = Engine?.LocalDB;
        var gather = source.Variant is { } id && source.VariantUri != null
            ? db != null ? GatherVariant(db, source.VariantUri, id) : StartGather(new Uri(source.VariantUri))
            : GatherSource(db, source.BaseUri);
        var bytes = await gather.ConfigureAwait(false);
        if (bytes == null || bytes.Length == 0)
            return null;
        return await InTurn(_ => DecodeOffThread(() => DecodeForRead(bytes, source))).ConfigureAwait(false);
    }

    private static TexturePixels? DecodeForRead(byte[] bytes, ReadbackSource source)
    {
        byte[][]? levels;
        int width, height;
        var format = TextureFormatKind.RGBA8;
        if (source.Variant != null)
        {
            var data = TextureVariantStore.Decode(bytes);
            levels = data?.Levels;
            width = data?.Width ?? 0;
            height = data?.Height ?? 0;
        }
        else if (source.Hdr)
        {
            var half = CappedImageDecoder.DecodeRgbaHalf(bytes, source.Cap, out width, out height, out _, out _);
            levels = half == null ? null : new[] { half };
            format = TextureFormatKind.RGBA16F;
        }
        else
        {
            var decoded = DecodePicture(bytes, source.Cap, source.BundledIcon);
            levels = decoded.Pixels == null ? null : new[] { decoded.Pixels };
            width = decoded.Width;
            height = decoded.Height;
        }

        if (levels == null || levels.Length == 0 || width != source.Width || height != source.Height)
        {
            Logger.Warn($"TexturePixels: the file behind a {source.Width}x{source.Height} texture no longer decodes to it");
            return null;
        }
        return new TexturePixels(levels, width, height, format, source.Version);
    }

    // false = something better already landed, the caller drops its payload. a late preview must never overwrite it
    private bool TryClaimRank(int rank)
    {
        lock (_deliveryLock)
        {
            if (rank <= _deliveredRank)
                return false;
            _deliveredRank = rank;
            return true;
        }
    }

    private static void CheckRgba(byte[] pixels, int width, int height)
    {
        if (pixels == null)
            throw new ArgumentNullException(nameof(pixels));
        int expectedSize = width * height * 4;
        if (pixels.Length < expectedSize)
            throw new ArgumentException($"Pixel data too small. Expected at least {expectedSize} bytes, got {pixels.Length}");
    }

    // RGBA8, 4 bytes per pixel
    public void SetImageData(byte[] pixels, int width, int height, bool mipmaps = false)
    {
        CheckRgba(pixels, width, height);
        Assign(new[] { pixels }, width, height, mipmaps, TextureFormatKind.RGBA8, owned: false, generateMipmaps: mipmaps);
    }

    // RGBA half floats, 8 bytes per pixel, rows top-down
    public void SetHdrImageData(byte[] rgbaHalf, int width, int height, bool mipmaps = false)
    {
        if (rgbaHalf == null)
            throw new ArgumentNullException(nameof(rgbaHalf));

        long expectedSize = (long)width * height * 8;
        if (rgbaHalf.LongLength < expectedSize)
            throw new ArgumentException($"Pixel data too small. Expected at least {expectedSize} bytes, got {rgbaHalf.LongLength}");

        Assign(new[] { rgbaHalf }, width, height, mipmaps, TextureFormatKind.RGBA16F, owned: false, generateMipmaps: mipmaps);
    }

    public void SetMipData(byte[][] levels, int width, int height)
    {
        if (levels == null || levels.Length == 0)
            throw new ArgumentException("At least the base mip level is required", nameof(levels));

        Assign(levels, width, height, levels.Length > 1, TextureFormatKind.RGBA8, owned: false, generateMipmaps: false);
    }

    // the one place the levels change, under the delivery lock so a release for an older version never takes these
    private void Assign(byte[][] levels, int width, int height, bool mipmaps, TextureFormatKind format, bool owned, bool generateMipmaps)
    {
        lock (_deliveryLock)
        {
            _mipLevels = levels;
            _pixelData = levels[0];
            _width = width;
            _height = height;
            _hasMipmaps = mipmaps;
            PixelFormat = format;
            _levelsOwned = owned;
            _heldSnapshot = null;
            Version++;
        }

        Upload(generateMipmaps);
    }

    private void Upload(bool generateMipmaps)
    {
        var hook = Hook;
        if (hook == null)
            return;

        var metadata = Metadata;
        string? cacheKey = null;
        string? cacheDirectory = null;

        // only URL-backed textures get a compressed cache slot, a stable URI means the same key is the same pixels
        // procedural textures have no identity to key on
        if (AssetURL != null && metadata != null)
        {
            var db = Engine?.LocalDB;
            if (db != null)
            {
                cacheKey = TextureGpuCache.BuildKey(
                    CacheIdentity(AssetURL.OriginalString), LoadedVariant,
                    metadata.Width, metadata.Height, metadata.MipCount,
                    TextureGpuCache.Intent(metadata.HasAlpha, metadata.IsNormalMap, metadata.IsHdr));
                cacheDirectory = db.GetGpuCachePath();
            }
        }

        hook.UploadTexture(new TextureUploadRequest
        {
            MipLevels = _mipLevels,
            Width = _width,
            Height = _height,
            GenerateMipmaps = generateMipmaps,
            AllowBlockCompression = LoadedVariant?.Compression == TextureCompressionKind.Block,
            HasAlpha = metadata?.HasAlpha ?? true,
            IsNormalMap = metadata?.IsNormalMap ?? false,
            SRgb = metadata?.SRgb,
            IsHdr = PixelFormat == TextureFormatKind.RGBA16F,
            CacheKey = cacheKey,
            CacheDirectory = cacheDirectory,
            Report = ReportUploaded,
            Prepared = System.Threading.Interlocked.Exchange(ref _prepared, null),
        });
    }

    // only place GpuFormat gets set, so VRAM figures downstream are measured, not estimated
    public void ReportUploaded(TextureFormatKind gpuFormat, int mipCount, long gpuBytes)
    {
        var metadata = Metadata;
        if (metadata == null)
            return;
        metadata.GpuFormat = gpuFormat;
        _hasMipmaps = mipCount > 1;
    }

    // the renderer gave up top levels it can read back from its cache or took them back, what the card holds now,
    // null for the whole chain
    // a new upload starts from a fresh record, whole -xlinka
    public void ReportCardBytes(long? bytes)
    {
        var metadata = Metadata;
        if (metadata != null)
            metadata.CardBytes = bytes;
    }

    public static TextureAsset FromRgba(byte[] rgbaData, int width, int height, bool mipmaps = false)
    {
        var texture = new TextureAsset();
        texture.InitializeDynamic();
        texture.SetImageData(rgbaData, width, height, mipmaps);
        return texture;
    }

    public override void Unload()
    {
        SetAnimation(null);
        // whatever the hook may still be reading goes to the collector, not round again
        lock (_deliveryLock)
            _levelsOwned = false;
        _pixelData = null!;
        _mipLevels = Array.Empty<byte[]>();
        _width = 0;
        _height = 0;
        _hasMipmaps = false;
        PixelFormat = TextureFormatKind.RGBA8;
        Metadata = null;
        _sourceToken = null;
        LoadedVariant = null;
        _readback = null;
        _heldSnapshot = null;
        TexturePixelCache.Forget(this);
        System.Threading.Interlocked.Exchange(ref _ladderCancel, null)?.Cancel();
        lock (_deliveryLock)
            _deliveredRank = -1;
        base.Unload();
    }
}
