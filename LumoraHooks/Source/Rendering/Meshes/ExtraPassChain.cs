// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Godot;
using Lumora.Core.Assets;

namespace Lumora.Godot.Hooks;

// material slots past the last submesh draw that submesh again, one pass each in order, the way the package means them
// a lone pass on a one surface mesh goes on as the instance overlay, nothing copied. otherwise the base is copied so a
// shared material is never written, values pushed into it live follow into the copy, and the last pass is linked as it
// is so its own live values show - xlinka
internal sealed class ExtraPassChain
{
    private Material? _base;
    private Shader? _baseShader;
    private int _baseVersion;
    private MaterialAssetHook? _followed;
    private MaterialType _followedType;
    private Action<string, object>? _follow;
    private Material? _head;
    private readonly List<Material> _copies = new();
    private readonly List<Material> _passes = new();
    private readonly List<Shader?> _passShaders = new();
    private readonly List<Material> _wanted = new();

    // a slot holds a material that cant draw yet, its pass joins once it can
    public bool Pending { get; private set; }

    public bool Active => _head != null;

    // first = the slot right after the last submesh, returns how many can draw now
    public int Collect(SyncAssetList<MaterialAsset> slots, int first)
    {
        Pending = false;
        _wanted.Clear();
        for (int index = Math.Max(0, first); index < slots.Count; index++)
        {
            var element = slots.GetElement(index);
            var passAsset = element.Asset;
            // a shader still compiling joins later, one that failed is left out rather than drawn plain white
            if (passAsset is { DrawsWithoutShader: true })
                Pending |= passAsset.ShaderStillArriving;
            else if (passAsset != null && DrawnOf(passAsset) is Material pass)
                _wanted.Add(pass);
            else if (element.Target != null)
                Pending = true;
        }
        return _wanted.Count;
    }

    // the one pass Collect found, for the overlay
    public Material Lone => _wanted[0];

    // the base with every pass Collect found chained behind it
    public Material Wear(Material material, MaterialAsset? asset)
    {
        if (_wanted.Count == 0)
        {
            Drop();
            return material;
        }
        int version = asset?.Version ?? 0;
        if (_head != null && ReferenceEquals(_base, material) && ReferenceEquals(_baseShader, ShaderOf(material))
            && _baseVersion == version && SamePasses())
            return _head;

        Unfollow();
        _copies.Clear();
        var (head, tail) = CopyChain(material, _copies);
        for (int i = 0; i < _wanted.Count; i++)
        {
            var pass = _wanted[i];
            if (i == _wanted.Count - 1)
            {
                tail.NextPass = pass;
                break;
            }
            var (start, end) = CopyChain(pass, null);
            tail.NextPass = start;
            tail = end;
        }
        _base = material;
        _baseShader = ShaderOf(material);
        _baseVersion = version;
        _head = head;
        _passes.Clear();
        _passShaders.Clear();
        foreach (var pass in _wanted)
        {
            _passes.Add(pass);
            _passShaders.Add(ShaderOf(pass));
        }
        if (asset?.Hook is MaterialAssetHook hook)
        {
            _followed = hook;
            _followedType = asset.MaterialType;
            hook.StagedApplied += _follow ??= Follow;
        }
        return head;
    }

    public void Drop()
    {
        Unfollow();
        _base = _head = null;
        _baseShader = null;
        _copies.Clear();
        _passes.Clear();
        _passShaders.Clear();
    }

    private void Follow(string property, object value)
    {
        foreach (var copy in _copies)
            if (GodotObject.IsInstanceValid(copy))
                MaterialPropertyApplicator.Apply(copy, _followedType, property, value);
    }

    private void Unfollow()
    {
        if (_followed != null && _follow != null)
            _followed.StagedApplied -= _follow;
        _followed = null;
    }

    private bool SamePasses()
    {
        if (_passes.Count != _wanted.Count)
            return false;
        for (int i = 0; i < _wanted.Count; i++)
        {
            if (!ReferenceEquals(_passes[i], _wanted[i]) || !ReferenceEquals(_passShaders[i], ShaderOf(_wanted[i])))
                return false;
        }
        return true;
    }

    private static Shader? ShaderOf(Material material) => material is ShaderMaterial shader ? shader.Shader : null;

    private static object? DrawnOf(MaterialAsset material)
        => material.Hook is MaterialAssetHook hook ? hook.DrawnMaterial : material.GodotMaterial;

    // by hand like MeshRendererHookBase.CloneMaterial, Duplicate on a shader material writes defaults through a dead RID
    private static Material Clone(Material source)
    {
        if (source is not ShaderMaterial shaderMaterial)
            return (Material)source.Duplicate();
        var clone = new ShaderMaterial
        {
            Shader = shaderMaterial.Shader,
            RenderPriority = shaderMaterial.RenderPriority,
            NextPass = shaderMaterial.NextPass,
        };
        if (shaderMaterial.Shader is not { } shader)
            return clone;
        foreach (var entry in shader.GetShaderUniformList())
        {
            var info = entry.AsGodotDictionary();
            if (!info.TryGetValue("name", out var nameVariant))
                continue;
            var name = nameVariant.AsStringName();
            var value = shaderMaterial.GetShaderParameter(name);
            if (value.VariantType != Variant.Type.Nil)
                clone.SetShaderParameter(name, value);
        }
        return clone;
    }

    // a material and every pass already hung off it, copied, so another pass can go on the end
    private static (Material Head, Material Tail) CopyChain(Material source, List<Material>? copies)
    {
        var head = Clone(source);
        copies?.Add(head);
        var tail = head;
        for (int guard = 0; guard < 32 && tail.NextPass is { } next; guard++)
        {
            var copy = Clone(next);
            copies?.Add(copy);
            tail.NextPass = copy;
            tail = copy;
        }
        return (head, tail);
    }
}
