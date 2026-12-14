// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using Lumora.Core.Math;
using Lumora.Core.Persistence;

namespace Lumora.Core.Assets.Interop;

public static partial class PackageTypeMap
{
    static void AliasesMatsExisting(Dictionary<string, string> aliases)
    {
    }
}

public static partial class PackageMemberMapper
{
    // members aliased to this never land by name, ApplyMatsExisting handles them
    private const string HandledMatsExisting = "\u0000matse";

    static void MemberAliasesMatsExisting(Dictionary<string, Dictionary<string, string>> table)
    {
        // this material keeps UseVertexColors plural
        // imported UV indices are zero based and neutral saturation is 1 - xlinka
        MergeMatsExisting(table, "ToonExtendedMaterial", ("UseVertexColors", "UseVertexColor"),
            ("AlbedoUV", HandledMatsExisting), ("NormalUV", HandledMatsExisting), ("MetallicUV", HandledMatsExisting),
            ("OcclusionUV", HandledMatsExisting), ("EmissionUV", HandledMatsExisting), ("ThicknessUV", HandledMatsExisting),
            ("Saturation", HandledMatsExisting), ("ColorMask", HandledMatsExisting), ("__legacyCutout", HandledMatsExisting));

        // FrontTexture is our Texture
        MergeMatsExisting(table, "UnlitOverlayMaterial", ("FrontTexture", "BaseTexture"), ("Sidedness", HandledMatsExisting));
        MergeMatsExisting(table, "UnlitFresnelOverlayMaterial", ("Sidedness", HandledMatsExisting));
        MergeMatsExisting(table, "UnlitMaterial", ("Sidedness", HandledMatsExisting));
        // package lerp texture replaces the scalar, ours multiplies it
        MergeMatsExisting(table, "UnlitFresnelBlendMaterial", ("Sidedness", HandledMatsExisting), ("Lerp", HandledMatsExisting));

        // wireframe thickness is pixels or metres depending on ScreenSpace, two-sided here means culling plus the
        // inner colours
        // its one texture multiplies lines and fill alike
        MergeMatsExisting(table, "UnlitWireframeMaterial", ("Exp", "EdgeShiftExponent"), ("Texture", "FillTexture"),
            ("Thickness", HandledMatsExisting), ("DoubleSided", HandledMatsExisting));

        // screen is copied once per frame either way, PerObject means nothing here
        MergeMatsExisting(table, "ScreenBlurMaterial", ("Sidedness", HandledMatsExisting), ("PerObject", HandledMatsExisting),
            ("ColorMask", HandledMatsExisting));

        foreach (var filter in new[] { "ScreenHSVMaterial", "ScreenLUTMaterial", "ScreenThresholdMaterial", "ScreenColorMatrixMaterial" })
            MergeMatsExisting(table, filter, ("Sidedness", HandledMatsExisting));

        // package placeholders for canvas state the stencil surface never uses
        MergeMatsExisting(table, "LitStencilSpecularMaterial", ("__rectClipDummy", HandledMatsExisting),
            ("__rectDummy", HandledMatsExisting));
    }

