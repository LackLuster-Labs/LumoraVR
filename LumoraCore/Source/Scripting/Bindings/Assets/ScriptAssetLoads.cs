// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Assets;

namespace Lumora.Core.Scripting;

internal static class ScriptAssetLoads
{
    // procedural mesh has no load, ready from its first build
    public static bool Read(ScriptContext ctx, Components.Meshes.IMeshSource? mesh, out AssetLoadState state, out float progress, out string error)
    {
        if (mesh is not Components.Meshes.ProceduralMesh procedural)
            return Read(ctx, mesh as IAssetProvider, out state, out progress, out error);
        state = AssetLoadState.Unloaded;
        progress = -1f;
        error = string.Empty;
        if (!ScriptReads.Visible(ctx, procedural))
            return false;
        if (procedural.PhosMesh == null)
        {
            state = AssetLoadState.Created;
            return false;
        }
        state = AssetLoadState.FullyLoaded;
        progress = 1f;
        return true;
    }

    public static bool Read(ScriptContext ctx, IAssetProvider? provider, out AssetLoadState state, out float progress, out string error)
    {
        state = AssetLoadState.Unloaded;
        progress = -1f;
        error = string.Empty;
        if (provider is not Component component || !ScriptReads.Visible(ctx, component))
            return false;

        if (provider is IUrlAssetProvider url)
        {
            if (url.LoadFailure is { } why)
            {
                state = AssetLoadState.Failed;
                error = why;
                return false;
            }
            if (provider.IsAssetAvailable)
            {
                state = provider.GenericAsset is Asset loaded ? loaded.LoadState : AssetLoadState.FullyLoaded;
                progress = 1f;
                return true;
            }
            if (url.SourceUrl == null)
                return false;
            if (provider.AssetReferenceCount == 0)
            {
                state = AssetLoadState.Created;
                return false;
            }
            state = AssetLoadState.LoadStarted;
            progress = Transferred(ctx, url.SourceUrl);
            return false;
        }

        if (AssetReadiness.IsPending(provider))
        {
            state = AssetLoadState.LoadStarted;
            return false;
        }
        if (!provider.IsAssetAvailable)
        {
            state = AssetLoadState.Created;
            return false;
        }
        state = AssetLoadState.FullyLoaded;
        progress = 1f;
        return true;
    }

    // how much of the address has arrived from a peer in the session, -1 when nothing tracks it
    private static float Transferred(ScriptContext ctx, Uri address)
    {
        var transferer = ctx.World.Session?.AssetTransferer;
        if (transferer == null)
            return -1f;
        foreach (var transfer in transferer.GetActiveTransfers())
        {
            if (!transfer.IsUpload && transfer.Total > 0
                && string.Equals(transfer.Uri?.OriginalString, address.OriginalString, StringComparison.Ordinal))
                return System.Math.Clamp(transfer.Fraction, 0f, 1f);
        }
        return -1f;
    }
}
