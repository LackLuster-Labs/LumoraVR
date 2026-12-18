// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Assets;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.Avatar;

internal sealed class AvatarArrivalCensus
{
    public enum Stage { Downloading, Preparing, Building, Ready, Failed }

    private sealed class Part
    {
        public IAssetProvider Provider = null!;
        public IUrlAssetProvider Url = null!;
        public Uri Source = null!;
        public string Address = string.Empty;
        public string? DownloadKey;
        public MeshRenderer? Renderer;
        public bool IsMesh;
        public long Total;
        public long Received;
        public bool Done;
        public bool Failed;
        public bool Broken;
        public bool Moving;
        public int Pass;
    }

    private const long UnknownWeight = 1L << 20;

    // transfer is most of a part, the rest is decode and upload
    private const float TransferShare = 0.85f;
    private const float ArrivedShare = 0.9f;

    private readonly Dictionary<IAssetProvider, Part> _byProvider = new(ReferenceEqualityComparer.Instance);
    private readonly List<Part> _parts = new();
    private readonly List<Part> _dropped = new();
    private readonly List<MaterialProvider> _materials = new();
    private readonly HashSet<MaterialProvider> _materialSet = new(ReferenceEqualityComparer.Instance);
    private readonly List<SkinnedMeshRenderer> _skinned = new();
    private readonly List<MeshRenderer> _meshRenderers = new();
    private readonly List<(string Address, long Received, long Total)> _downloads = new();
    private int _pass;

    public Stage State { get; private set; } = Stage.Ready;
    public bool Ready => State == Stage.Ready;
    public bool BlockingFailure => State == Stage.Failed;

    // 0..1, 1 only when Ready
    public float Progress { get; private set; } = 1f;

    public int Parts { get; private set; }
    public int PartsDone { get; private set; }
    public int MissingMeshes { get; private set; }
    public int BrokenMeshes { get; private set; }
    public long BytesReceived { get; private set; }
    public bool AssetsIn { get; private set; }

    public void Clear()
    {
        _byProvider.Clear();
        _parts.Clear();
        _materials.Clear();
        _materialSet.Clear();
        _skinned.Clear();
        _meshRenderers.Clear();
        State = Stage.Ready;
        Progress = 1f;
        Parts = PartsDone = MissingMeshes = BrokenMeshes = 0;
        BytesReceived = 0;
        AssetsIn = true;
    }

    // walks the avatar for parts and gates. a part's size and arrival are kept across walks
    // so a re-walk as the avatar changes never sends the readout backwards
    public void Take(Slot avatar)
    {
        _pass++;
        _parts.Clear();
        _materials.Clear();
        _materialSet.Clear();
        _skinned.Clear();
        _meshRenderers.Clear();
        if (avatar == null || avatar.IsDestroyed)
            return;

        OwnParts.Components(avatar, _meshRenderers);
        foreach (var renderer in _meshRenderers)
        {
            if (renderer.IsDestroyed)
                continue;
            if (renderer.Mesh.Target is IAssetProvider mesh)
                AddPart(mesh, isMesh: true, renderer);
            for (int i = 0; i < renderer.Materials.Count; i++)
                AddMaterial(renderer.Materials[i] as MaterialProvider);
        }
        _meshRenderers.Clear();

        OwnParts.Components(avatar, _skinned);
        for (int i = _skinned.Count - 1; i >= 0; i--)
        {
            var skinned = _skinned[i];
            if (skinned.IsDestroyed)
            {
                _skinned.RemoveAt(i);
                continue;
            }
            if (skinned.MeshAsset.Target is IAssetProvider mesh)
                AddPart(mesh, isMesh: true, null);
            AddMaterial(skinned.Material.Target as MaterialProvider);
            for (int m = 0; m < skinned.Materials.Count; m++)
                AddMaterial(skinned.Materials[m] as MaterialProvider);
        }

        _dropped.Clear();
        foreach (var part in _byProvider.Values)
            if (part.Pass != _pass)
                _dropped.Add(part);
        foreach (var part in _dropped)
            _byProvider.Remove(part.Provider);
        _dropped.Clear();
    }

