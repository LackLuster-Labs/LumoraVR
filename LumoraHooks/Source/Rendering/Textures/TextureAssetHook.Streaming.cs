// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Godot;
using Lumora.Core.Assets;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Godot.Hooks;

// Stream compressed mip tails from cache behind the same texture handle and reported size. Full uploads reset to mip zero. - xlinka
public partial class TextureAssetHook
{
    // bumped by every upload asked for, any thread, so a swap from an older picture never lands over a newer one
    private int _contentVersion;
    private TextureStreamSource? _stream;
    private volatile bool _keepWhole;
    private long _streamSaved;
    private static long _streamedSaved;
    private static int _streamedCount;

    internal TextureStreamSource? Stream => _stream;

    internal bool KeptWhole => _keepWhole;

    internal bool StreamListed;

    // the material properties binding this picture, kept by TextureStreaming. main thread
    internal readonly List<(MaterialAssetHook Material, string Property)> StreamBindings = new();

    internal static bool OffMainReady => Volatile.Read(ref _offMain) == 1;

    internal static bool OffMainUnknown => Volatile.Read(ref _offMain) == 0;

    // for good, whatever took the handle might hold it for the pictures whole life. any thread
    internal void KeepWhole()
    {
        if (_keepWhole)
            return;
        _keepWhole = true;
        TextureStreaming.Hurry(this);
    }

    private void ResetStream()
    {
        if (_stream == null)
            return;
        _stream = null;
        TellCard(null);
        if (OS.GetThreadCallerId() == OS.GetMainThreadId())
        {
            NoteStreamed(0);
            TextureStreaming.Drop(this);
            return;
        }
        MainThreadWork.Post("texture stream drop", () =>
        {
            if (_stream != null)
                return;
            NoteStreamed(0);
            TextureStreaming.Drop(this);
        });
    }

    // an upload that came to nothing leaves the picture as it was so whats on the card still streams. main thread
    private void KeepStreamThroughFailedUpload(int version)
    {
        if (_stream != null && version == Volatile.Read(ref _contentVersion))
            _stream.Version = version;
    }

    // a picture under this isn't worth a swap even while nothing samples it
    private const long UnsampledFromBytes = 256L << 10;

    // after a full upload landed, main thread, the picture still alive
    private void RecordStream(TextureUploadRequest request, Image image, int version, bool onDisk)
    {
        if (!TextureStreaming.On || !onDisk || _godotTexture == null || string.IsNullOrEmpty(request.CacheKey)
            || string.IsNullOrEmpty(request.CacheDirectory) || !image.IsCompressed() || !image.HasMipmaps())
            return;
        int width = image.GetWidth(), height = image.GetHeight();
        int drop = TextureStreamMath.MaxDrop(width, height);
        int deep = TextureStreamMath.DeepDrop(width, height);
        int blockBytes = BlockBytesOf(image.GetFormat());
        // under the streaming size it's only worth tracking for when nothing samples it
        if (blockBytes == 0 || (drop <= 0 && (deep <= 0 || image.GetDataSize() < UnsampledFromBytes)))
            return;
        var offsets = TextureStreamMath.Offsets(width, height, blockBytes);
        int levels = image.GetMipmapCount() + 1;
        if (offsets.Length != levels + 1 || offsets[levels] != image.GetDataSize())
            return;
        // the renderers own offsets, read while the picture is here, anything it lays out differently stays whole
        for (int level = 1; level < levels; level++)
        {
            if (image.GetMipmapOffset(level) != offsets[level])
                return;
        }
        _stream = new TextureStreamSource(request.CacheDirectory!, request.CacheKey!, width, height, image.GetFormat(), offsets, version, drop, deep);
        TextureStreaming.Add(this);
    }

    // 4x4 block formats and the bytes in a block, 0 for anything else
    private static int BlockBytesOf(Image.Format format) => format switch
    {
        Image.Format.Dxt1 or Image.Format.RgtcR or Image.Format.Etc or Image.Format.Etc2R11 or Image.Format.Etc2R11S
            or Image.Format.Etc2Rgb8 or Image.Format.Etc2Rgb8A1 => 8,
        Image.Format.Dxt3 or Image.Format.Dxt5 or Image.Format.RgtcRg or Image.Format.BptcRgba or Image.Format.BptcRgbf
            or Image.Format.BptcRgbfu or Image.Format.Etc2Rg11 or Image.Format.Etc2Rg11S or Image.Format.Etc2Rgba8
            or Image.Format.Etc2RaAsRg or Image.Format.Dxt5RaAsRg or Image.Format.Astc4X4 => 16,
        _ => 0,
    };

