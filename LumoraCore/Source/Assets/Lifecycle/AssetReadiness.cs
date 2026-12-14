// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Assets;

public interface IUrlAssetProvider
{
    bool IsLoadPending { get; }

    Uri? SourceUrl { get; }

    // failure reason while the provider still points at the failed address. null while loading, once loaded, or with no address
    string? LoadFailure { get; }
}

public interface IProceduralAssetProvider
{
}

public static class AssetReadiness
{
    public static bool IsPending(IAssetProvider? provider, bool inspectDependencies = true)
    {
        if (provider == null)
            return false;

        // material asset exists once referenced, so IsAssetAvailable doesn't cover its textures
        // checked first because a material is also a procedural provider
        if (provider is MaterialProvider material)
            return inspectDependencies && !material.DisplayReady;

        if (provider is IUrlAssetProvider url)
            return url.IsLoadPending;

        if (provider is IProceduralAssetProvider)
            return false;

        return !provider.IsAssetAvailable;
    }
}

// latch readiness across transient pending states and clear it when the provider changes - xlinka
public sealed class LoadingSurfaceLatch
{
    private object?[] _latched = Array.Empty<object?>();

    public bool IsLoading(int index, IAssetProvider? provider)
    {
        if (index < 0)
            return false;
        if (provider == null)
            return false;
        if (provider is MaterialProvider material && !material.UseLoadingPlaceholder)
            return false;

        // ahead of the latch, which can close before the material requests its first shader
        // later source keeps its shader until the new one lands so no flicker, true only for a surface drawing plain white -xlinka
        if (provider is MaterialProvider { Asset.ShaderStillArriving: true })
            return true;

        if (index < _latched.Length && ReferenceEquals(_latched[index], provider))
            return false;

        if (AssetReadiness.IsPending(provider))
            return true;

        Latch(index, provider);
        return false;
    }

    public void Reset()
    {
        Array.Clear(_latched, 0, _latched.Length);
    }

    private void Latch(int index, object provider)
    {
        if (index >= _latched.Length)
        {
            int size = _latched.Length == 0 ? 4 : _latched.Length;
            while (size <= index)
                size *= 2;
            Array.Resize(ref _latched, size);
        }
        _latched[index] = provider;
    }
}
