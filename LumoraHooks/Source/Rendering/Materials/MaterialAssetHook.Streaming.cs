// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Godot;

namespace Lumora.Godot.Hooks;

// The streaming sweep needs each bound texture and its tiling. Public material getters pin all textures at full resolution because their draw locations are unknown. Main thread. - xlinka
public partial class MaterialAssetHook
{
    private readonly Dictionary<string, TextureAssetHook> _streamStaged = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TextureAssetHook> _streamBound = new(StringComparer.Ordinal);
    private readonly Dictionary<string, float> _streamTilings = new(StringComparer.Ordinal);
    private readonly List<(string Property, TextureAssetHook Picture)> _streamScratch = new();
    private bool _streamKeepsWhole;

    // the material as drawn for the renderers the sweep places, taking it this way keeps nothing whole
    internal object DrawnMaterial => _usesShaderMaterial ? (object)_shaderMaterial : (object)_standardMaterial;

    internal object DrawnSharedMaterial => _shared?.Material ?? DrawnMaterial;

    // the tiling a property's picture is drawn at, or TextureStreamRules.Whole
    internal float StreamTiling(string property)
    {
        if (_streamTilings.TryGetValue(property, out var known))
            return known;
        float tiling = TextureStreamRules.Tiling(_materialType, _customSource, property, _pendingProperties);
        _streamTilings[property] = tiling;
        return tiling;
    }

    private void StageStreamTexture(string property, TextureAssetHook? picture)
    {
        if (picture == null)
        {
            _streamStaged.Remove(property);
            return;
        }
        _streamStaged[property] = picture;
        if (_streamKeepsWhole)
            picture.KeepWhole();
    }

    private void ClearStreamStaging() => _streamStaged.Clear();

    private void ForgetStreamTilings() => _streamTilings.Clear();

    // after an apply the bindings follow what the material now shows
    private void BindStreamTextures()
    {
        _streamTilings.Clear();
        _streamApplies++;
        if (_streamBound.Count == 0 && _streamStaged.Count == 0)
            return;
        _streamScratch.Clear();
        foreach (var (property, picture) in _streamBound)
        {
            if (!_streamStaged.TryGetValue(property, out var now) || !ReferenceEquals(now, picture))
                _streamScratch.Add((property, picture));
        }
        foreach (var (property, picture) in _streamScratch)
        {
            _streamBound.Remove(property);
            TextureStreaming.Unbind(this, property, picture);
        }
        foreach (var (property, picture) in _streamStaged)
        {
            if (_streamBound.TryGetValue(property, out var was) && ReferenceEquals(was, picture))
                continue;
            _streamBound[property] = picture;
            TextureStreaming.Bind(this, property, picture);
        }
        _streamScratch.Clear();
        // a picture under its floor this material samples now, from a switch turned on or a new binding, gets looked
        // at next tick instead of waiting its turn in the sweep
        foreach (var (property, picture) in _streamBound)
        {
            if (picture.Stream is { Dead: false, BelowFloor: true } && StreamSamples(property))
                TextureStreaming.LookSoon(picture);
        }
    }

    private void KeepStreamTexturesWhole()
    {
        if (_streamKeepsWhole)
            return;
        _streamKeepsWhole = true;
        if (OS.GetThreadCallerId() != OS.GetMainThreadId())
        {
            MainThreadWork.Post("material keeps its pictures whole", KeepBoundWhole);
            return;
        }
        KeepBoundWhole();
    }

    private void KeepBoundWhole()
    {
        foreach (var picture in _streamBound.Values)
            picture.KeepWhole();
        foreach (var picture in _streamStaged.Values)
            picture.KeepWhole();
    }

    private void UnbindStreamTextures()
    {
        foreach (var (property, picture) in _streamBound)
            TextureStreaming.Unbind(this, property, picture);
        _streamBound.Clear();
        _streamStaged.Clear();
        _streamTilings.Clear();
        DropHolds();
        TextureStreaming.ForgetMaterial(this);
    }
}