    // main thread. starts putting `level` on top, landed always runs on the main thread whether it took or not
    // false when it cant start now, an upload on its way, a pin since, nothing to stream
    internal bool StartStreamSwap(int level, Action<TextureAssetHook> landed)
    {
        var source = _stream;
        if (source == null || source.Dead || level == source.Level || (uint)level > (uint)source.DeepDrop || _godotTexture == null
            || (level > 0 && _keepWhole) || !OffMainReady)
            return false;
        // an upload asked for since would only land over this
        int version = Volatile.Read(ref _contentVersion);
        if (version != source.Version)
            return false;

        System.Threading.Tasks.Task.Run(async () =>
        {
            Rid built = default;
            Image? image = null;
            string? failure = null;
            try
            {
                image = ReadStreamLevel(source, level, out failure);
                if (image != null)
                {
                    var swap = await BuildOffMainAsync(image, false, Lumora.Core.Engine.PaceVrLoads).ConfigureAwait(false);
                    built = swap.Built;
                    if (built.IsValid)
                    {
                        image.Dispose();
                        image = null;
                    }
                    else if (level > 0)
                    {
                        // smaller is never worth a main thread build. back to whole still is, the picture is on screen
                        image.Dispose();
                        image = null;
                        failure = "its texture could not be made off the main thread";
                    }
                }
            }
            catch (Exception ex)
            {
                failure = ex.Message;
            }
            long bytes = source.BytesFrom(level);
            MainThreadWork.PostPicture($"texture stream {Math.Max(1, source.Width >> level)}x{Math.Max(1, source.Height >> level)} {source.Format} {bytes >> 10} KB",
                () => FinishStreamSwap(source, level, version, built, image, failure, landed), image != null ? bytes : 0);
        });
        return true;
    }

    private void FinishStreamSwap(TextureStreamSource source, int level, int version, Rid built, Image? image, string? failure,
        Action<TextureAssetHook> landed)
    {
        try
        {
            if (!ReferenceEquals(_stream, source) || _godotTexture == null)
                return;
            if (failure != null)
            {
                source.Dead = true;
                TextureStreaming.TellFailure(source.Width, source.Height, failure);
                return;
            }
            if (Volatile.Read(ref _contentVersion) != version || (level > 0 && _keepWhole))
                return;
            // under the floor only while nothing samples it, checked again now it would land
            if (level > source.MaxDrop && !TextureStreaming.NothingSamples(this))
                return;
            if (!built.IsValid && image != null)
                built = RenderingServer.Texture2DCreate(image);
            if (!built.IsValid)
                return;
            RenderingServer.TextureReplace(_godotTexture.GetRid(), built);
            built = default;
            // the handle keeps the full size so whatever reads it sees the picture it was given, only the card holds
            // less of it
            _godotTexture.SetSizeOverride(new Vector2I(source.Width, source.Height));
            _shape = default;
            source.Level = level;
            NoteHeld(source.BytesFrom(level));
            NoteStreamed(source.FullBytes - source.BytesFrom(level));
            TellCard(level == 0 ? null : source.BytesFrom(level));
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"TextureAssetHook: streaming a {source.Width}x{source.Height} picture to level {level} failed: {ex.Message}");
        }
        finally
        {
            if (built.IsValid)
                RenderingServer.FreeRid(built);
            image?.Dispose();
            landed(this);
        }
    }

    // worker. the header checked against what was recorded, then the chain from `level` down read as one run
    private static Image? ReadStreamLevel(TextureStreamSource source, int level, out string? failure)
    {
        failure = null;
        var stream = OpenStreamBlob(source);
        if (stream == null)
        {
            failure = "its compressed copy is no longer in the cache";
            return null;
        }
        using (stream)
        using (var reader = new BinaryReader(stream))
        {
            if (reader.ReadInt32() != GpuCacheVersion || reader.ReadInt32() != source.Width || reader.ReadInt32() != source.Height
                || reader.ReadInt32() != (int)source.Format || !reader.ReadBoolean() || reader.ReadInt32() != source.FullBytes)
            {
                failure = "its compressed copy in the cache no longer matches it";
                return null;
            }
            long skip = source.Offsets[level];
            long count = source.FullBytes - skip;
            stream.Seek(skip, SeekOrigin.Current);
            var data = GC.AllocateUninitializedArray<byte>((int)count);
            stream.ReadExactly(data, 0, data.Length);
            int width = source.Width >> level, height = source.Height >> level;
            var image = Image.CreateFromData(width, height, true, source.Format, data);
            if (image == null || image.IsEmpty() || image.GetFormat() != source.Format || image.GetWidth() != width
                || image.GetHeight() != height || image.GetDataSize() != count)
            {
                image?.Dispose();
                failure = "the renderer refused the shorter chain";
                return null;
            }
            return image;
        }
    }

    // the sealed copy or the plain one from before sealing, the background pass moves a file from one to the other
    private static Stream? OpenStreamBlob(TextureStreamSource source)
    {
        for (int attempt = 0; attempt < 2; attempt++)
        {
            foreach (var path in new[] { TextureGpuCache.FileFor(source.Directory, source.Key), TextureGpuCache.LegacyFileFor(source.Directory, source.Key) })
            {
                try
                {
                    Lumora.Core.Assets.CacheUse.Touch(path);
                    if (File.Exists(path))
                        return Lumora.Nexus.Storage.SealedFile.OpenAny(path);
                }
                catch (FileNotFoundException)
                {
                }
                catch (DirectoryNotFoundException)
                {
                }
            }
        }
        return null;
    }

    // what the card holds now goes back to the picture's own figures, null while the whole chain is there
    private void TellCard(long? bytes) => (asset as TextureAsset)?.ReportCardBytes(bytes);

    private void NoteStreamed(long saved)
    {
        long was = _streamSaved;
        _streamSaved = saved;
        Interlocked.Add(ref _streamedSaved, saved - was);
        if (was == 0 && saved > 0)
            Interlocked.Increment(ref _streamedCount);
        else if (was > 0 && saved == 0)
            Interlocked.Decrement(ref _streamedCount);
    }

    private static string DescribeStreamed()
        => $"{Volatile.Read(ref _streamedCount)} streamed smaller, saving {Volatile.Read(ref _streamedSaved) >> 20} MB";
}