    private void AddMaterial(MaterialProvider? material)
    {
        if (material == null || material.IsDestroyed || !material.UseLoadingPlaceholder || !_materialSet.Add(material))
            return;
        _materials.Add(material);
        if (material is ICommonMaterial common && common.MainTexture != null)
        {
            AddPart(common.MainTexture, isMesh: false, null);
            return;
        }
        int count = material.SyncMemberCount;
        for (int i = 0; i < count; i++)
        {
            if (material.GetSyncMember(i) is IAssetRef reference && reference.Target != null)
                AddPart(reference.Target, isMesh: false, null);
        }
    }

    private void AddPart(IAssetProvider provider, bool isMesh, MeshRenderer? renderer)
    {
        if (provider is not IUrlAssetProvider url || url.SourceUrl is not { } source || provider is Component { IsDestroyed: true })
            return;

        if (!_byProvider.TryGetValue(provider, out var part) || !ReferenceEquals(part.Source, source))
        {
            part = new Part
            {
                Provider = provider,
                Url = url,
                Source = source,
                Address = source.OriginalString,
                DownloadKey = DownloadKeyOf(source),
            };
            _byProvider[provider] = part;
        }
        if (isMesh)
            part.IsMesh = true;
        if (renderer != null)
            part.Renderer = renderer;
        if (part.Pass == _pass)
            return;
        part.Pass = _pass;
        _parts.Add(part);
    }

    // content service download key, the hash for a cloud address, hash of the link otherwise. local addresses come
    // over the session
    private static string? DownloadKeyOf(Uri source)
    {
        try
        {
            if (source.Scheme == ContentHash.Scheme)
                return TransferRegistry.DownloadKey(ContentHash.ParseHash(source).ToLowerInvariant());
            if (source.Scheme == Uri.UriSchemeHttp || source.Scheme == Uri.UriSchemeHttps)
                return TransferRegistry.DownloadKey(ContentHash.FromString(source.ToString()));
        }
        catch (Exception)
        {
        }
        return null;
    }

    public void Evaluate(World world)
    {
        _downloads.Clear();
        world?.Session?.AssetTransferer?.CollectDownloads(_downloads);

        int wanted = 0, done = 0, missing = 0, broken = 0;
        long bytes = 0, known = 0;
        int sized = 0;
        bool moving = false, pending = false;

        foreach (var part in _parts)
        {
            if (part.Failed && part.Url.LoadFailure == null)
                part.Failed = part.Broken = false;
            if (!part.Done && !part.Failed && !IsWanted(part))
                continue;
            wanted++;

            if (!part.Done && !part.Failed)
            {
                if (part.Url.LoadFailure is { } why)
                {
                    part.Failed = true;
                    // an empty fetch never arrived, anything else was read and refused
                    part.Broken = !why.StartsWith("No ", StringComparison.Ordinal);
                }
                else if (!AssetReadiness.IsPending(part.Provider))
                {
                    part.Done = true;
                    if (part.Total > 0)
                        part.Received = part.Total;
                }
                else
                {
                    Measure(part);
                    pending = true;
                    moving |= part.Moving;
                }
            }

            if (part.Done || part.Failed)
                done++;
            if (part.Failed && part.IsMesh)
            {
                if (part.Broken) broken++;
                else missing++;
            }
            bytes += part.Received;
            if (part.Total > 0)
            {
                known += part.Total;
                sized++;
            }
        }

        long fallback = sized > 0 ? System.Math.Max(known / sized, 1) : UnknownWeight;
        double weightSum = 0, doneSum = 0;
        foreach (var part in _parts)
        {
            if (!part.Done && !part.Failed && !IsWanted(part))
                continue;
            double weight = part.Total > 0 ? part.Total : fallback;
            double share = part.Done || part.Failed ? 1.0
                : part.Moving && part.Total > 0 ? TransferShare * System.Math.Clamp((double)part.Received / part.Total, 0, 1)
                : part.Total > 0 ? ArrivedShare
                : 0.0;
            weightSum += weight;
            doneSum += weight * share;
        }

        int gates = 0, open = 0;
        foreach (var material in _materials)
        {
            if (material.IsDestroyed)
                continue;
            gates++;
            if (material.ShowableNow)
                open++;
        }
        foreach (var skinned in _skinned)
        {
            if (skinned.IsDestroyed || !skinned.Enabled.Value || !skinned.Slot.IsActive
                || (skinned.MeshAsset.Target == null && skinned.Vertices.Count == 0))
                continue;
            gates++;
            // no hook on this machine on a headless peer builds nothing, nothing to wait on
            if (skinned.Hook == null || skinned.HookBindingComplete)
                open++;
        }

        Parts = wanted;
        PartsDone = done;
        MissingMeshes = missing;
        BrokenMeshes = broken;
        BytesReceived = bytes;
        AssetsIn = !pending;

        float assets = weightSum > 0 ? (float)(doneSum / weightSum) : 1f;
        float built = gates > 0 ? (float)open / gates : 1f;
        float progress = 0.9f * assets + 0.1f * built;

        if (missing + broken > 0)
            State = Stage.Failed;
        else if (pending)
            State = moving ? Stage.Downloading : Stage.Preparing;
        else if (open < gates)
            State = Stage.Building;
        else
            State = Stage.Ready;

        Progress = State == Stage.Ready ? 1f : System.Math.Min(progress, 0.99f);
    }

