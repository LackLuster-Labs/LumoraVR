// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Core.Photos;

namespace Lumora.Core.Assets;

// source edits create a new asset independently of local texture quality - xlinka
public static class TextureSourceResizer
{
    private static readonly SemaphoreSlim Workers = new(1, 1);
    public static Func<byte[], int, int, byte[]?>? ExrEncoder { get; set; }

    public sealed record Result(Uri Url, int Width, int Height, long SourceBytes, long StoredBytes, bool Changed);

    public static async Task<Result> ResizeAsync(Uri source, int maxSize, bool normalMap = false,
        CancellationToken cancel = default, bool cubemap = false)
    {
        if (maxSize < 1 || maxSize > 32768)
            throw new ArgumentOutOfRangeException(nameof(maxSize), "Choose a maximum dimension from 1 to 32768 pixels.");
        cancel.ThrowIfCancellationRequested();
        var engine = Engine.Current ?? throw new InvalidOperationException("The engine is not running.");
        var db = engine.LocalDB ?? throw new InvalidOperationException("There is no local asset store.");
        // the cloud original might not be cached even when a smaller display variant is already loaded
        var encoded = await ReadOriginalAsync(engine, db, source).WaitAsync(TimeSpan.FromMinutes(10), cancel).ConfigureAwait(false);
        if (encoded == null || encoded.Length == 0)
            throw new IOException("The original texture could not be read.");

        await Workers.WaitAsync(cancel).ConfigureAwait(false);
        try
        {
            var reduced = await Task.Run(() => Reduce(encoded, maxSize, normalMap, cubemap), cancel).ConfigureAwait(false);
            cancel.ThrowIfCancellationRequested();
            if (reduced.Bytes == null)
                return new Result(source, reduced.Width, reduced.Height, encoded.LongLength, encoded.LongLength, false);
            var saved = await db.SaveAssetAsync(reduced.Bytes, reduced.Extension).ConfigureAwait(false);
            if (string.IsNullOrEmpty(saved)) throw new IOException("The resized texture could not be saved.");
            return new Result(new Uri(saved), reduced.Width, reduced.Height, encoded.LongLength, reduced.Bytes.LongLength, true);
        }
        finally { Workers.Release(); }
    }

    private static async Task<byte[]?> ReadOriginalAsync(Engine engine, LocalDB db, Uri source)
    {
        if (CloudVariants.HashOf(source) is { } hash && BuiltinAssetRegistry.ResUriFor(hash) == null)
        {
            var cached = CloudVariants.BaseUri(db, hash)!;
            if (db.Exists(cached)) return await db.ReadAssetBytesAsync(cached).ConfigureAwait(false);
            cached = $"local://cloud/{hash}";
            if (db.Exists(cached)) return await db.ReadAssetBytesAsync(cached).ConfigureAwait(false);
            return await CloudVariants.FetchOriginalAsync(db, hash).ConfigureAwait(false);
        }
        return await engine.AssetManager.RequestGather(source).ConfigureAwait(false);
    }

    private static (byte[]? Bytes, string Extension, int Width, int Height) Reduce(byte[] encoded, int cap, bool normalMap, bool cubemap)
    {
        if (ImageHeader.TryProbe(encoded, out _, out int sw, out int sh) && System.Math.Max(sw, sh) <= cap)
            return (null, "", sw, sh);
        if (FrameSheet.IsAnimatedSource(encoded) || HasPngChunk(encoded, "acTL"))
            throw new NotSupportedException("Animated textures cannot be resized yet; the original was kept.");
        // face strips and crosses need whole square cells even before Auto resolves the layout - xlinka
        if (cubemap && sw > 0 && sh > 0)
        {
            int a = sw, b = sh;
            while (b != 0) { int next = a % b; a = b; b = next; }
            int unit = System.Math.Max(sw / a, sh / a);
            if (unit <= 6)
            {
                cap = cap / unit * unit;
                if (cap == 0) throw new ArgumentException("The size is too small to keep the cubemap's face layout.");
            }
        }
        bool hdr = TextureMetadata.DetectHdr(encoded);
        var pixels = hdr
            ? CappedImageDecoder.DecodeRgbaHalf(encoded, cap, out int w, out int h, out sw, out sh)
            : CappedImageDecoder.DecodeRgba(encoded, cap, out w, out h, out sw, out sh);
        if (pixels == null || w <= 0 || h <= 0)
            throw new NotSupportedException("This texture format could not be decoded; the original was kept.");
        if (w == sw && h == sh) return (null, "", w, h);
        if (hdr)
        {
            var exr = ExrEncoder?.Invoke(pixels, w, h);
            if (exr == null || exr.Length == 0)
                throw new NotSupportedException("HDR texture encoding is unavailable; the original was kept.");
            return (exr, ".exr", w, h);
        }
        if (normalMap) Normalize(pixels);
        var png = PhotoEncoder.Png(pixels, w, h, compact: true);
        // keep PNG colour tags or a linear data map can become sRGB - xlinka
        using var output = new MemoryStream();
        output.Write(png, 0, 33);
        foreach (var (offset, length, type) in PngChunks(encoded))
            if (type is "sRGB" or "gAMA" or "cHRM" or "iCCP") output.Write(encoded, offset, length);
        output.Write(png, 33, png.Length - 33);
        return (output.ToArray(), ".png", w, h);
    }

