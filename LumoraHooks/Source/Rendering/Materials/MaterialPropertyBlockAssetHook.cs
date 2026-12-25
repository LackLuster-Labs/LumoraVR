// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Godot;
using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Math;

namespace Lumora.Godot.Hooks;

[ImplementableHook(typeof(MaterialPropertyBlockAsset))]
public class MaterialPropertyBlockAssetHook : AssetHook, IMaterialPropertyBlockAssetHook
{
    private readonly Dictionary<string, object> _properties = new();
    private readonly Dictionary<ulong, (Material Material, MaterialType Type, int Version)> _materialVariants = new();
    // a block's own picture brings its filter and wrap with it, the material underneath was built for its own picture
    private readonly Dictionary<string, (TextureFilter Filter, (TextureWrapMode U, TextureWrapMode V)? Wrap)> _samplerAsks = new(StringComparer.Ordinal);
    // a block written every frame clones every frame, so the built shader text for the same shader and asks is kept
    private (Shader? Shader, string? Key, string? Source) _samplerSource;

    public bool IsValid => true;

    public void SetFloat(string property, float value)
    {
        _properties[property] = value;
        ClearVariants();
    }

    public void SetInt(string property, int value)
    {
        _properties[property] = value;
        ClearVariants();
    }

    public void SetBool(string property, bool value)
    {
        _properties[property] = value;
        ClearVariants();
    }

    public void SetColor(string property, colorHDR value)
    {
        _properties[property] = new Color(value.r, value.g, value.b, value.a);
        ClearVariants();
    }

    public void SetFloat2(string property, float2 value)
    {
        _properties[property] = new Vector2(value.x, value.y);
        ClearVariants();
    }

    public void SetFloat3(string property, float3 value)
    {
        _properties[property] = new Vector3(value.x, value.y, value.z);
        ClearVariants();
    }

    public void SetFloat4(string property, float4 value)
    {
        _properties[property] = new Vector4(value.x, value.y, value.z, value.w);
        ClearVariants();
    }

    public void SetTexture(string property, TextureAsset texture)
    {
        if (texture?.Hook is IGodotTexture textureHook && textureHook.IsValid)
        {
            _properties[property] = textureHook.GodotTexture2D!;
        }
        else
        {
            _properties[property] = null!;
        }

        if (texture != null && (texture.Filter != TextureFilter.Slot || texture.SlotWrap != null))
            _samplerAsks[property] = (texture.Filter, texture.SlotWrap);
        else
            _samplerAsks.Remove(property);

        ClearVariants();
    }

    public void Clear()
    {
        _properties.Clear();
        _samplerAsks.Clear();
        ClearVariants();
    }

    public void ApplyChanges(Action callback)
    {
        callback?.Invoke();
    }

    public object ApplyToMaterial(object baseMaterial, MaterialType materialType, int materialVersion)
    {
        if (baseMaterial is not Material material)
        {
            return baseMaterial;
        }

        if (material is ShaderMaterial shaderMaterial && shaderMaterial.Shader == null)
        {
            return material;
        }

        ulong key = material.GetInstanceId();
        if (!_materialVariants.TryGetValue(key, out var cached) || !GodotObject.IsInstanceValid(cached.Material)
            || cached.Type != materialType || cached.Version != materialVersion)
        {
            var variant = MaterialPropertyApplicator.CloneWithBlock(material, materialType, _properties);
            if (variant == material)
                return material;
            if (variant is ShaderMaterial clone && _samplerAsks.Count > 0)
                WearSamplers(clone, materialType);
            cached.Material?.Dispose();
            cached = (variant, materialType, materialVersion);
            _materialVariants[key] = cached;
        }

        return cached.Material;
    }

    // the clone wears the material's shader until the copy with this block's sampler hints compiles
    private void WearSamplers(ShaderMaterial clone, MaterialType materialType)
    {
        var shader = clone.Shader;
        if (shader == null)
            return;
        Dictionary<string, SamplerVariants.Wanted>? wanted = null;
        foreach (var (property, ask) in _samplerAsks)
        {
            string mapped = property == "Texture" && materialType == MaterialType.Poiyomi ? "_MainTex" : property;
            string uniform = MaterialPropertyApplicator.UniformName(materialType, mapped);
            if (!SamplerVariants.TryDeclared(shader, uniform, out var declared))
                continue;
            var want = SamplerVariants.Ask(ask.Filter, ask.Wrap, declared.Filter, declared.Repeat);
            // a sampler with no repeat hint repeats
            if ((want.Filter == null || want.Filter == declared.Filter) && (want.Repeat == null || want.Repeat == (declared.Repeat ?? "repeat_enable"))
                && !want.Remaps)
                continue;
            (wanted ??= new Dictionary<string, SamplerVariants.Wanted>(StringComparer.Ordinal))[uniform] = want;
        }
        if (wanted == null)
            return;
        var parts = new List<string>(wanted.Count);
        foreach (var (uniform, want) in wanted)
            parts.Add(uniform + ":" + want.Filter + ":" + want.Repeat + ":" + want.U + ":" + want.V);
        parts.Sort(StringComparer.Ordinal);
        string key = string.Join(";", parts);
        if (!ReferenceEquals(_samplerSource.Shader, shader) || _samplerSource.Key != key)
            _samplerSource = (shader, key, SamplerVariants.Build(shader, wanted));
        var built = CustomShaderCache.Get(_samplerSource.Source!, ready =>
        {
            if (GodotObject.IsInstanceValid(clone) && ReferenceEquals(clone.Shader, shader))
                clone.Shader = ready;
        });
        if (built != null)
            clone.Shader = built;
    }

    public override void Unload()
    {
        Clear();
        _samplerSource = default;
    }

    private void ClearVariants()
    {
        foreach (var material in _materialVariants.Values)
        {
            material.Material?.Dispose();
        }

        _materialVariants.Clear();
    }
}
