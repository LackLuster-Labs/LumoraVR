// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Core.Assets;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Persistence;

public interface ICloudUploadSink
{
    Task<(string? Hash, string? Error)> StoreAsync(byte[] bytes, string extension, CancellationToken ct);

    Task<IReadOnlyList<string>?> ListVariantsAsync(string baseHash, CancellationToken ct);

    // Status 0 = no reply. 404 = either blob not stored. 403 = caller isnt the first uploader of the base
    Task<(bool Ok, int Status, string? Error)> RegisterVariantAsync(string baseHash, string variantId, string resultHash, long size,
        CancellationToken ct);
}

// made on the saving machine, the service only stores and hands out
public static class CloudVariantUploader
{
    private const int NoContent = 404;
    private const int NotUploader = 403;

    // include stored variant blobs in the item manifest so they count toward owner storage
    // retain registered variants; register missing current encodings, upload only on 404, then register again
    // process the sidecar alone first; 403 means this account cannot publish variants and stops the upload
    // upload remaining rungs together and retain successes when another rung fails - xlinka
    // refusedInto collects a base whose variants this account may not register, the ready copies skip it
    public static async Task<IReadOnlyList<CloudAssetEntry>> UploadAsync(LocalDB db, string localUri, string baseHash, ICloudUploadSink sink,
        CancellationToken ct, ICollection<string>? refusedInto = null)
    {
        var sent = new List<CloudAssetEntry>();
        if (db == null || sink == null || string.IsNullOrEmpty(localUri) || string.IsNullOrEmpty(baseHash))
            return sent;
        ct.ThrowIfCancellationRequested();

        var listed = await sink.ListVariantsAsync(baseHash, ct).ConfigureAwait(false);
        var known = await TextureVariantStore.TryLoadMetadataAsync(db, localUri).ConfigureAwait(false);
        if (known != null && listed != null && System.Linq.Enumerable.Contains(listed, TextureVariantStore.MetadataSuffix)
            && System.Linq.Enumerable.All(TextureVariantStore.UploadPlan(known), id => System.Linq.Enumerable.Contains(listed, id.Identifier)))
            return sent;
        ct.ThrowIfCancellationRequested();

        var metadata = await TextureVariantStore.EnsureLadderAsync(db, localUri, ct).ConfigureAwait(false);
        if (metadata == null)
        {
            Logging.Logger.Warn($"CloudVariantUploader: no variants could be made for {Short(baseHash)}; its readers get the original");
            return sent;
        }

        var (sidecar, refused) = await SendAsync(db, TextureVariantStore.GetMetadataUri(localUri), baseHash, TextureVariantStore.MetadataSuffix,
            TextureVariantStore.MetadataExtension, sink, ct).ConfigureAwait(false);
        if (refused)
        {
            Logging.Logger.Debug($"CloudVariantUploader: {Short(baseHash)} was first uploaded by another account, so this machine sends none of its variants");
            if (refusedInto != null)
            {
                lock (refusedInto)
                    refusedInto.Add(baseHash);
            }
            return sent;
        }
        if (sidecar != null)
            sent.Add(sidecar);
        ct.ThrowIfCancellationRequested();

        var rungs = new List<Task<(CloudAssetEntry? Entry, bool Refused)>>();
        foreach (var id in TextureVariantStore.UploadPlan(metadata))
        {
            if (listed != null && System.Linq.Enumerable.Contains(listed, id.Identifier))
                continue;
            rungs.Add(SendAsync(db, TextureVariantStore.GetVariantUri(localUri, id), baseHash, id.Identifier, TextureVariantStore.VariantExtension, sink, ct));
        }
        foreach (var (entry, _) in await Task.WhenAll(rungs).ConfigureAwait(false))
        {
            if (entry != null)
                sent.Add(entry);
        }
        return sent;
    }

    // reads, registers and stores one variant if the service lacks it. null with the reason logged when any step
    // fails
    // Refused when the service takes no variants of this texture from this account
    private static async Task<(CloudAssetEntry? Entry, bool Refused)> SendAsync(LocalDB db, string? uri, string baseHash, string variantId,
        string extension, ICloudUploadSink sink, CancellationToken ct)
    {
        try
        {
            var bytes = uri == null ? null : await db.ReadAssetBytesAsync(uri).ConfigureAwait(false);
            if (bytes == null || bytes.Length == 0)
                return (Missed(variantId, baseHash, "it is not on this machine"), false);
            return await SendBytesAsync(bytes, uri!, baseHash, variantId, extension, sink, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return (Missed(variantId, baseHash, ex.Message), false);
        }
    }

    // same steps for a part made in memory, localUri empty when it has no file here
    internal static async Task<(CloudAssetEntry? Entry, bool Refused)> SendBytesAsync(byte[] bytes, string localUri, string baseHash,
        string variantId, string extension, ICloudUploadSink sink, CancellationToken ct)
    {
        try
        {
            var result = ContentHash.FromBytes(bytes);
            ct.ThrowIfCancellationRequested();
            var (registered, status, registerError) = await sink.RegisterVariantAsync(baseHash, variantId, result, bytes.LongLength, ct)
                .ConfigureAwait(false);
            if (!registered && status == NoContent)
            {
                ct.ThrowIfCancellationRequested();
                var (stored, storeError) = await sink.StoreAsync(bytes, extension, ct).ConfigureAwait(false);
                if (string.IsNullOrEmpty(stored))
                    return (Missed(variantId, baseHash, $"the store said no: {storeError ?? "no answer"}"), false);

                result = stored!;
                ct.ThrowIfCancellationRequested();
                (registered, status, registerError) = await sink.RegisterVariantAsync(baseHash, variantId, result, bytes.LongLength, ct)
                    .ConfigureAwait(false);
            }
            if (!registered && status == NotUploader)
                return (null, true);
            if (!registered)
                return (Missed(variantId, baseHash, $"it was not registered: {registerError ?? "no answer"}"), false);

            return (new CloudAssetEntry
            {
                Hash = result,
                Name = $"{baseHash}~{variantId}",
                Extension = extension,
                Type = "variant",
                SizeBytes = bytes.LongLength,
                LocalUri = localUri,
            }, false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return (Missed(variantId, baseHash, ex.Message), false);
        }
    }

    private static CloudAssetEntry? Missed(string variantId, string baseHash, string why)
    {
        Logging.Logger.Warn($"CloudVariantUploader: {variantId} of {Short(baseHash)} did not go up, {why}");
        return null;
    }

    private static string Short(string hash) => hash.Length > 12 ? hash.Substring(0, 12) : hash;
}
