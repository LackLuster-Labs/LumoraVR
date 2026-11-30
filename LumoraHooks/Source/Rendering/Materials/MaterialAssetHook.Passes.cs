// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Godot;
using Lumora.Core.Assets;

namespace Lumora.Godot.Hooks;

// dont attach a pass till its shader exists, godot stops at the first missing one and drops everything after it - xlinka
// bump priority each pass or transparent passes with equal priority sort in whatever order they fancy - xlinka
public partial class MaterialAssetHook
{
    private sealed class CustomPass
    {
        public readonly ShaderMaterial Material = new();
        public readonly SamplerState Sampler = new();
        public string? Source;
    }

    private readonly List<CustomPass> _customPasses = new();
    private readonly List<CustomPass> _droppedPasses = new();

    public void SetCustomPassSources(IReadOnlyList<string> shaderSources)
    {
        if (_customPasses.Count == 0 && shaderSources.Count == 0)
            return;
        if (_shaderMaterial == null || _materialType != MaterialType.Custom)
        {
            DropCustomPasses();
            return;
        }
        bool relink = false;
        while (_customPasses.Count > shaderSources.Count)
        {
            _droppedPasses.Add(_customPasses[^1]);
            _customPasses.RemoveAt(_customPasses.Count - 1);
            relink = true;
        }
        for (int i = 0; i < shaderSources.Count; i++)
        {
            if (i == _customPasses.Count)
            {
                _customPasses.Add(new CustomPass());
                // a new pass has none of the values and only changes get pushed, so push the lot
                _applied.Clear();
            }
            var pass = _customPasses[i];
            var source = shaderSources[i];
            if (pass.Source == source)
                continue;
            // same as the main pass, the old shader keeps drawing till the new one lands
            pass.Source = source;
            var shader = CustomShaderCache.Get(source, ready => PassLanded(pass, source, ready), BuildsLate);
            if (shader != null && !ReferenceEquals(pass.Material.Shader, shader))
            {
                pass.Material.Shader = shader;
                relink = true;
            }
        }
        if (relink)
            LinkCustomPasses();
        FreeDroppedPasses();
    }

    private void PassLanded(CustomPass pass, string source, Shader shader)
    {
        if (pass.Source != source || _shaderMaterial == null || !_customPasses.Contains(pass) || !GodotObject.IsInstanceValid(pass.Material))
            return;
        pass.Material.Shader = shader;
        if (_samplerAsks.Count > 0 || Lifted)
            WearSamplerVariants();
        LinkCustomPasses();
        // a property block or held copy took the chain as it was when it was made
        _updated?.Invoke();
    }

    // in order behind the main pass, a pass still compiling is left out and the ones after it close the gap
    private void LinkCustomPasses()
    {
        if (_shaderMaterial == null)
            return;
        Material previous = _shaderMaterial;
        int priority = _shaderMaterial.RenderPriority;
        foreach (var pass in _customPasses)
        {
            if (pass.Material.Shader == null)
                continue;
            if (priority < 127)
                priority++;
            MaterialPropertyApplicator.ApplyGodotRenderPriority(pass.Material, priority);
            if (!ReferenceEquals(previous.NextPass, pass.Material))
                previous.NextPass = pass.Material;
            previous = pass.Material;
        }
        if (previous.NextPass != null)
            previous.NextPass = null;
    }

    private void WearCustomPassSamplers(bool lift)
    {
        foreach (var pass in _customPasses)
            WearSamplerVariant(pass.Material, pass.Sampler, lift);
    }

    private bool CustomPassSamplersWorn()
    {
        foreach (var pass in _customPasses)
        {
            if (pass.Sampler.Key != null)
                return true;
        }
        return false;
    }

    private void ApplyCustomPassProperty(string property, object value)
    {
        MaterialPropertyApplicator.Apply(_shaderMaterial, _materialType, property, value);
        // the passes keep their own steps above the main pass
        if (property == "RenderQueue")
        {
            LinkCustomPasses();
            return;
        }
        foreach (var pass in _customPasses)
            MaterialPropertyApplicator.Apply(pass.Material, _materialType, property, value);
    }

    private void DropCustomPasses()
    {
        if (_customPasses.Count == 0)
            return;
        _droppedPasses.AddRange(_customPasses);
        _customPasses.Clear();
        if (_shaderMaterial != null && GodotObject.IsInstanceValid(_shaderMaterial) && _materialType == MaterialType.Custom)
            _shaderMaterial.NextPass = null;
        FreeDroppedPasses();
    }

    private void FreeDroppedPasses()
    {
        foreach (var pass in _droppedPasses)
        {
            pass.Source = null;
            if (!GodotObject.IsInstanceValid(pass.Material))
                continue;
            pass.Material.NextPass = null;
            pass.Material.Dispose();
        }
        _droppedPasses.Clear();
    }
}
