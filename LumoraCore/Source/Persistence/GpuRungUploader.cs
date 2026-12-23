// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Core.Assets;
using Lumora.Core.Logging;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Persistence;

// READY GPU COPIES GO UP AFTER THE SAVE, NEVER IN IT
// a heavy world is a minute of encoding and a few hundred MB going up, a save that waited on that would sit there for
// ages. so they're made from what this machine holds of each saved picture, one picture at a time on a lowest priority
// thread kept for them while loads are quiet, and sent at a walking pace beside its rgba rungs. a re-save of older
// content fills what it never had. only a picture's first uploader registers parts, so that's asked before any decode
// and a 403 drops the picture for this account. nothing here puts a picture in the store, these are parts of ones a
// save already put there -xlinka
public static class GpuRungUploader
{
    private sealed record Job(LocalDB Db, string LocalUri, string BaseHash, IReadOnlyCollection<GpuRungAsk>? Asks, ICloudUploadSink Sink, string Account);

    private sealed record Pixels(byte[][] Levels, int Width, int Height, bool HasAlpha, bool GenerateMipmaps);

    private static readonly object Gate = new();
    private static readonly Queue<Job> Waiting = new();
    // account|hash, so a switch to another account starts clean
    private static readonly HashSet<string> Queued = new(StringComparer.Ordinal);
    private static readonly HashSet<string> NotOurs = new(StringComparer.Ordinal);
    private static bool _running;

    // a full size copy of anything bigger means half a gigabyte decoded in the background, those keep today's path
    private const long MostSourcePixels = 8192L * 4096;

    // average send rate, a save never fills the uplink under voice and downloads
    private const long BytesPerSecond = 1L << 20;

    // machine memory in use past this and the picture waits for a later save
    private const int PressedLoad = 85;

    // asks = how the saved tree uses each picture, null when it couldn't be read. refused = pictures the save's own rung
    // upload already heard a 403 for
    public static void QueueAfterSave(LocalDB db, IEnumerable<CloudAssetEntry> manifest, DataTreeNode? tree, ICloudUploadSink sink,
        string? account, IReadOnlySet<string>? refused)
    {
        // a headset or a server has better things to do with its cores than encode for everyone else
        if (!GpuRungs.Making || db == null || manifest == null || sink == null || string.IsNullOrEmpty(account)
            || Engine.IsDedicatedServer || Engine.UseConstrainedResources)
            return;

        Dictionary<string, List<GpuRungAsk>>? asks = null;
        try
        {
            if (tree != null)
                asks = GpuRungs.AsksIn(tree);
        }
        catch (Exception ex)
        {
            Logger.Warn($"GpuRungUploader: could not read how the saved pictures are used ({ex.Message}), each gets the plain copies");
        }

        bool start = false;
        lock (Gate)
        {
            foreach (var entry in manifest)
            {
                if (entry == null || entry.Type != "texture" || entry.Hash.Length != 64)
                    continue;
                var hash = entry.Hash.ToLowerInvariant();
                var key = account + "|" + hash;
                if (refused != null && (refused.Contains(hash) || refused.Contains(entry.Hash)))
                    NotOurs.Add(key);
                if (NotOurs.Contains(key) || Queued.Contains(key))
                    continue;
                // named only by providers that opt out = nothing to make. not named at all = the plain use
                List<GpuRungAsk>? uses = null;
                if (asks != null && asks.TryGetValue(hash, out var found))
                {
                    if (found.Count == 0)
                        continue;
                    uses = found;
                }
                var localUri = !string.IsNullOrEmpty(entry.LocalUri) ? entry.LocalUri : CloudVariants.BaseUri(db, hash);
                if (localUri == null)
                    continue;
                Queued.Add(key);
                Waiting.Enqueue(new Job(db, localUri, hash, uses, sink, account!));
            }
            if (Waiting.Count > 0 && !_running)
                start = _running = true;
        }
        if (start)
            _ = Task.Run(WorkAsync);
    }

