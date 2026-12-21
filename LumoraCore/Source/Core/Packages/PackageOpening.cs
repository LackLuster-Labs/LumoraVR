// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Core.Components;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Persistence;
using Lumora.Core.Security;
using Lumora.Nexus.Cloud.Cdn;
using Lumora.Nexus.Packages;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Packages;

// OPENING ONE
// a package is a file off the internet. everything in it is checked against the signed listing before it is kept, and
// names in the archive are only ever looked up, never used as a path -xlinka
public static class PackageOpening
{
    private const long ListingLimit = 32L * 1024 * 1024;
    private const long MakerLimit = 64 * 1024;
    private const long ObjectLimit = 1024L * 1024 * 1024;

    // PackageException carries what to tell the person
    public static PackageReader Open(string path)
    {
        try
        {
            return PackageReader.Open(path);
        }
        catch (PackageVersionException ex)
        {
            throw new PackageException(PackageLocale.Newer, ex);
        }
        catch (Exception ex) when (ex is InvalidDataException or EndOfStreamException)
        {
            throw new PackageException(PackageLocale.NotAPackage, ex);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new PackageException(ex.Message);
        }
    }

    // any thread, the reader unlocked. progress is the share of the bytes that are in
    public static async Task<PackageContents> ReadAsync(PackageReader reader, IProgress<float>? progress = null, CancellationToken ct = default)
    {
        var db = Engine.Current?.LocalDB ?? throw new PackageException(PackageLocale.NoRoom);
        await db.Ready.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            using var body = reader.OpenBody();
            using var archive = new ZipArchive(body, ZipArchiveMode.Read, leaveOpen: true);
            var listing = await PackageUnpacking.ReadAsync(archive, PackageExport.ManifestEntry, ListingLimit, ct).ConfigureAwait(false);
            var manifest = JsonSerializer.Deserialize<PackageManifest>(listing) ?? throw new PackageException(PackageLocale.Damaged);
            if (manifest.Format > PackageManifest.CurrentFormat)
                throw new PackageException(PackageLocale.Newer);
            bool known = await CheckMakerAsync(archive, manifest, listing, ct).ConfigureAwait(false);

            if (manifest.ObjectSize is <= 0 or > ObjectLimit)
                throw new PackageException(PackageLocale.Damaged);
            var graph = await PackageUnpacking.ReadAsync(archive, PackageExport.ObjectEntry, manifest.ObjectSize, ct).ConfigureAwait(false);
            if (ContentHash.FromBytes(graph) != manifest.Object || DataTreeConverter.LoadFromBytes(graph) is not DataTreeDictionary tree)
                throw new PackageException(PackageLocale.Damaged);

            await new PackageUnpacking(archive, db, manifest, progress).KeepAllAsync(tree, ct).ConfigureAwait(false);
            LumoraLogger.Log($"Package: \"{manifest.Name}\" opened, {manifest.Files.Count} files, {(known ? "maker checked" : "maker not checked")}");
            return new PackageContents(manifest, tree, known);
        }
        catch (Exception ex) when (ex is InvalidDataException or EndOfStreamException or JsonException or CryptographicException)
        {
            LumoraLogger.Warn($"Package: could not be read: {ex.Message}");
            throw new PackageException(PackageLocale.Damaged, ex);
        }
        catch (IOException ex)
        {
            throw new PackageException(ex.Message);
        }
    }

    // world update thread, once the object stands. another accounts protected things never come out of a file, a thing
    // from a locked package gets its makers mark, and an avatar the protection any imported one gets
    public static void Settle(Slot loaded, PackageManifest manifest)
    {
        ItemSeals.DropForeignOnLoad(loaded);
        if (loaded.IsDestroyed)
            return;
        var avatar = OwnParts.Component<AvatarForm>(loaded)?.Slot;
        if (manifest.Locked && manifest.Maker.Length > 0 && !string.Equals(manifest.Maker, SealCloud.SignedInAccount, StringComparison.Ordinal))
            (avatar ?? loaded).AttachComponent<PackageMark>().Write(manifest.Maker, manifest.MakerName);
        if (avatar != null)
            ItemSeals.ProtectImported(loaded);
    }

    // true = the account it names signed exactly this. can't be asked = false, signed wrong = it doesn't open
    private static async Task<bool> CheckMakerAsync(ZipArchive archive, PackageManifest manifest, byte[] listing, CancellationToken ct)
    {
        var grant = JsonSerializer.Deserialize<SealGrant>(await PackageUnpacking.ReadAsync(archive, PackageExport.MakerEntry, MakerLimit, ct).ConfigureAwait(false));
        if (grant == null || grant.OwnerId != manifest.Maker || grant.ItemId != PackageManifest.IdOf(listing))
            throw new PackageException(PackageLocale.Changed);
        if (SealCloud.Directory is not { } directory)
            return false;
        var verdict = await directory.CheckAsync(grant.OwnerId, grant.KeyId, grant.ItemId, grant.Rules, grant.IssuedAt, grant.Signature, directory.Now)
            .WaitAsync(ct).ConfigureAwait(false);
        if (verdict == ProtectionDirectory.Verdict.Broken)
            throw new PackageException(PackageLocale.Changed);
        return verdict == ProtectionDirectory.Verdict.Verified;
    }
}
