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
    static void AliasesMatsSpecial(Dictionary<string, string> aliases)
    {
        aliases["ProceduralSkyMaterial"] = "SkyAtmosphereMaterial";
        // older packages still store the volume material's old name
        aliases["VolumeUnlitMaterial"] = "VolumeTextureMaterial";
        aliases["VolumeAdditiveMaterial"] = "VolumeTextureMaterial";
        aliases["DebugMaterial"] = "MeshDebugMaterial";
        aliases["TextureDebugMaterial"] = "TextureChannelMaterial";
        aliases["UV_RectMaterial"] = "UVRectMaterial";
        aliases["UI_CircleSegment"] = "UICircleSegmentMaterial";
        // flat toon entries need the Xiexe material to retain emission and ramp settings - xlinka
        aliases["FlatLitToonMaterial"] = "ToonExtendedMaterial";

        Carried.Add("LegacyCircleSegmentMaterial");
        Carried.Add("BuiltInMaterial");
    }
}

public static partial class PackageMemberMapper
{
    // aliased members skip direct assignment and ApplyMatsSpecial handles them - xlinka
    private const string HandledSpecial = "\u0000matss";

    static void MemberAliasesMatsSpecial(Dictionary<string, Dictionary<string, string>> table)
    {
        MergeSpecial(table, "VolumeTextureMaterial", ("Mode", "DisplayMode"), ("Exp", "Exponent"));

        // package distance lerp passes vertex colour through and never multiplies it in, so both vertex colour
        // members do nothing
        MergeSpecial(table, "UnlitProximityMaterial", ("UseVertexColors", HandledSpecial),
            ("VertexColorInterpolationSpace", HandledSpecial));

        // Offset is a colour offset and the position rule would mirror it by name, so read as stored
        MergeSpecial(table, "MeshDebugMaterial", ("Offset", HandledSpecial));

        // both rects are UV rects, flipped with V
        // stored ZTest never reached the package shader, it always depth tests normally
        MergeSpecial(table, "UVRectMaterial", ("Rect", HandledSpecial), ("ClipRect", HandledSpecial),
            ("ZTest", HandledSpecial));

        MergeSpecial(table, "UICircleSegmentMaterial", ("Rect", HandledSpecial));

        // a base colour under a stack of directional gradients, read whole in GradientSkySpecial
        MergeSpecial(table, "SkyGradientMaterial", ("BaseColor", HandledSpecial), ("_gradients", HandledSpecial));

        // flat toon AlphaCutoff lands on ours by name. shadow strength, outline tint and colour mask tiling have no member
        // on the rebuilt toon and get dropped
        // outline is read whole in ApplyMatsSpecial for both
        MergeSpecial(table, "ToonExtendedMaterial", ("Shadow", HandledSpecial),
            ("OutlineTint", HandledSpecial), ("ColorMaskScale", HandledSpecial), ("ColorMaskOffset", HandledSpecial),
            ("Outline", HandledSpecial), ("OutlineWidth", HandledSpecial));
    }

