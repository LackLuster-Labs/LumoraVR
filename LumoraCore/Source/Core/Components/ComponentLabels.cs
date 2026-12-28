// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Core.Components;

// what people call a component where that isnt its class name. lists, inspector titles and search go by this, saves
// and graphs never see it so a label can change whenever -xlinka
public static class ComponentLabels
{
    private static readonly Dictionary<string, string> Labels = new(StringComparer.Ordinal)
    {
        ["LitMaterial"] = "PBSMetallic",
        ["LitSpecularMaterial"] = "PBSSpecular",
        ["LitTwoSidedMaterial"] = "PBSTwoSided",
        ["LitFrontBackMaterial"] = "PBSDualSidedMetallic",
        ["LitFrontBackSpecularMaterial"] = "PBSDualSidedSpecular",
        ["LitTriplanarMaterial"] = "PBSTriplanar",
        ["LitTriplanarSurfaceMaterial"] = "PBSTriplanarSurface",
        ["LitVertexColorMaterial"] = "PBSVertexColor",
        ["LitTintMaskMaterial"] = "PBSColorMaskMetallic",
        ["LitTintMaskSpecularMaterial"] = "PBSColorMaskSpecular",
        ["LitDisplaceMaterial"] = "PBSDisplaceMetallic",
        ["LitDisplaceSpecularMaterial"] = "PBSDisplaceSpecular",
        ["LitProximityMaterial"] = "PBSDistanceLerpMetallic",
        ["LitProximitySpecularMaterial"] = "PBSDistanceLerpSpecular",
        ["LitSliceMaterial"] = "PBSSliceMetallic",
        ["LitSliceSpecularMaterial"] = "PBSSliceSpecular",
        ["LitStencilMaterial"] = "PBSStencilMetallic",
        ["LitStencilSpecularMaterial"] = "PBSStencilSpecular",
        ["LitVoronoiMaterial"] = "PBSVoronoiCrystal",
        ["LitFoliageMaterial"] = "PBSFoliage",
        ["LitMultiUVMaterial"] = "PBSMultiUV",
        ["LitSplatMaterial"] = "PBSSplatmap",
        ["LitTerrainMaterial"] = "PBSTerrain",
        ["LitTopCoverMaterial"] = "PBSTopCover",
        ["LitTwoLayerMaterial"] = "PBSTwoLayer",
        ["LitRimMaterial"] = "PBSRim",
        ["LitIntersectGlowMaterial"] = "PBSIntersectGlow",

        ["ScriptNodeTool"] = "LoomTool",

        ["SpringChain"] = "DynamicBoneChain",
        ["SpringSphereCollider"] = "DynamicBoneSphereCollider",
        ["SpringCapsuleCollider"] = "DynamicBoneCapsuleCollider",
        ["SpringBoxCollider"] = "DynamicBoneBoxCollider",
        ["SpringPlaneCollider"] = "DynamicBonePlaneCollider",
        ["SpringHullCollider"] = "DynamicBoneHullCollider",
        ["SpringPlayerColliders"] = "DynamicBonePlayerColliders",
    };

    private static readonly Dictionary<string, Localization.LocaleText> Worded = new(StringComparer.Ordinal)
    {
        ["ItemInfo"] = ItemInfoLocale.Name,
    };

    // extra words for search only
    private static readonly Dictionary<string, string> AlsoKnownAs = new(StringComparer.Ordinal)
    {
        ["MagnetSocket"] = "Snap Target Snapping",
        ["MagnetGuide"] = "Snap Snapper Snapping",
        ["Magnet"] = "Snapper Snap Snapping",
    };

    public static string Of(Type type)
    {
        if (type != null && Worded.TryGetValue(type.Name, out var words))
            return words.Resolve();
        return type != null && Labels.TryGetValue(type.Name, out var label) ? label : ComponentLibrary.DisplayName(type!);
    }

    // case, spaces and underscores dont count, so pbs metallic finds PBS_Metallic
    public static bool Matches(Type type, string query)
    {
        string wanted = Plain(query);
        if (wanted.Length == 0)
            return true;
        return Plain(Of(type)).Contains(wanted, StringComparison.Ordinal)
            || Plain(ComponentLibrary.DisplayName(type)).Contains(wanted, StringComparison.Ordinal)
            || (AlsoKnownAs.TryGetValue(type.Name, out var words) && Plain(words).Contains(wanted, StringComparison.Ordinal));
    }

    private static string Plain(string text) => string.Create(CountPlain(text), text, static (span, from) =>
    {
        int at = 0;
        foreach (char c in from)
        {
            if (c is not (' ' or '_'))
                span[at++] = char.ToLowerInvariant(c);
        }
    });

    private static int CountPlain(string text)
    {
        int count = 0;
        foreach (char c in text)
        {
            if (c is not (' ' or '_'))
                count++;
        }
        return count;
    }
}
