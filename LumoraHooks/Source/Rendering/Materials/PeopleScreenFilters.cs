// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Godot;
using Lumora.Core;

namespace Lumora.Godot.Hooks;

// a screen filter box someone wears or carries grades everyone looking through it, so it goes with the rest of
// people's own effects when the world turns those off. our screen filter materials all build on the ScreenFilter_ and
// Blur_Core shader parts, a custom shader reading the screen for glass or refraction is left alone - xlinka
internal static class PeopleScreenFilters
{
    private static readonly Dictionary<ulong, bool> _filterShaders = new();
    // renderers that wore one apply materials again when the switch moves
    private static readonly ConditionalWeakTable<Component, object> _wearers = new();
    private static readonly object _worn = new();
    private static ShaderMaterial? _nothing;

    // collapses every vertex out of view, the surface keeps its slot and draws no pixel
    private const string NothingCode = @"shader_type spatial;
render_mode unshaded, cull_disabled, depth_draw_never, shadows_disabled, fog_disabled;

void vertex() {
	POSITION = vec4(0.0, 0.0, 2.0, 1.0);
}
";

    public static Material? Filter(Component renderer, Material? material)
    {
        if (material == null || !WorldEffectRules.IsPersonal(renderer) || !IsFilter(material))
            return material;
        _wearers.AddOrUpdate(renderer, _worn);
        // with no PostProcessing in the world nothing else starts the tick that hears the switch
        WorldLook.Wake(null);
        return WorldEffectRules.AllowsPeoples(renderer.World) ? material : Nothing;
    }

    // a renderer only applies materials again when told they moved
    public static void Flipped()
    {
        foreach (var pair in _wearers)
        {
            switch (pair.Key)
            {
                case Lumora.Core.Components.MeshRenderer { IsDestroyed: false } mesh:
                    mesh.MaterialsChanged = true;
                    mesh.MarkChangeDirty();
                    break;
                case Lumora.Core.Components.SkinnedMeshRenderer { IsDestroyed: false } skinned:
                    skinned.MaterialsChanged = true;
                    skinned.MarkChangeDirty();
                    break;
            }
        }
    }

    private static ShaderMaterial Nothing => _nothing ??= new ShaderMaterial { Shader = new Shader { Code = NothingCode } };

    private static bool IsFilter(Material material)
    {
        Material? at = material;
        for (int depth = 0; at != null && depth < 4; depth++, at = at.NextPass)
        {
            if (at is not ShaderMaterial { Shader: { } shader })
                continue;
            ulong id = shader.GetInstanceId();
            if (!_filterShaders.TryGetValue(id, out bool filter))
            {
                string code = shader.Code ?? string.Empty;
                filter = code.Contains("res://Shaders/ScreenFilter_", System.StringComparison.Ordinal)
                    || code.Contains("res://Shaders/Blur_Core.gdshaderinc", System.StringComparison.Ordinal);
                _filterShaders[id] = filter;
            }
            if (filter)
                return true;
        }
        return false;
    }
}