    private static void MergeSpecial(Dictionary<string, Dictionary<string, string>> table, string ours,
        params (string Stored, string To)[] pairs)
    {
        if (!table.TryGetValue(ours, out var members))
            table[ours] = members = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (stored, to) in pairs)
            members.TryAdd(stored, to);
    }

    static void ApplyMatsSpecial(Component component, DataTreeDictionary data)
    {
        switch (component)
        {
            case MeshDebugMaterial debug:
                if (ReadNumberArray(data, "Offset") is { Length: >= 3 } offset)
                    debug.Offset.Value = new float3(offset[0], offset[1], offset[2]);
                break;

            case UVRectMaterial uvRect:
                if (RectSpecial(StoredSpecial(data, "Rect")) is { } rect)
                    uvRect.InnerRect.Value = FlipVSpecial(rect);
                // unset clip is stored as null, any stored rect turns the clip on
                if (data.TryGetNode("ClipRect") != null)
                {
                    var clip = RectSpecial(StoredSpecial(data, "ClipRect"));
                    uvRect.UseClipRect.Value = clip.HasValue;
                    if (clip is { } clipRect)
                        uvRect.ClipRect.Value = FlipVSpecial(clipRect);
                }
                break;

            case UICircleSegmentMaterial segment:
                // clip in mesh XY, not a UV rect, kept as stored
                if (RectSpecial(StoredSpecial(data, "Rect")) is { } segmentRect)
                    segment.ClipRect.Value = segmentRect;
                break;

            case ToonExtendedMaterial toon:
                ApplyToonOutlineSpecial(toon, data);
                break;

            case SkyGradientMaterial sky:
                GradientSkySpecial(sky, data);
                break;
        }
    }

    private struct SkyBand
    {
        public float3 Direction;
        public float3 From, To;
        public float FromAlpha, ToAlpha;
        public float Spread, Start, End, Exp;
        public bool Additive;
    }

    // sample sky gradients at zenith horizon and nadir in linear light
    // only a sufficiently narrow gradient becomes the sun - xlinka
    private static void GradientSkySpecial(SkyGradientMaterial sky, DataTreeDictionary data)
    {
        var baseColor = StoredColorMats(data, "BaseColor") is { } stored ? Linear(stored) : float3.Zero;
        var bands = new List<SkyBand>();
        if (StoredSpecial(data, "_gradients") is DataTreeList list)
        {
            foreach (var node in list)
            {
                if (node is not DataTreeDictionary entry || bands.Count >= 16)
                    continue;
                var band = new SkyBand { Spread = 0.5f, Start = 0f, End = 1f, Exp = 1f, Direction = float3.Up };
                if (entry.TryGetNode("Direction") is DataTreeDictionary { } holder && holder.TryGetNode("Data") is { } raw
                    && TryConvert(raw, typeof(float3), out var dir, static url => url, "Direction") && dir is float3 d
                    && d.LengthSquared > 1e-12f)
                    band.Direction = d.Normalized;
                if (StoredColorMats(entry, "FromColor") is { } from)
                {
                    band.From = Linear(from);
                    band.FromAlpha = from.a;
                }
                if (StoredColorMats(entry, "ToColor") is { } to)
                {
                    band.To = Linear(to);
                    band.ToAlpha = to.a;
                }
                band.Spread = FieldSpecial(entry, "Spread") ?? band.Spread;
                band.Start = FieldSpecial(entry, "From") ?? band.Start;
                band.End = FieldSpecial(entry, "To") ?? band.End;
                band.Exp = FieldSpecial(entry, "Exp") ?? band.Exp;
                band.Additive = StoredSpecial(entry, "BlendMode") is DataTreeValue { Value: var mode }
                    && (mode is string text ? text == "Additive" : mode is IConvertible number && Convert.ToInt32(number, CultureInfo.InvariantCulture) == 4);
                bands.Add(band);
            }
        }

        int sun = -1;
        for (int i = 0; i < bands.Count; i++)
        {
            if (bands[i].Spread > 0f && bands[i].Spread <= 0.1f && (sun < 0 || bands[i].Spread < bands[sun].Spread))
                sun = i;
        }

        var horizon = float3.Zero;
        for (int i = 0; i < 8; i++)
        {
            float angle = i * MathF.PI / 4f;
            horizon += SkyAt(baseColor, bands, sun, new float3(MathF.Cos(angle), 0f, MathF.Sin(angle)));
        }
        sky.TopColor.Value = Gamma(SkyAt(baseColor, bands, sun, float3.Up));
        sky.HorizonColor.Value = Gamma(horizon / 8f);
        sky.BottomColor.Value = Gamma(SkyAt(baseColor, bands, sun, float3.Down));

        if (sun < 0)
        {
            sky.SunIntensity.Value = 0f;
            return;
        }
        var blob = bands[sun];
        var (centre, alpha) = BandAt(blob, 0f);
        // our disc and glow add 1.18 of the sun colour at its middle, the package blob adds its own colour once
        sky.SunDirection.Value = blob.Direction;
        sky.SunColor.Value = Gamma(centre);
        sky.SunIntensity.Value = System.Math.Clamp(alpha / 1.18f, 0f, 16f);
        float reach = MathF.Acos(System.Math.Clamp(1f - 2f * blob.Spread, -1f, 1f));
        sky.SunSize.Value = System.Math.Clamp(reach * 0.5f, 0.001f, 0.5f);
        float edge = MathF.Cos(reach);
        sky.SunGlowPower.Value = edge > 0f && edge < 1f
            ? System.Math.Clamp(MathF.Log(0.5f) / (0.22f * MathF.Log(edge)), 1f, 512f)
            : sky.SunGlowPower.Value;
    }

    private static float3 SkyAt(float3 baseColor, List<SkyBand> bands, int skip, float3 direction)
    {
        var c = baseColor;
        for (int i = 0; i < bands.Count; i++)
        {
            if (i == skip)
                continue;
            var band = bands[i];
            if (band.Spread <= 0f)
                continue;
            float r = (0.5f - float3.Dot(direction, band.Direction) * 0.5f) / band.Spread;
            if (r > 1f)
                continue;
            var (colour, alpha) = BandAt(band, r);
            c = band.Additive ? c + colour * alpha : float3.Lerp(c, colour, alpha);
        }
        return c;
    }

    private static (float3 Colour, float Alpha) BandAt(in SkyBand band, float r)
    {
        r = MathF.Pow(System.Math.Max(r, 0f), band.Exp);
        float span = band.End - band.Start;
        float t = System.Math.Clamp(System.Math.Abs(span) > 1e-6f ? (r - band.Start) / span : r >= band.End ? 1f : 0f, 0f, 1f);
        return (float3.Lerp(band.From, band.To, t), band.FromAlpha + (band.ToAlpha - band.FromAlpha) * t);
    }

    private static float3 Linear(colorHDR c)
        => new(ColorSpace.GammaToLinear(c.r), ColorSpace.GammaToLinear(c.g), ColorSpace.GammaToLinear(c.b));

    private static color Gamma(float3 c)
        => new(System.Math.Clamp(ColorSpace.LinearToGamma(c.x), 0f, 1f), System.Math.Clamp(ColorSpace.LinearToGamma(c.y), 0f, 1f),
            System.Math.Clamp(ColorSpace.LinearToGamma(c.z), 0f, 1f), 1f);

    // package pushes outlines out by width / 100 in mesh units, only with a style set. ours by width in model-space
    // metres
    // style lands on Outline, None included, so a stored width cant draw a hull the package didnt
    private static void ApplyToonOutlineSpecial(ToonExtendedMaterial toon, DataTreeDictionary data)
    {
        if (data.TryGetNode("OutlineWidth") == null && data.TryGetNode("Outline") == null)
            return;
        var style = StoredSpecial(data, "Outline") is DataTreeValue { Value: string name } ? name : null;
        toon.OutlineStyle.Value = style switch
        {
            _ when "Lit".Equals(style, StringComparison.OrdinalIgnoreCase) => ToonOutlineStyle.Lit,
            _ when "Emissive".Equals(style, StringComparison.OrdinalIgnoreCase) => ToonOutlineStyle.Emissive,
            _ => ToonOutlineStyle.None,
        };
        bool drawn = toon.OutlineStyle.Value != ToonOutlineStyle.None;
        float width = StoredSpecial(data, "OutlineWidth") is DataTreeValue { Value: IConvertible stored } && stored is not string and not bool
            ? Convert.ToSingle(stored, CultureInfo.InvariantCulture) : 1f;
        toon.OutlineWidth.Value = drawn && float.IsFinite(width) ? System.Math.Max(width, 0f) * 0.01f : 0f;
    }

    // package V counts up from the bottom, ours down from the top, meshes come in mirrored
    private static Rect FlipVSpecial(in Rect rect) => new Rect(rect.x, 1f - rect.y - rect.height, rect.width, rect.height);

    // stored rect = corner + size record
    private static Rect? RectSpecial(DataTreeNode? node)
    {
        if (node is not DataTreeDictionary rect)
            return null;
        if (FieldSpecial(rect, "X") is not { } x || FieldSpecial(rect, "Y") is not { } y
            || FieldSpecial(rect, "Width") is not { } width || FieldSpecial(rect, "Height") is not { } height)
            return null;
        return new Rect(x, y, width, height);
    }

    private static float? FieldSpecial(DataTreeDictionary record, string member)
        => StoredSpecial(record, member) is DataTreeValue { Value: IConvertible value } && value is not string and not bool
            && Convert.ToSingle(value, CultureInfo.InvariantCulture) is var number && float.IsFinite(number)
            ? number : null;

    // stored value, under the member's Data or bare
    private static DataTreeNode? StoredSpecial(DataTreeDictionary data, string member)
    {
        var node = data.TryGetNode(member);
        return node is DataTreeDictionary holder && holder.TryGetNode("Data") is { } inner ? inner : node;
    }
}
