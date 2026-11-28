// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Math;
using Lumora.Core.Persistence;

namespace Lumora.Core.Assets.Interop;

// infer metallic or specular workflow from the stored members - xlinka
public static partial class PackageTypeMap
{
    static void AliasesMats(Dictionary<string, string> aliases)
    {
        // two-sided surface, the vertex colour variants land here too
        aliases["PBS_DualSidedMetallic"] = "PBS_TwoSided";
        aliases["PBS_DualSidedSpecular"] = "PBS_TwoSided";
        aliases["PBS_VertexColorMetallic"] = "PBS_TwoSided";
        aliases["PBS_VertexColorSpecular"] = "PBS_TwoSided";

        aliases["PBS_RimMetallic"] = "PBS_RimLit";
        aliases["PBS_RimSpecular"] = "PBS_RimLit";

        aliases["PBS_IntersectMetallic"] = "PBS_IntersectGlow";
        aliases["PBS_IntersectSpecular"] = "PBS_IntersectGlow";

        aliases["PBSLerpMetallic"] = "PBS_TwoLayer";
        aliases["PBSLerpSpecular"] = "PBS_TwoLayer";

        aliases["PBS_MultiUV_Metallic"] = "PBS_MultiUV";
        aliases["PBS_MultiUV_Specular"] = "PBS_MultiUV";

        aliases["PBS_ColorSplatMetallic"] = "PBS_Splatmap";
        aliases["PBS_ColorSplatSpecular"] = "PBS_Splatmap";

        aliases["PBS_TriplanarMetallic"] = "PBS_TriplanarSurface";
        aliases["PBS_TriplanarSpecular"] = "PBS_TriplanarSurface";

        // per-view material overrides, overrides on the same view get merged in FinishViewOverridesMats
        aliases["RenderMaterialOverride"] = "ViewMaterialOverride";

        // solid colour = checker with both colours the same
        aliases["SolidColorTexture"] = "CheckerTextureProvider";

        AliasesMatsFilters(aliases);
        AliasesMatsSpecial(aliases);
        AliasesMatsExisting(aliases);
    }
}

public static partial class PackageMemberMapper
{
    // members aliased to this never land by name, ApplyMats handles them
    private const string HandledMats = "\u0000mats";

    static void MemberAliasesMats(Dictionary<string, Dictionary<string, string>> table)
    {
        // package stores blending and forced depth write as bools, ours are alpha handling and ZWrite in
        // ApplySurfaceMats
        // stored gamma does nothing on a rim surface
        MergeMats(table, "PBS_SurfaceBase", ("Transparent", HandledMats), ("ForceZWrite", HandledMats));
        MergeMats(table, "PBS_RimLit", ("GammaCurve", HandledMats));
        MergeMats(table, "PBS_TwoSided", ("VertexColorTarget", "VertexColors"));
        MergeMats(table, "PBS_MultiUV", ("AlbedoUV", HandledMats), ("SecondaryAlbedoUV", HandledMats),
            ("EmissionMapUV", HandledMats), ("SecondaryEmissionMapUV", HandledMats), ("NormalMapUV", HandledMats),
            ("OcclusionMapUV", HandledMats), ("MetallicMapUV", HandledMats), ("SpecularMapUV", HandledMats),
            ("Culling", HandledMats));
        // splat shader doesn't clip and doesn't switch maps between scaling and replacing
        MergeMats(table, "PBS_Splatmap", ("AlphaClip", HandledMats), ("MultiValue", HandledMats));

        var rasterState = new[] { "ColorMask", "Rect", "RectClip", "StencilComparison", "StencilID", "StencilOperation",
            "StencilReadMask", "StencilWriteMask", "ZTest" };
        foreach (var name in rasterState)
        {
            MergeMats(table, "Projection360Material", (name, HandledMats));
            MergeMats(table, "RefractMaterial", (name, HandledMats));
        }
        MergeMats(table, "Projection360Material", ("OffsetFactor", HandledMats), ("OffsetUnits", HandledMats));
        // screen is copied once per frame either way, PerObject means nothing here
        MergeMats(table, "RefractMaterial", ("ZWrite", HandledMats), ("PerObject", HandledMats));
        MergeMats(table, "ReflectionMaterial", ("ZWrite", HandledMats));

        foreach (var (type, members) in GammaMetallicMats)
            foreach (var member in members)
                MergeMats(table, type, (member, HandledMats));

        MergeMats(table, "ImageProvider", ("PreferredProfile", "Profile"));
        // Context, the view the override is for, is read whole by ApplyMats
        MergeMats(table, "ViewMaterialOverride", ("Context", HandledMats));
        // colour and size read whole by ApplyMats. sampling state means nothing for one colour
        // colour is stored in the texture's own profile, same as ours
        MergeMats(table, "CheckerTextureProvider", ("Color", HandledMats), ("Size", HandledMats), ("Mipmaps", "GenerateMipmaps"),
            ("FilterMode", HandledMats), ("AnisotropicLevel", HandledMats), ("WrapModeU", HandledMats), ("WrapModeV", HandledMats),
            ("MipmapBias", HandledMats), ("Profile", HandledMats), ("Format", HandledMats));

        MemberAliasesMatsFilters(table);
        MemberAliasesMatsSpecial(table);
        MemberAliasesMatsExisting(table);
        MemberAliasesMatsText(table);
    }

