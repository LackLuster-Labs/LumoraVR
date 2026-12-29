// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Numerics;
using Lumora.Core.Components.Import;
using Lumora.Core.Logging;
using Lumora.Core.Math;

namespace Lumora.Core.Assets;

public static partial class ModelImporter
{
    // decode non-glTF vertex colours from sRGB before any mesh conversion, dont fucking gamma-convert the glTF ones too
    // an all-zero alpha channel means no authored alpha and becomes opaque - xlinka
    private static void PrepareVertexColors(Assimp.Scene? scene, string hint)
    {
        if (scene == null || !scene.HasMeshes)
            return;
        bool linear = hint is ".glb" or ".gltf";
        foreach (var mesh in scene.Meshes)
        {
            if (mesh == null || !mesh.HasVertexColors(0) || mesh.VertexColorChannels[0] is not { Count: > 0 } colors)
                continue;
            bool noAlpha = true;
            for (int i = 0; i < colors.Count && noAlpha; i++)
                noAlpha = colors[i].W == 0f;
            if (linear && !noAlpha)
                continue;
            for (int i = 0; i < colors.Count; i++)
            {
                var c = colors[i];
                if (!linear)
                    c = new Vector4(ColorSpace.GammaToLinear(c.X), ColorSpace.GammaToLinear(c.Y), ColorSpace.GammaToLinear(c.Z), c.W);
                if (noAlpha)
                    c.W = 1f;
                colors[i] = c;
            }
        }
    }

    // marks materials drawing a coloured mesh. others keep their kind, so a file with no colours imports exactly like
    // a plain import
    private static void MarkVertexColored(Assimp.Scene scene, Dictionary<int, ResolvedMaterial?> materials, string filePath)
    {
        int marked = 0;
        foreach (var mesh in scene.Meshes)
        {
            if (mesh == null || !mesh.HasVertexColors(0) || !materials.TryGetValue(mesh.MaterialIndex, out var rm) || rm == null || rm.VertexColored)
                continue;
            rm.VertexColored = true;
            marked++;
        }
        if (marked == 0)
            Logger.Log($"ModelImporter: '{System.IO.Path.GetFileName(filePath)}' has no vertex colours; its materials stay as they are");
    }

    private static MaterialProvider? WithVertexColors(LitMaterial pbs, ModelMaterialType type)
    {
        switch (type)
        {
            case ModelMaterialType.Lit when pbs.Culling.Value == Culling.Back:
                return Replace(pbs, pbs.Slot.AttachComponent<LitVertexColorMaterial>());
            case ModelMaterialType.Lit:
            case ModelMaterialType.DualSided:
                {
                    var twoSided = pbs.Slot.AttachComponent<LitTwoSidedMaterial>();
                    Replace(pbs, twoSided);
                    twoSided.VertexColors.Value = VertexColorTarget.Albedo;
                    twoSided.Culling.Value = Culling.None;
                    return twoSided;
                }
            case ModelMaterialType.Specular:
                {
                    var specular = ConvertMaterial(pbs, type);
                    var twoSided = specular.Slot.AttachComponent<LitTwoSidedMaterial>();
                    Replace(specular, twoSided);
                    twoSided.Workflow.Value = LitWorkflow.Specular;
                    twoSided.VertexColors.Value = VertexColorTarget.Albedo;
                    return twoSided;
                }
            case ModelMaterialType.Toon:
            case ModelMaterialType.ToonOutline:
                {
                    var toon = ConvertMaterial(pbs, type);
                    if (toon is ToonExtendedMaterial xiexe)
                        xiexe.UseVertexColor.Value = true;
                    return toon;
                }
            default:
                return null;
        }
    }

    private static MaterialProvider Replace(MaterialProvider from, MaterialProvider to)
    {
        MaterialConversion.CopyProperties(from, to);
        from.Destroy();
        return to;
    }
}