    // for the log when the arrival gives up waiting, what was still out and whether anything was fetching it
    public string DescribeWaiting()
    {
        var text = new System.Text.StringBuilder();
        int shown = 0, left = 0;
        foreach (var part in _parts)
        {
            if (part.Done || part.Failed || !IsWanted(part))
                continue;
            if (shown == 3)
            {
                left++;
                continue;
            }
            if (shown++ > 0)
                text.Append("; ");
            text.Append(part.IsMesh ? "mesh " : "picture ").Append(part.Address)
                .Append(part.Moving ? $" (listed as downloading, {part.Received} of {part.Total} bytes)" : " (nothing fetching it)");
        }
        if (left > 0)
            text.Append("; and ").Append(left).Append(" more");
        return shown == 0 ? "nothing" : text.ToString();
    }

    // wanted if referenced or a renderer that would draw it is on, the hook only pins the mesh once it runs and the
    // first check of a fresh avatar can come earlier
    // a renderer with no hook on a headless peer never pins so it waits for nothing
    private static bool IsWanted(Part part)
    {
        if (part.Provider.AssetReferenceCount > 0)
            return true;
        var renderer = part.Renderer;
        return renderer != null && !renderer.IsDestroyed && renderer.Hook != null && renderer.Enabled.Value
            && renderer.Slot.IsActive;
    }

    // texture variants and sidecar file under its address + suffix count as one
    // learned size is kept so a finished file leaving the list stays arrived
    private void Measure(Part part)
    {
        long received = 0, total = 0;
        bool listed = false;
        string address = part.Address;
        foreach (var download in _downloads)
        {
            var other = download.Address;
            if (other == null || !other.StartsWith(address, StringComparison.Ordinal)
                || (other.Length != address.Length && other[address.Length] != '~'))
                continue;
            listed = true;
            received += download.Received;
            total += download.Total;
        }
        if (part.DownloadKey != null && TransferRegistry.TryGetDownload(part.DownloadKey, out long cloudReceived, out long cloudTotal))
        {
            listed = true;
            received += cloudReceived;
            total += cloudTotal;
        }

        part.Moving = listed;
        if (total > part.Total)
            part.Total = total;
        if (received > part.Received)
            part.Received = System.Math.Min(received, part.Total > 0 ? part.Total : received);
        if (!listed && part.Total > 0)
            part.Received = part.Total;
    }
}
