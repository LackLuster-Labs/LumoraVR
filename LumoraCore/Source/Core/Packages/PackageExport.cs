// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Core.Assets;
using Lumora.Core.Persistence;
using Lumora.Core.Security;
using Lumora.Nexus.Cloud.Cdn;
using Lumora.Nexus.Packages;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Packages;

// WRITING ONE
public static class PackageExport
{
    public const string Extension = ".lumpackage";
    internal const string ManifestEntry = "package.json";
    internal const string MakerEntry = "maker.json";
    internal const string ObjectEntry = "object";

    // Exists = a file with that name is there already and nothing was touched
    public readonly record struct Outcome(bool Ok, bool Exists, string Message);

    // world update thread. rights are judged here whatever the caller checked before
    // null key = open for anyone. progress is files written, reported from any thread
    public static Task<Outcome> WriteAsync(Slot slot, string name, string target, bool replace, string? key, Action<int>? progress = null,
        CancellationToken ct = default)
    {
        var verdict = PackageRights.Judge(slot, out var refusal);
        if (verdict != SealVerdict.Allowed)
        {
            LumoraLogger.Log($"Package: '{slot?.Name.Value}' refused: {refusal}");
            return Task.FromResult(new Outcome(false, false, refusal ?? PackageLocale.NothingThere.Resolve()));
        }
        var manifest = new PackageManifest
        {
            Name = Inventory.CleanName(name, Inventory.CleanName(slot.Name)),
            Kind = Inventory.ItemKindOf(slot),
            Maker = SealCloud.SignedInAccount!,
            MakerName = slot.World.LocalUser?.UserName.Value ?? string.Empty,
            Locked = key != null,
            Created = DateTime.UtcNow,
        };
        DataTreeDictionary tree;
        try
        {
            tree = Inventory.PackItem(slot);
        }
        catch (UnauthorizedAccessException refused)
        {
            LumoraLogger.Log($"Package: '{slot.Name.Value}' refused: {refused.Message}");
            return Task.FromResult(new Outcome(false, false, refused.Message));
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"Package: '{slot.Name.Value}' could not be read: {ex}");
            return Task.FromResult(new Outcome(false, false, PackageLocale.Failed(ex.Message).Resolve()));
        }
        return Task.Run(async () =>
        {
            try
            {
                var picture = await Photos.ItemThumbnail.CaptureAsync(slot).ConfigureAwait(false);
                return await WriteTreeAsync(tree, manifest, picture, target, replace, key, progress, ct).ConfigureAwait(false);
            }
            catch (PackageException ex)
            {
                return new Outcome(false, false, ex.Message);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LumoraLogger.Warn($"Package: \"{manifest.Name}\" was not written: {ex}");
                return new Outcome(false, false, PackageLocale.Failed(ex.Message).Resolve());
            }
        }, ct);
    }

    private static async Task<Outcome> WriteTreeAsync(DataTreeDictionary tree, PackageManifest manifest, byte[]? picture, string target,
        bool replace, string? key, Action<int>? progress, CancellationToken ct)
    {
        if (!replace && File.Exists(target))
            return new Outcome(false, true, string.Empty);
        var routes = SealCloud.Routes;
        var db = Engine.Current?.LocalDB;
        if (routes == null || db == null)
            throw new PackageException(PackageLocale.NotSigned);
        await db.Ready.WaitAsync(ct).ConfigureAwait(false);

        // the makers own protection would lock out whoever opens it, they get one of their own
        SealTree.TakeOff(tree);
        await CloudAssetPacker.GatherAbsentAsync(tree, db).ConfigureAwait(false);
        await CloudAssetPacker.PrefetchAsync(tree, CloudVariants.SourceFor(Engine.Current?.CDNClient), db).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();

        string part = target + "." + Guid.NewGuid().ToString("N")[..8] + ".part";
        try
        {
            await using (var writer = new PackageWriter(part, key == null ? null : new[] { key }))
            {
                using (var archive = new ZipArchive(writer.Body, ZipArchiveMode.Create, leaveOpen: true))
                {
                    await PutFilesAsync(archive, tree, manifest, db, progress, ct).ConfigureAwait(false);
                    var graph = DataTreeConverter.SaveToBytes(tree);
                    await PackageStore.WriteAsync(archive, ObjectEntry, graph, CompressionLevel.NoCompression, ct).ConfigureAwait(false);
                    manifest.Object = ContentHash.FromBytes(graph);
                    manifest.ObjectSize = graph.LongLength;

                    var listing = JsonSerializer.SerializeToUtf8Bytes(manifest);
                    await PackageStore.WriteAsync(archive, ManifestEntry, listing, CompressionLevel.Fastest, ct).ConfigureAwait(false);
                    var grant = await SignAsync(routes, manifest, listing, ct).ConfigureAwait(false);
                    await PackageStore.WriteAsync(archive, MakerEntry, JsonSerializer.SerializeToUtf8Bytes(grant), CompressionLevel.NoCompression, ct)
                        .ConfigureAwait(false);
                }
                long size = manifest.ObjectSize;
                foreach (var file in manifest.Files)
                    size += file.Size;
                await writer.FinishAsync(new PackageCard
                {
                    Name = manifest.Name,
                    Kind = manifest.Kind,
                    MakerName = manifest.MakerName,
                    Created = manifest.Created,
                    Size = size,
                    Files = manifest.Files.Count,
                    Picture = picture,
                }, ct).ConfigureAwait(false);
            }
            File.Move(part, target, overwrite: replace);
            LumoraLogger.Log($"Package: \"{manifest.Name}\" written, {manifest.Files.Count} files, {(manifest.Locked ? "locked" : "open")}");
            return new Outcome(true, false, target);
        }
        catch (IOException) when (!replace && File.Exists(target))
        {
            TryDelete(part);
            return new Outcome(false, true, string.Empty);
        }
        catch
        {
            TryDelete(part);
            throw;
        }
    }

    // every file it names or none of it, half a thing is no use to whoever downloads it
    private static async Task PutFilesAsync(ZipArchive archive, DataTreeDictionary tree, PackageManifest manifest, LocalDB db,
        Action<int>? progress, CancellationToken ct)
    {
        var store = new PackageStore(archive, progress);
        var problems = new List<string>();
        var dropped = new List<string>();
        var lost = new List<string>();
        var files = await CloudAssetPacker.PackAsync(tree, store, db, static (asked, _) => Task.FromResult<IReadOnlyCollection<string>?>(asked),
            problems, dropped, ct, lost, Engine.Current?.ContentCache).ConfigureAwait(false);
        if (problems.Count > 0)
            throw new PackageException(PackageLocale.Failed(string.Join("; ", problems)));
        dropped.AddRange(lost);
        foreach (var file in files)
        {
            if (store.Held.TryGetValue(file.Hash, out long length))
                manifest.Files.Add(new PackageFileEntry { Hash = file.Hash, Extension = file.Extension, Size = length });
            else if (lost.Count == 0)
                dropped.Add(file.Name.Length > 0 ? file.Name : file.Hash);
        }
        if (dropped.Count > 0)
            throw new PackageException(PackageLocale.Missing(dropped.Count, string.Join(", ", dropped)));
        tree.Children.Remove(CloudAssetPacker.ManifestKey);
    }

    // the service signs the listings id with the accounts key, the same call that protects an avatar. it is told
    // nothing else about the package
    private static async Task<SealGrant> SignAsync(IProtectionRoutes routes, PackageManifest manifest, byte[] listing, CancellationToken ct)
    {
        var id = PackageManifest.IdOf(listing);
        var answer = await routes.RequestSeal(id, ProtectionRules.Export, ct).ConfigureAwait(false);
        if (answer is { Success: true, Data: { } grant } && string.Equals(grant.OwnerId, manifest.Maker, StringComparison.Ordinal)
            && string.Equals(grant.ItemId, id, StringComparison.Ordinal))
            return grant;
        LumoraLogger.Warn($"Package: \"{manifest.Name}\" was not signed ({(int)answer.Status}): {answer.Message}");
        throw new PackageException(PackageLocale.NotSigned);
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