    private static void MergeMatsExisting(Dictionary<string, Dictionary<string, string>> table, string ours, params (string Stored, string To)[] pairs)
    {
        if (!table.TryGetValue(ours, out var members))
            table[ours] = members = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (stored, to) in pairs)
            members.TryAdd(stored, to);
    }

    static void ApplyMatsExisting(Component component, DataTreeDictionary data)
    {
        switch (component)
        {
            case ToonExtendedMaterial toon:
                ApplyXiexeExisting(toon, data);
                break;
            case UnlitOverlayMaterial overlay:
                overlay.Culling.Value = SidednessExisting(data, overlay.Culling.Value);
                if (StoredExisting(data, "FrontTexture") is string && StoredExisting(data, "BehindTexture") is null)
                    Logging.Logger.Warn($"Package import: OverlayUnlitMaterial on '{component.Slot?.Name}' has a front texture and none behind; the behind state reads the front one here.");
                break;
            case UnlitFresnelOverlayMaterial fresnel:
                fresnel.Culling.Value = SidednessExisting(data, fresnel.Culling.Value);
                break;
            // unlit has its own Auto culling so a later blend change still picks the sides
            case UnlitMaterial unlit:
                unlit.Culling.Value = TextExisting(data, "Sidedness") == "Auto" ? Culling.Auto : SidednessExisting(data, unlit.Culling.Value);
                break;
            case UnlitFresnelBlendMaterial lerp:
                lerp.Culling.Value = SidednessExisting(data, lerp.Culling.Value);
                if (StoredExisting(data, "LerpTexture") is string)
                    lerp.Blend.Value = 1f;
                else if (FloatExisting(data, "Lerp") is float amount)
                    lerp.Blend.Value = amount;
                break;
            case UnlitWireframeMaterial wireframe:
                ApplyWireframeExisting(wireframe, data);
                break;
            case ScreenBlurMaterial blur:
                // package blur = plain scatter, no tint and no fade
                blur.Mode.Value = BlurMode.Scatter;
                blur.Tint.Value = new colorHDR(0f, 0f, 0f, 0f);
                blur.Opacity.Value = 1f;
                blur.Culling.Value = SidednessExisting(data, blur.Culling.Value);
                ReportColorMaskExisting(component, data);
                break;
            case ScreenHSVMaterial hsv:
                hsv.Culling.Value = SidednessExisting(data, hsv.Culling.Value);
                break;
            case ScreenLUTMaterial lut:
                lut.Culling.Value = SidednessExisting(data, lut.Culling.Value);
                break;
            case ScreenThresholdMaterial threshold:
                threshold.Culling.Value = SidednessExisting(data, threshold.Culling.Value);
                break;
            case ScreenColorMatrixMaterial matrix:
                matrix.Culling.Value = SidednessExisting(data, matrix.Culling.Value);
                break;
        }
    }

    private static void ApplyXiexeExisting(ToonExtendedMaterial toon, DataTreeDictionary data)
    {
        // package maps each carry their own transform
        toon.MapsFollowBase.Value = false;
        // no ramp mask, package reads the ramps bottom row and ours counts rows from the top
        toon.ShadowRampRow.Value = 1f;
        toon.SlidersScaleMap.Value = true;
        if (FloatExisting(data, "Reflectivity") is float reflectivity)
            toon.MatcapStrength.Value = reflectivity;

        UvSetExisting(toon.BaseUV, data, "AlbedoUV");
        UvSetExisting(toon.NormalUV, data, "NormalUV");
        UvSetExisting(toon.MetallicUV, data, "MetallicUV");
        UvSetExisting(toon.OcclusionUV, data, "OcclusionUV");
        UvSetExisting(toon.GlowUV, data, "EmissionUV");
        UvSetExisting(toon.ThicknessUV, data, "ThicknessUV");

        if (FloatExisting(data, "Saturation") is float saturation)
            toon.Saturation.Value = saturation - 1f;

        // old saves without BlendMode mark a cutout with this flag only
        if (StoredExisting(data, "__legacyCutout") is true && data.TryGetNode("BlendMode") == null)
            toon.AlphaMode.Value = AlphaMode.Cutout;

        // opaque either way, unwritten alpha looks the same in the world
        // a flat toon's ColorMask is a mask texture, the rebuild into this toon drops it
        ReportColorMaskExisting(toon, data);
    }

    private static void ApplyWireframeExisting(UnlitWireframeMaterial wireframe, DataTreeDictionary data)
    {
        bool screenSpace = StoredExisting(data, "ScreenSpace") is true;
        if (FloatExisting(data, "Thickness") is float thickness)
        {
            // imported screen width counts twice the pixels from each edge - xlinka
            if (screenSpace)
                wireframe.PixelWidth.Value = System.Math.Clamp(thickness, 0.1f, 20f);
            else
                wireframe.WorldWidth.Value = thickness;
        }

        if (StoredExisting(data, "DoubleSided") is bool doubleSided)
        {
            wireframe.Culling.Value = doubleSided ? Culling.None : Culling.Back;
            wireframe.UseBackColors.Value = doubleSided;
        }
        wireframe.TextureTintsLines.Value = StoredExisting(data, "Texture") is string;
    }

    // package names the face to DRAW, Auto draws both on a blended surface
    private static Culling SidednessExisting(DataTreeDictionary data, Culling current)
    {
        if (TextExisting(data, "Sidedness") is not { } sidedness)
            return current;
        bool blended = TextExisting(data, "BlendMode") is "Alpha" or "Transparent" or "Additive" or "Multiply";
        return sidedness switch
        {
            "Auto" => blended ? Culling.None : Culling.Back,
            "Front" => Culling.Back,
            "Back" => Culling.Front,
            "Double" or "DualSided" or "Both" => Culling.None,
            _ => current,
        };
    }

    private static void ReportColorMaskExisting(Component component, DataTreeDictionary data)
    {
        if (TextExisting(data, "ColorMask") is { } text && Enum.TryParse<ColorMask>(text, out var mask)
            && mask is not (ColorMask.RGBA or ColorMask.RGB))
            Logging.Logger.Warn($"Package import: {component.GetType().Name} on '{component.Slot?.Name}' stores ColorMask = {text}, which has no effect on ours.");
    }

    private static void UvSetExisting(Sync<TextureUVChannel> set, DataTreeDictionary data, string name)
    {
        if (StoredExisting(data, name) is IConvertible index and not string)
            set.Value = (TextureUVChannel)System.Math.Clamp(Convert.ToInt32(index, CultureInfo.InvariantCulture), 0, 3);
    }

    private static float? FloatExisting(DataTreeDictionary data, string name)
        => StoredExisting(data, name) is IConvertible value and not string and not bool
            ? Convert.ToSingle(value, CultureInfo.InvariantCulture)
            : null;

    private static string? TextExisting(DataTreeDictionary data, string name)
        => StoredExisting(data, name) as string;

    private static object? StoredExisting(DataTreeDictionary data, string name)
        => (data.TryGetNode(name) as DataTreeDictionary)?.TryGetNode("Data") is DataTreeValue value ? value.Value : null;
}
