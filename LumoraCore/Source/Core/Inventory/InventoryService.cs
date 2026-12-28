// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core;

public interface IInventoryService
{
    bool SignedIn { get; }

    string? Account { get; }

    Task<string?> ResolveAccountAsync(CancellationToken ct);

    // sign in or out
    event Action? AccountChanged;

    event Action? BackOnline;

    // ownerId null is the accounts own inventory, else a groups or a sharers
    Task<ApiResponse<FolderContents>> ListAsync(string folderId, string? ownerId = null);

    Task<ApiResponse<FolderContents>> SearchAsync(string query, string? ownerId = null);

    // the hashes the store doesn't have
    Task<ApiResponse<List<string>>> MissingAsync(IReadOnlyList<string> hashes, CancellationToken ct);

    // stored under its own hash, skipped when the store already has it. progress is in bytes
    Task<ApiResponse> UploadAsync(string hash, byte[] bytes, string extension, IProgress<long>? sent, CancellationToken ct);

    // empty list when there are none
    Task<ApiResponse<List<VariantInfo>>> ListVariantsAsync(string hash, CancellationToken ct);

    Task<ApiResponse> RegisterVariantAsync(string baseHash, string variantId, string resultHash, long size, CancellationToken ct);

    // creates or fully replaces the item under the id this machine picked in ownerId's inventory, null = own
    // baseVersion = the version the save started from, a newer one there refuses it with 409 version-conflict
    Task<ApiResponse> PutItemAsync(string itemId, string name, string kind, string folderId, string fileHash, string? thumbnailHash,
        long fileBytes, string? worldMode, IReadOnlyList<AssetManifestEntry> manifest, string? ownerId, CancellationToken ct,
        long? baseVersion = null, bool? mature = null);

    Task<ApiResponse> DeleteItemAsync(string itemId);
}

public sealed class LumoraInventoryService : IInventoryService
{
    private readonly LumoraClient _client;

    public LumoraInventoryService(LumoraClient client)
    {
        _client = client;
        client.Authenticated += _ => AccountChanged?.Invoke();
        client.SignedOut += () => AccountChanged?.Invoke();
        Connectivity.StatusChanged += online =>
        {
            if (online)
                BackOnline?.Invoke();
        };
    }

    public event Action? AccountChanged;
    public event Action? BackOnline;

    public bool SignedIn => _client.IsAuthenticated;
    public string? Account => _client.IsAuthenticated ? _client.AccountUserId : null;

    public async Task<string?> ResolveAccountAsync(CancellationToken ct)
    {
        if (!_client.IsAuthenticated)
            return null;
        var id = await _client.ResolveAccountUserId().ConfigureAwait(false);
        return id.Success && !string.IsNullOrEmpty(id.Data) ? id.Data : null;
    }

    public Task<ApiResponse<FolderContents>> ListAsync(string folderId, string? ownerId = null) => _client.GetFolderContents(folderId, ownerId);

    public Task<ApiResponse<FolderContents>> SearchAsync(string query, string? ownerId = null) => _client.SearchInventory(query, ownerId);

    public Task<ApiResponse<List<string>>> MissingAsync(IReadOnlyList<string> hashes, CancellationToken ct) => _client.MissingContent(hashes, ct);

    public async Task<ApiResponse> UploadAsync(string hash, byte[] bytes, string extension, IProgress<long>? sent, CancellationToken ct)
    {
        var progress = sent == null ? null : new Bytes(sent);
        string? extensionOrNull = string.IsNullOrEmpty(extension) ? null : extension;
        return await _client.UploadContent(bytes, hash, extensionOrNull, extensionOrNull == null ? null : MimeTypes.FromExtension(extensionOrNull),
            progress, ct).ConfigureAwait(false);
    }

    public Task<ApiResponse<List<VariantInfo>>> ListVariantsAsync(string hash, CancellationToken ct) => _client.ListVariants(hash, ct);

    public async Task<ApiResponse> RegisterVariantAsync(string baseHash, string variantId, string resultHash, long size, CancellationToken ct)
        => await _client.RegisterVariant(baseHash, variantId, resultHash, size, ct).ConfigureAwait(false);

    public async Task<ApiResponse> PutItemAsync(string itemId, string name, string kind, string folderId, string fileHash, string? thumbnailHash,
        long fileBytes, string? worldMode, IReadOnlyList<AssetManifestEntry> manifest, string? ownerId, CancellationToken ct,
        long? baseVersion = null, bool? mature = null)
        => await _client.UpsertInventoryItem(itemId, fileHash, name, kind, folderId, thumbnailHash, fileBytes, worldMode, manifest, ct, ownerId,
            baseVersion, mature).ConfigureAwait(false);

    public Task<ApiResponse> DeleteItemAsync(string itemId) => _client.DeleteInventoryItem(itemId);

    private sealed class Bytes : IProgress<TransferProgress>
    {
        private readonly IProgress<long> _sent;
        public Bytes(IProgress<long> sent) => _sent = sent;
        public void Report(TransferProgress value) => _sent.Report(value.TransferredBytes);
    }
}
