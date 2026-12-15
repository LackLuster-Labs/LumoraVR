// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Math;

namespace Lumora.Core.Assets;

public class MaterialAsset : DynamicImplementableAsset<IMaterialAssetHook>
{
    private int _activeRequestCount;
    private MaterialType _materialType;

    public MaterialType MaterialType => _materialType;

    public override int ActiveRequestCount => _activeRequestCount;

    public void SetMaterialType(MaterialType type)
    {
        _materialType = type;
        Hook?.SetMaterialType(type);
        Version++;
    }

    public void SetBlendMode(BlendMode mode)
    {
        _blendMode = mode;
        Hook?.SetBlendMode(mode);
        Version++;
    }

    // Auto resolves against the blend last set so no hook ever sees Auto
    public void SetCulling(Culling culling)
    {
        Hook?.SetCulling(Resolve(culling, _blendMode));
        Version++;
    }

    private BlendMode _blendMode;

    public static Culling Resolve(Culling culling, BlendMode blend)
        => culling != Culling.Auto ? culling : RenderModeText.IsBlended(blend) ? Culling.None : Culling.Back;

    public void SetFloat(string property, float value)
    {
        Hook?.SetFloat(property, value);
        Version++;
    }

    public void SetInt(string property, int value)
    {
        Hook?.SetInt(property, value);
        Version++;
    }

    public void SetBool(string property, bool value)
    {
        Hook?.SetBool(property, value);
        Version++;
    }

    // true while an assigned texture hasn't reached the GPU yet, see MaterialProvider
    public bool HasTexturesStillArriving => Hook?.HasTexturesStillArriving ?? false;

    public bool ShaderStillArriving => Hook?.ShaderStillArriving ?? false;

    public bool DrawsWithoutShader => Hook?.DrawsWithoutShader ?? false;

    public string TexturesStillArriving => Hook?.TexturesStillArriving ?? string.Empty;

    public void SetColor(string property, colorHDR value)
    {
        Hook?.SetColor(property, value);
        Version++;
    }

    public void SetFloat2(string property, float2 value)
    {
        Hook?.SetFloat2(property, value);
        Version++;
    }

    // set + flush one float2 to the live material now, for the per-frame scroll clip_offset
    // SetFloat2 only stages the bloody thing, shader param isnt touched till a full ApplyChanges -xlinka
    public void ApplyFloat2Now(string property, float2 value)
    {
        Hook?.ApplyFloat2Now(property, value);
        Version++;
    }

    public void ApplyStagedNow(string property)
    {
        Hook?.ApplyStagedNow(property);
    }

    public void SetFloat3(string property, float3 value)
    {
        Hook?.SetFloat3(property, value);
        Version++;
    }

    public void SetFloat4(string property, float4 value)
    {
        Hook?.SetFloat4(property, value);
        Version++;
    }

    public void SetTexture(string property, TextureAsset texture)
    {
        Hook?.SetTexture(property, texture);
        Version++;
    }

    // what the named setters dont cover. int2/int3/int4, float2x2/float3x3/float4x4, flat float[] and int[] runs,
    // colorHDR[] and TextureAsset[] for uniform arrays
    public void SetUniform(string property, object value)
    {
        Hook?.SetUniform(property, value);
        Version++;
    }

    public void SetCustomShader(string shaderPath)
    {
        if (!ShippedShaders.Allows(shaderPath))
        {
            Logging.Logger.Warn($"MaterialAsset: '{shaderPath}' is not a shader of this build, left out");
            return;
        }
        Hook?.SetCustomShader(shaderPath);
        Version++;
    }

    public void SetCustomShaderSource(string shaderSource)
    {
        Hook?.SetCustomShaderSource(shaderSource);
        Version++;
    }

    public void SetNextPassShaderSource(string shaderSource)
    {
        Hook?.SetNextPassShaderSource(shaderSource);
        Version++;
    }

    public void SetCustomPassSources(IReadOnlyList<string> shaderSources)
    {
        Hook?.SetCustomPassSources(shaderSources, null);
        Version++;
    }

    public void SetCustomPassSources(IReadOnlyList<string> shaderSources, IReadOnlyList<float> passLayers)
    {
        Hook?.SetCustomPassSources(shaderSources, passLayers);
        Version++;
    }

    public void SetCubemap(string property, CubemapAsset cubemap)
    {
        Hook?.SetCubemap(property, cubemap);
        Version++;
    }

    public void Clear()
    {
        Hook?.Clear();
    }

    public void ApplyChanges(Action callback)
    {
        Hook?.ApplyChanges(callback);
    }

    public object GodotMaterial => (Hook?.GodotMaterial) ?? null!;

    public object SharedGodotMaterial => (Hook?.SharedGodotMaterial) ?? null!;

    // null without a hook, nothing draws with it
    public MaterialWear? Wear => Hook?.Wear;

    // -1 = default queue
    public int RenderQueue => Hook?.RenderQueue ?? -1;

    public bool IsValid => Hook?.IsValid ?? false;

    public void AddRequest()
    {
        _activeRequestCount++;
    }

    public void RemoveRequest()
    {
        _activeRequestCount = System.Math.Max(0, _activeRequestCount - 1);
    }

    public override void Unload()
    {
        _activeRequestCount = 0;
        base.Unload();
    }
}