    // package plain metallic surface stores Metallic gamma encoded for fucks sake, ours shades it straight so its
    // decoded on the way in, 0.58 should shade as 0.30. the packages other PBS shaders read the slider as is -xlinka
    private static readonly (string Type, string[] Members)[] GammaMetallicMats =
    {
        ("PBS_Metallic", new[] { "Metallic" }),
    };

    private static void DecodeMetallicMats(Component component, DataTreeDictionary data)
    {
        foreach (var (type, members) in GammaMetallicMats)
        {
            if (!IsOrDerives(component.GetType(), type))
                continue;
            foreach (var member in members)
            {
                if (StoredMats(data, member) is not IConvertible stored || stored is string || stored is bool)
                    continue;
                if (component.GetType().GetField(member)?.GetValue(component) is Sync<float> field)
                    field.Value = ColorSpace.GammaToLinear(Convert.ToSingle(stored, System.Globalization.CultureInfo.InvariantCulture));
            }
            return;
        }
    }

    private static bool IsOrDerives(Type? type, string name)
    {
        for (; type != null; type = type.BaseType)
            if (type.Name == name)
                return true;
        return false;
    }

    static void EnumAliasesMats(Dictionary<string, Dictionary<string, string>> table)
    {
        table["Context"] = new(StringComparer.OrdinalIgnoreCase)
        {
            ["RenderToAsset"] = "Camera",
        };
        // package names the third vertex colour target after the workflow
        table["VertexColorTarget"] = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Metallic"] = "Reflectance",
            ["Specular"] = "Reflectance",
        };
        // we never encode alpha, so package sRGBAlpha reads as plain sRGB
        table["PreferredProfile"] = new(StringComparer.OrdinalIgnoreCase)
        {
            ["sRGBAlpha"] = "sRGB",
        };
    }

    // no profile stored so the first slot decides. package PBS and toon read metalness, occlusion, specular as sRGB
    // and ours as stored, so a picture still open after links resolve is fixed to sRGB. layered occlusion stays linear -xlinka
    private static readonly HashSet<string> SrgbDataSlotsMats = new(StringComparer.Ordinal)
    {
        "MetallicMap", "MetallicGlossMap", "OcclusionMap", "SpecularMap",
        "MetallicMap0", "MetallicMap1", "SpecularMap0", "SpecularMap1", "SpecularMap2", "SpecularMap3",
        "MetallicMap01", "MetallicMap23",
    };

    // after links resolve, needs materials, textures, meshes and renderers wired
    internal static void FinishMats(ICollection<IWorldElement> built)
    {
        FinishProfilesMats(built);
        FinishWireframesMats(built);
        FinishViewOverridesMats(built);
    }

    // two overrides on one renderer and view get merged, the first keeps its materials and fills gaps from the rest
    // which go. otherwise each would draw its own copy
    private static void FinishViewOverridesMats(IEnumerable<IWorldElement> built)
    {
        var kept = new Dictionary<(Component, Components.ViewMaterialScope), Components.ViewMaterialOverride>();
        foreach (var element in built)
        {
            if (element is not Components.ViewMaterialOverride view || view.IsDestroyed || view.Renderer.Target is not { } renderer)
                continue;
            var key = (renderer, view.View.Value);
            if (!kept.TryGetValue(key, out var first))
            {
                kept[key] = view;
                continue;
            }
            foreach (var slot in view.Overrides)
            {
                bool named = false;
                foreach (var held in first.Overrides)
                    named |= held.Index.Value == slot.Index.Value;
                if (named)
                    continue;
                var added = first.Overrides.Add();
                added.Index.Value = slot.Index.Value;
                added.Material.Target = slot.Material.Target;
            }
            view.Destroy();
        }
    }

    private static void FinishProfilesMats(IEnumerable<IWorldElement> built)
    {
        foreach (var element in built)
        {
            if (element is not MaterialProvider material || element.IsDestroyed)
                continue;
            foreach (var field in material.GetType().GetFields())
            {
                if (!SrgbDataSlotsMats.Contains(field.Name)
                    || field.GetValue(material) is not AssetRef<TextureAsset> slot
                    || slot.Target is not ImageProvider { Profile.Value: TextureProfile.Slot } picture)
                    continue;
                picture.Profile.Value = TextureProfile.sRGB;
            }
        }
    }

    private static void MergeMats(Dictionary<string, Dictionary<string, string>> table, string ours, params (string Stored, string To)[] pairs)
    {
        if (!table.TryGetValue(ours, out var members))
            table[ours] = members = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (stored, to) in pairs)
            members.TryAdd(stored, to);
    }

    static void ApplyMats(Component component, DataTreeDictionary data)
    {
        ApplyMatsFilters(component, data);
        ApplyMatsSpecial(component, data);
        ApplyMatsExisting(component, data);
        ApplyMatsText(component, data);
        DecodeMetallicMats(component, data);
        switch (component)
        {
            case PBS_SurfaceBase surface:
                surface.Workflow.Value = WorkflowMats(data);
                ApplySurfaceMats(surface, data);
                break;
            case PBS_TwoLayer twoLayer:
                twoLayer.Workflow.Value = WorkflowMats(data);
                break;
            case PBS_Splatmap splat:
                splat.Workflow.Value = WorkflowMats(data);
                break;
            case Projection360Material or RefractMaterial or ReflectionMaterial:
                ReportRasterStateMats(component, data);
                break;
            // imported matcaps count V from the bottom so flip their lookup once - xlinka
            case CheckerTextureProvider solid when StoredColourMats(data, "Color") is { } colour:
                solid.ColorA.Value = colour;
                solid.ColorB.Value = colour;
                if ((data.TryGetNode("Size") as DataTreeDictionary)?.TryGetNode("Data") is DataTreeList size
                    && ReadNumbers(size) is { Length: >= 2 } extent && extent[0] >= 1f && extent[1] >= 1f)
                {
                    solid.Width.Value = (int)extent[0];
                    solid.Height.Value = (int)extent[1];
                    solid.CellSize.Value = (int)System.Math.Max(extent[0], extent[1]);
                }
                break;
            case Components.ViewMaterialOverride view:
                view.View.Value = StoredMats(data, "Context") switch
                {
                    "UserView" => Components.ViewMaterialScope.OwnEyes,
                    "ExternalView" => Components.ViewMaterialScope.ExternalView,
                    "Mirror" => Components.ViewMaterialScope.Mirror,
                    "Portal" => Components.ViewMaterialScope.Portal,
                    "Camera" or "RenderToAsset" => Components.ViewMaterialScope.Camera,
                    _ => Components.ViewMaterialScope.OtherViews,
                };
                break;
            case MatcapMaterial matcap:
                matcap.MatcapScale.Value = new float2(1f, -1f);
                matcap.MatcapOffset.Value = new float2(0f, 1f);
                break;
            case XiexeToonMaterial toon:
                toon.MatcapScale.Value = new float2(1f, -1f);
                toon.MatcapOffset.Value = new float2(0f, 1f);
                break;
            case PBS_MultiUV multiUV:
                multiUV.Workflow.Value = WorkflowMats(data);
                UvSetMats(multiUV.AlbedoUV, data, "AlbedoUV");
                UvSetMats(multiUV.SecondaryAlbedoUV, data, "SecondaryAlbedoUV");
                UvSetMats(multiUV.EmissionMapUV, data, "EmissionMapUV");
                UvSetMats(multiUV.SecondaryEmissionMapUV, data, "SecondaryEmissionMapUV");
                UvSetMats(multiUV.NormalMapUV, data, "NormalMapUV");
                UvSetMats(multiUV.OcclusionMapUV, data, "OcclusionMapUV");
                UvSetMats(multiUV.MetallicMapUV, data, "MetallicMapUV");
                UvSetMats(multiUV.SpecularMapUV, data, "SpecularMapUV");
                break;
        }
    }

    // specular types store reflectance as colours and maps, metallic as values and maps, layered types append the
    // layer number to the name
    private static PBSWorkflow WorkflowMats(DataTreeDictionary data)
    {
        foreach (var name in data.Children.Keys)
        {
            if (name.StartsWith("SpecularColor", StringComparison.Ordinal) || name.StartsWith("SpecularMap", StringComparison.Ordinal))
                return PBSWorkflow.Specular;
        }
        return PBSWorkflow.Metallic;
    }

    private static void UvSetMats(Sync<TextureUVChannel> set, DataTreeDictionary data, string name)
    {
        if (StoredMats(data, name) is IConvertible index and not string)
            set.Value = (TextureUVChannel)System.Math.Clamp(Convert.ToInt32(index, System.Globalization.CultureInfo.InvariantCulture), 0, 3);
    }

    private static void ApplySurfaceMats(PBS_SurfaceBase surface, DataTreeDictionary data)
    {
        if (StoredMats(data, "Transparent") is bool transparent)
            surface.AlphaHandling.Value = transparent ? AlphaHandling.AlphaBlend : AlphaHandling.Opaque;
        if (StoredMats(data, "ForceZWrite") is bool forceZWrite)
            surface.ZWrite.Value = forceZWrite ? ZWrite.On : ZWrite.Auto;
    }

    // raster member values that change nothing
    private static readonly (string Member, string[] Neutral)[] NeutralRasterMats =
    {
        ("ColorMask", new[] { "RGBA" }),
        ("RectClip", new[] { "False" }),
        ("StencilComparison", new[] { "Always", "Disabled" }),
        ("StencilOperation", new[] { "Keep" }),
        ("ZTest", new[] { "LessOrEqual", "Less" }),
        ("ZWrite", new[] { "Auto" }),
        ("OffsetFactor", new[] { "0" }),
        ("OffsetUnits", new[] { "0" }),
    };

    private static void ReportRasterStateMats(Component component, DataTreeDictionary data)
    {
        foreach (var (member, neutral) in NeutralRasterMats)
        {
            // only members this type has no field for, a ZWrite on a projection lands by itself
            if (ResolveMemberName(component, member) != HandledMats || StoredMats(data, member) is not { } value)
                continue;
            string text = Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;
            if (member == "ZWrite" && text == "Off" && component is RefractMaterial)
                continue;
            // stencil ref 0 with LessOrEqual passes everywhere
            if (member == "StencilComparison" && text == "LessOrEqual"
                && StoredMats(data, "StencilID") is IConvertible id && Convert.ToInt32(id, System.Globalization.CultureInfo.InvariantCulture) == 0)
                continue;
            if (Array.IndexOf(neutral, text) >= 0)
                continue;
            Logging.Logger.Warn($"Package import: {component.GetType().Name} on '{component.Slot?.Name}' stores {member} = {text}, which has no effect on ours.");
        }
    }

    private static color? StoredColourMats(DataTreeDictionary data, string name)
        => (data.TryGetNode(name) as DataTreeDictionary)?.TryGetNode("Data") is { } node
            && TryConvert(node, typeof(color), out var value, static url => url, name) && value is color colour
            ? colour
            : null;

    private static object? StoredMats(DataTreeDictionary data, string name)
        => (data.TryGetNode(name) as DataTreeDictionary)?.TryGetNode("Data") is DataTreeValue value ? value.Value : null;
}