    private static IEnumerable<(int Offset, int Length, string Type)> PngChunks(byte[] bytes)
    {
        if (ImageHeader.Identify(bytes) != ImageContainer.Png) yield break;
        for (int at = 8; at <= bytes.Length - 12;)
        {
            int length = BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(at));
            if (length < 0 || length > bytes.Length - at - 12) yield break;
            yield return (at, length + 12, System.Text.Encoding.ASCII.GetString(bytes, at + 4, 4));
            at += length + 12;
        }
    }

    private static bool HasPngChunk(byte[] bytes, string type) => PngChunks(bytes).Any(c => c.Type == type);

    private static void Normalize(byte[] rgba)
    {
        for (int i = 0; i < rgba.Length; i += 4)
        {
            float x = rgba[i] / 127.5f - 1, y = rgba[i + 1] / 127.5f - 1, z = rgba[i + 2] / 127.5f - 1;
            float length = MathF.Sqrt(x * x + y * y + z * z);
            if (length < 0.01f) { x = y = 0; z = length = 1; }
            rgba[i] = Pack(x / length); rgba[i + 1] = Pack(y / length); rgba[i + 2] = Pack(z / length);
        }
        static byte Pack(float v) => (byte)System.Math.Clamp((int)MathF.Round((v + 1) * 127.5f), 0, 255);
    }

    // cache failures per import too or every material retries the missing map - xlinka
    public sealed class ImportBatch
    {
        private readonly int _cap;
        private readonly Action<string> _note;
        private readonly Dictionary<(string, bool, bool), Uri> _done = new();
        public ImportBatch(int cap, Action<string> note) { _cap = cap; _note = note; }

        public async Task<Uri?> ResizeAsync(Uri? source, bool normalMap = false, bool cubemap = false)
        {
            if (_cap <= 0 || source == null) return source;
            var key = (source.OriginalString, normalMap, cubemap);
            if (_done.TryGetValue(key, out var existing)) return existing;
            Uri result = source;
            try { result = (await TextureSourceResizer.ResizeAsync(source, _cap, normalMap, cubemap: cubemap).ConfigureAwait(false)).Url; }
            catch (Exception ex) { _note($"Texture resize: {source}: {ex.Message}"); }
            _done[key] = result;
            return result;
        }
    }

    public static async Task ResizeImportedAsync(Slot root, int cap, Action<string> note,
        Predicate<ImageProvider>? include = null)
    {
        if (cap <= 0) return;
        var world = root.World;
        var images = new List<(Component Owner, Sync<Uri> Field, Uri Source, bool Normal, bool Cube)>();
        await InWorld(() =>
        {
            if (root.IsDestroyed) return;
            foreach (var image in root.GetComponentsInChildren<ImageProvider>())
                // res:// pictures ship with the game, left as they are
                if (image.URL.Value is { } source && !source.OriginalString.StartsWith("res://", StringComparison.Ordinal) && (include == null || include(image)))
                    images.Add((image, image.URL, source, image.TreatAsNormalMap.Value, false));
            foreach (var cube in root.GetComponentsInChildren<StaticCubemap>())
                if (cube.URL.Value is { } source)
                    images.Add((cube, cube.URL, source, false, true));
        });
        var batch = new ImportBatch(cap, note);
        foreach (var (owner, field, source, normal, cube) in images)
        {
            var resized = await batch.ResizeAsync(source, normal, cube).ConfigureAwait(false);
            if (resized == source) continue;
            await InWorld(() =>
            {
                if (!owner.IsDestroyed && field.Value == source && field.IsWriteAllowed() && !field.IsBlockedByDrive && !field.IsConfigLocked)
                {
                    field.Value = resized!;
                    if (field.Value != resized) note("A resized texture could not be assigned; its original was kept.");
                }
                else note("A texture changed or was locked during import; its original was kept.");
            });
        }
        Task InWorld(Action action)
        {
            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            world.RunSynchronously(() => { try { action(); done.SetResult(); } catch (Exception ex) { done.SetException(ex); } });
            return done.Task;
        }
    }
}