    private static async Task WorkAsync()
    {
        int made = 0;
        while (true)
        {
            Job job;
            lock (Gate)
            {
                if (Waiting.Count == 0)
                {
                    _running = false;
                    break;
                }
                job = Waiting.Dequeue();
            }
            try
            {
                if (await QuietAsync(job.Account).ConfigureAwait(false))
                    made += await FillAsync(job.Db, job.LocalUri, job.BaseHash, job.Asks, job.Sink, job.Account, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Logger.Warn($"GpuRungUploader: the ready copies of {Short(job.BaseHash)} did not go up: {ex.Message}");
            }
            finally
            {
                lock (Gate)
                    Queued.Remove(job.Account + "|" + job.BaseHash);
            }
        }
        if (made > 0)
            Logger.Log($"GpuRungUploader: {made} ready copies went up");
    }

    // loads quiet, no paced headset join under way, memory not pressed, same account signed in. false = leave the
    // picture for a later save
    private static async Task<bool> QuietAsync(string account)
    {
        while (true)
        {
            if (InventorySync.Account != account)
                return false;
            await TextureAsset.LoadsIdle.ConfigureAwait(false);
            if (Engine.PaceVrLoads)
            {
                await Task.Delay(1000).ConfigureAwait(false);
                continue;
            }
            if (!TextureAsset.LoadsIdle.IsCompleted)
                continue;
            return OwnProcessMemory.MachineLoad() < PressedLoad && InventorySync.Account == account;
        }
    }

    // the copies this machine can make for one picture that the service hasn't got. how many went up
    internal static async Task<int> FillAsync(LocalDB db, string localUri, string baseHash, IReadOnlyCollection<GpuRungAsk>? asks,
        ICloudUploadSink sink, string account, CancellationToken ct)
    {
        if (!db.Exists(localUri))
            return 0;
        var metadata = await TextureVariantStore.TryLoadMetadataAsync(db, localUri).ConfigureAwait(false);
        if (metadata == null)
            return 0;
        var plan = GpuRungs.Plan(baseHash, metadata, asks);
        if ((long)metadata.Width * metadata.Height > MostSourcePixels)
            plan.RemoveAll(rung => rung.Target.IsOriginal);
        if (plan.Count == 0)
            return 0;
        var listed = await sink.ListVariantsAsync(baseHash, ct).ConfigureAwait(false);
        if (listed == null)
            return 0;
        plan.RemoveAll(rung => System.Linq.Enumerable.Contains(listed, rung.Id));
        if (plan.Count == 0)
            return 0;

        var mine = await MayRegisterAsync(db, localUri, baseHash, metadata, sink, ct).ConfigureAwait(false);
        if (mine != true)
        {
            if (mine == false)
            {
                lock (Gate)
                    NotOurs.Add(account + "|" + baseHash);
                Logger.Debug($"GpuRungUploader: {Short(baseHash)} was first uploaded by another account, its ready copies are theirs to send");
            }
            return 0;
        }

        int sent = 0;
        while (plan.Count > 0)
        {
            var target = plan[0].Target;
            var batch = plan.FindAll(rung => rung.Target == target);
            plan.RemoveAll(rung => rung.Target == target);
            if (!await QuietAsync(account).ConfigureAwait(false))
                return sent;

            // every copy of this target from one decode, the pixels gone before anything is sent
            var built = await OnLowThread(() => BuildAll(db, localUri, baseHash, target, metadata, batch)).ConfigureAwait(false);
            try
            {
                for (int i = 0; i < built.Count; i++)
                {
                    if (!await QuietAsync(account).ConfigureAwait(false))
                        return sent;
                    var (rung, blob) = built[i];
                    long started = System.Diagnostics.Stopwatch.GetTimestamp();
                    var (entry, refused) = await CloudVariantUploader.SendBytesAsync(blob, "", baseHash, rung.Id, GpuRungs.Extension, sink, ct)
                        .ConfigureAwait(false);
                    if (refused)
                    {
                        lock (Gate)
                            NotOurs.Add(account + "|" + baseHash);
                        return sent;
                    }
                    // a store that said no (full storage most likely) says it to the rest of the picture too, one warning is plenty
                    if (entry == null)
                        return sent;
                    sent++;
                    var took = System.Diagnostics.Stopwatch.GetElapsedTime(started);
                    var pace = TimeSpan.FromSeconds((double)blob.Length / BytesPerSecond) - took;
                    if (pace > TimeSpan.Zero)
                        await Task.Delay(pace, ct).ConfigureAwait(false);
                }
            }
            finally
            {
                foreach (var (_, blob) in built)
                    PixelBuffers.Return(blob);
            }
        }
        return sent;
    }

    // whether this account may register parts of the picture, asked before any decode: the sidecar's own registration
    // sent again. the uploader gets 200 (already there, nothing changes) or 404 (that sidecar isn't stored), anyone else
    // a 403. null = no answer
    private static async Task<bool?> MayRegisterAsync(LocalDB db, string localUri, string baseHash, TextureMetadata metadata, ICloudUploadSink sink,
        CancellationToken ct)
    {
        var sidecarUri = TextureVariantStore.GetMetadataUri(localUri);
        var sidecar = sidecarUri != null && db.Exists(sidecarUri) ? await db.ReadAssetBytesAsync(sidecarUri).ConfigureAwait(false) : null;
        sidecar ??= metadata.ToSidecarBytes();
        var (ok, status, _) = await sink.RegisterVariantAsync(baseHash, TextureVariantStore.MetadataSuffix, ContentHash.FromBytes(sidecar),
            sidecar.LongLength, ct).ConfigureAwait(false);
        return ok || status == 404 ? true : status == 403 ? false : null;
    }

    private static List<(GpuRungExpect Rung, byte[] Blob)> BuildAll(LocalDB db, string localUri, string baseHash, TextureVariantId target,
        TextureMetadata metadata, List<GpuRungExpect> batch)
    {
        var built = new List<(GpuRungExpect, byte[])>(batch.Count);
        var pixels = PixelsFor(db, localUri, target, metadata);
        if (pixels == null)
            return built;
        try
        {
            foreach (var rung in batch)
            {
                // the sidecar's alpha is what readers key on, pixels that say otherwise would make a copy nobody asks for
                if (pixels.HasAlpha != rung.HasAlpha || pixels.Width != rung.Width || pixels.Height != rung.Height)
                {
                    Logger.Debug($"GpuRungUploader: {rung.Id} of {Short(baseHash)} skipped, its pixels don't match what readers expect");
                    continue;
                }
                var blob = GpuRungs.Build(rung, pixels.Levels, pixels.GenerateMipmaps, serial: true);
                if (blob == null)
                    continue;
                if (!GpuRungs.WorthFetching(rung.Family, blob.Length, metadata.SourceBytes))
                {
                    PixelBuffers.Return(blob);
                    continue;
                }
                built.Add((rung, blob));
            }
        }
        catch
        {
            foreach (var (_, blob) in built)
                PixelBuffers.Return(blob);
            throw;
        }
        finally
        {
            foreach (var level in pixels.Levels)
                PixelBuffers.Return(level);
        }
        return built;
    }

    // what a reader of that target would hold before its upload: the original decoded whole, or the rgba rung as filed
    // here. null when this machine has neither, never fetched just for this
    private static Pixels? PixelsFor(LocalDB db, string localUri, TextureVariantId target, TextureMetadata metadata)
    {
        if (target.IsOriginal)
        {
            var bytes = db.ReadAssetBytesAsync(localUri).GetAwaiter().GetResult();
            if (bytes == null || bytes.Length == 0 || TextureMetadata.DetectHdr(bytes))
                return null;
            var decoded = TextureAsset.DecodePicture(bytes, 0, false);
            if (decoded.Pixels == null || decoded.Sheet != null || decoded.Width != metadata.Width || decoded.Height != metadata.Height)
                return null;
            bool alpha = TextureMetadata.Analyze(decoded.Pixels, decoded.Width, decoded.Height, 1, 0, 0, null, false).HasAlpha;
            return new Pixels(new[] { decoded.Pixels }, decoded.Width, decoded.Height, alpha, GenerateMipmaps: true);
        }

        var uri = TextureVariantStore.GetVariantUri(localUri, target);
        if (uri == null || !db.Exists(uri))
            return null;
        var data = TextureVariantStore.Decode(db.ReadAssetBytesAsync(uri).GetAwaiter().GetResult());
        return data == null ? null : new Pixels(data.Levels, data.Width, data.Height, data.HasAlpha, GenerateMipmaps: false);
    }

    // a lane of its own at the lowest priority, the variant workers stay free for imports and ladders
    private static Task<T> OnLowThread<T>(Func<T> work)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                done.TrySetResult(work());
            }
            catch (Exception ex)
            {
                done.TrySetException(ex);
            }
        })
        {
            IsBackground = true,
            Priority = ThreadPriority.Lowest,
            Name = "Ready copies",
        };
        thread.Start();
        return done.Task;
    }

    private static string Short(string hash) => hash.Length > 12 ? hash.Substring(0, 12) : hash;
}
