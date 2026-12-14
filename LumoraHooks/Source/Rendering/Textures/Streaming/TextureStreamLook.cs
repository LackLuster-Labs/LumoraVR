// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Godot.Hooks;

// Process one texture use per step so heavily shared textures can resume across frames. Main thread. - xlinka
internal sealed class TextureStreamLook
{
    private int _bindingAt, _wearerAt, _best;
    private float _tiling;
    private double _closest;
    private bool _used, _shown, _sampled, _unsampled;

    public TextureAssetHook? Texture { get; private set; }

    // the registry's version when the look began
    public int Version { get; private set; }

    public void Begin(TextureAssetHook texture, int version)
    {
        Texture = texture;
        Version = version;
        _bindingAt = 0;
        _wearerAt = 0;
        _tiling = 0f;
        _best = texture.Stream?.MaxDrop ?? 0;
        _closest = double.PositiveInfinity;
        _used = false;
        _shown = false;
        _sampled = false;
        _unsampled = false;
    }

    public void Clear() => Texture = null;

    // true once done. wanted = the top level every use and view agrees on, -1 nothing to decide, nearest = the
    // closest view to a shown use and 0 for anything that keeps the picture whole
    // a picture nothing registered wears never streams, one whose every wearer is out of sight drops to the floor. a
    // binding its materials shaders cant sample is no use at all so a picture bound only that way goes as deep as its blocks allow
    public bool Step(Dictionary<MaterialAssetHook, List<(ITextureStreamShape Shape, int Submesh)>> wearersOf, List<TextureStreamView> views,
        long frame, out int wanted, out double nearest)
    {
        wanted = -1;
        nearest = 0.0;
        var texture = Texture;
        var source = texture?.Stream;
        if (texture == null || source == null || source.Dead)
            return true;
        if (texture.KeptWhole)
        {
            wanted = 0;
            return true;
        }
        var bindings = texture.StreamBindings;
        while (_bindingAt < bindings.Count)
        {
            var (material, property) = bindings[_bindingAt];
            if (_wearerAt == 0)
            {
                if (!material.StreamSamples(property))
                {
                    _unsampled = true;
                    _bindingAt++;
                    continue;
                }
                _sampled = true;
            }
            if (!wearersOf.TryGetValue(material, out var wearers) || _wearerAt >= wearers.Count)
            {
                _bindingAt++;
                _wearerAt = 0;
                continue;
            }
            if (_wearerAt == 0)
            {
                _used = true;
                _tiling = material.StreamTiling(property);
                // whole by rule or under the streaming size, only going unsampled moves it
                if (!(_tiling >= 0f) || source.MaxDrop == 0)
                {
                    wanted = 0;
                    return true;
                }
            }
            var (shape, submesh) = wearers[_wearerAt++];
            var show = shape.StreamShow;
            if (show == TextureStreamShow.Hidden)
                return false;
            if (show == TextureStreamShow.Whole)
            {
                wanted = 0;
                return true;
            }
            _shown = true;
            double density = shape.StreamDensity(submesh);
            if (double.IsNaN(density) || density < 0.0 || views.Count == 0
                || !shape.StreamBounds(frame, out var low, out var high, out float area) || !(area > 0f) || !float.IsFinite(area))
            {
                wanted = 0;
                return true;
            }
            double perMetre = density / area;
            foreach (var view in views)
            {
                double distance = Math.Max(TextureStreamMath.NearestMetres, TextureStreamMath.DistanceToBox(
                    view.At.X, view.At.Y, view.At.Z, low.X, low.Y, low.Z, high.X, high.Y, high.Z));
                if (distance < _closest)
                    _closest = distance;
                int level = TextureStreamMath.WantedLevel(source.Width, source.Height, perMetre, _tiling,
                    view.MetresPerPixelAt(distance), source.MaxDrop);
                if (level < _best)
                    _best = level;
            }
            if (_best == 0)
            {
                wanted = 0;
                nearest = _closest;
                return true;
            }
            return false;
        }
        wanted = !_sampled ? (_unsampled ? source.DeepDrop : 0) : !_used ? 0 : !_shown ? source.MaxDrop : _best;
        nearest = _shown ? _closest : 0.0;
        return true;
    }
}
