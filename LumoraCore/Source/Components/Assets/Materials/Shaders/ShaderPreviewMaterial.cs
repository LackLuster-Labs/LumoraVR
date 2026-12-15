// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Assets;
using Lumora.Shading;

namespace Lumora.Core.Components.Assets;

[ComponentCategory("Hidden")]
public sealed class ShaderPreviewMaterial : MaterialProvider
{
    private string _source = string.Empty;
    private int _previewIndex;
    private IReadOnlyList<ShaderUniform> _uniforms = Array.Empty<ShaderUniform>();
    private ShaderGraphSource? _textures;
    private int _textureStamp;
    private string? _checkedSource;
    private string _compileSource = string.Empty;
    private bool _curve = true;
    private float _range = 1f;

    // local view prefs only, never touch the node's saved values or material output
    public bool Curve
    {
        get => _curve;
        set { if (_curve != value) { _curve = value; MarkChangeDirty(); } }
    }

    public float Range
    {
        get => _range;
        set
        {
            if (!float.IsFinite(value)) return;
            value = System.Math.Clamp(value, 0.000001f, 1000000f);
            if (_range != value) { _range = value; MarkChangeDirty(); }
        }
    }

    protected override MaterialType MaterialType => MaterialType.Custom;

    public override bool UseLoadingPlaceholder => false;

    public string Source => _source;

    public void Show(ShaderProgram? program, ShaderGraphSource? textures)
    {
        var source = program is { Succeeded: true } ? program.Source : string.Empty;
        int index = program?.PreviewIndex ?? 0;
        if (source == _source && index == _previewIndex && ReferenceEquals(textures, _textures))
            return;
        _source = source;
        _previewIndex = index;
        _uniforms = program?.Uniforms ?? Array.Empty<ShaderUniform>();
        _textures = textures;
        _textureStamp = TextureStamp();
        MarkChangeDirty();
    }

    // picks up texture swaps on the material without a graph change
    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        int stamp = TextureStamp();
        if (stamp == _textureStamp)
            return;
        _textureStamp = stamp;
        MarkChangeDirty();
    }

    protected override void UpdateMaterial(MaterialAsset asset)
    {
        if (_checkedSource != _source)
        {
            _checkedSource = _source;
            _compileSource = ShaderSourceValidator.Validate(_source).CompileSource;
        }
        asset.SetCustomShaderSource(_compileSource);
        if (_compileSource.Length == 0)
            return;
        foreach (var uniform in _uniforms)
        {
            if (uniform.Type == ShaderType.Texture)
                asset.SetTexture(uniform.Name, _textures?.TextureFor(uniform.Name)?.Asset!);
            else if (uniform.Name == ShaderPreview.CurveUniform)
                asset.SetBool(uniform.Name, _curve);
            else if (uniform.Name == ShaderPreview.RangeUniform)
                asset.SetFloat(uniform.Name, _range);
            else if (uniform.Name == ShaderPreview.IndexUniform)
                asset.SetInt(uniform.Name, _previewIndex);
        }
    }

    private int TextureStamp()
    {
        var hash = new HashCode();
        foreach (var uniform in _uniforms)
        {
            if (uniform.Type != ShaderType.Texture)
                continue;
            var texture = _textures?.TextureFor(uniform.Name);
            hash.Add(texture);
            hash.Add(texture?.IsAssetAvailable ?? false);
        }
        return hash.ToHashCode();
    }
}
