// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using Lumora.Core.Assets.Interop.Unity;
using Lumora.Core.Components;
using Lumora.Core.Components.Assets;
using Lumora.Core.Math;

namespace Lumora.Core.Assets.Interop.Shaders;

// set saved uniforms before the first shader compilation - xlinka
public static class PackageShaderMaterial
{
    public static MaterialProvider Build(Slot slot, UnityMaterialData mat, PackageShaderOutcome own, Func<UnityTextureSlot?, bool, ImageProvider?> texture)
    {
        var conversion = own.Conversion!;
        var provider = slot.AttachComponent<ShaderSourceProvider>();
        provider.URL.Value = own.Source!;
        var material = slot.AttachComponent<CustomShaderMaterial>();
        material.Shader.Target = provider;
        if (conversion.RenderQueue >= 0)
            material.RenderQueue.Value = conversion.RenderQueue;

        // each pass carries its render state in its own source, the materials blend and culling stay at the
        // defaults that leave a source as written
        var providers = new Dictionary<Uri, ShaderSourceProvider> { [own.Source!] = provider };
        foreach (var uri in own.PassSources)
        {
            if (!providers.TryGetValue(uri, out var passProvider))
            {
                passProvider = slot.AttachComponent<ShaderSourceProvider>();
                passProvider.URL.Value = uri;
                providers[uri] = passProvider;
            }
            material.Passes.Add().Shader.Target = passProvider;
        }

        // one value per name for every pass, the main pass declares first
        var byUniform = new Dictionary<string, ConvertedUniform>(StringComparer.Ordinal);
        foreach (var u in conversion.Uniforms.Concat(conversion.Passes.SelectMany(p => p.Uniforms)))
            byUniform.TryAdd(u.Uniform, u);
        var defs = ShaderUniformParser.Parse(conversion.Source);
        foreach (var pass in conversion.Passes)
            defs.AddRange(ShaderUniformParser.Parse(pass.Source));
        var declared = new HashSet<string>(StringComparer.Ordinal);
        foreach (var def in defs)
        {
            if (!declared.Add(def.Name))
                continue;
            var param = material.Parameters.Add();
            param.Name.Value = def.Name;
            param.Type.Value = def.Type;
            param.IsColor.Value = def.IsColor;
            param.HasRange.Value = def.HasRange;
            param.Range.Value = def.Range;
            if (def.HasDefault)
                param.Value.Value = def.DefaultValue;
            if (!byUniform.TryGetValue(def.Name, out var u))
                continue;
            if (u.Sampler)
            {
                if (texture(mat.Texture(u.Property), false) is { } image)
                    param.Texture.Target = image;
                continue;
            }
            if (u.TilingOf)
            {
                if (mat.Textures.TryGetValue(u.Property, out var slotInfo))
                    param.Value.Value = new float4(slotInfo.Scale.x, slotInfo.Scale.y, slotInfo.Offset.x, slotInfo.Offset.y);
                continue;
            }
            if (mat.Colors.TryGetValue(u.Property, out var c))
                param.Value.Value = new float4(c.r, c.g, c.b, c.a);
            else if (mat.Floats.TryGetValue(u.Property, out var f))
                param.Value.Value = new float4(f, 0f, 0f, 0f);
        }

        var notes = conversion.Notes.Distinct().ToList();
        int passes = own.PassSources.Count + 1;
        if (passes > 1)
            Note(material, notes.Count == 0
                ? PackageShaderLocale.ConvertedPasses(own.ShaderName, passes).Resolve()
                : PackageShaderLocale.ConvertedPassesWith(own.ShaderName, passes, string.Join("; ", notes)).Resolve());
        else
            Note(material, notes.Count == 0
                ? PackageShaderLocale.Converted(own.ShaderName).Resolve()
                : PackageShaderLocale.ConvertedWith(own.ShaderName, string.Join("; ", notes)).Resolve());
        return material;
    }

    public static void NoteFallback(MaterialProvider material, UnityMaterialData mat)
    {
        if (mat.OwnShader is { Converted: false } fell && !string.IsNullOrEmpty(fell.Reason))
            Note(material, PackageShaderLocale.Kept(fell.ShaderName, fell.Reason).Resolve());
    }

    private static void Note(MaterialProvider material, string text)
    {
        var note = material.Slot.AttachComponent<InspectorComponentNote>();
        note.Target.Target = material;
        note.Note.Value = text;
    }
}
