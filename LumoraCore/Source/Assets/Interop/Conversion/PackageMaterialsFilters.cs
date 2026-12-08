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
    static void AliasesMatsFilters(Dictionary<string, string> aliases)
    {
    }
}

public static partial class PackageMemberMapper
{
    // members aliased to this never land by name, ApplyMatsFilters uses them where they mean something
    private const string HandledMatsFilters = "\u0000matsf";

    private static readonly string[] ScreenFiltersMatsFilters =
        { "ScreenGammaMaterial", "ScreenGrayscaleMaterial", "ScreenInvertMaterial", "ScreenPixelateMaterial", "ScreenPosterizeMaterial", "ScreenDepthMaterial" };

    static void MemberAliasesMatsFilters(Dictionary<string, Dictionary<string, string>> table)
    {
        // clip rect is stored as a corner + size record, the by-name copy can't read it
        foreach (var filter in ScreenFiltersMatsFilters)
            MergeMatsFilters(table, filter, ("Rect", HandledMatsFilters));
        // package picks a shared screen grab or one per object. ours copies the screen once per frame either way, so
        // it changes nothing
        MergeMatsFilters(table, "ScreenPixelateMaterial", ("PerObject", HandledMatsFilters));
        MergeMatsFilters(table, "UnlitDepthImageMaterial", ("Color", "ColorTexture"), ("Depth", "DepthTexture"));
    }

    private static void MergeMatsFilters(Dictionary<string, Dictionary<string, string>> table, string ours, params (string Stored, string To)[] pairs)
    {
        if (!table.TryGetValue(ours, out var members))
            table[ours] = members = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (stored, to) in pairs)
            members.TryAdd(stored, to);
    }

    static void ApplyMatsFilters(Component component, DataTreeDictionary data)
    {
        var rect = component switch
        {
            ScreenGammaMaterial gamma => gamma.ClipRect,
            ScreenGrayscaleMaterial grayscale => grayscale.ClipRect,
            ScreenInvertMaterial invert => invert.ClipRect,
            ScreenPixelateMaterial pixelate => pixelate.ClipRect,
            ScreenPosterizeMaterial posterize => posterize.ClipRect,
            ScreenDepthMaterial depth => depth.ClipRect,
            _ => null,
        };
        if (rect != null && RectMatsFilters(data) is { } stored)
            rect.Value = stored;
    }

    // corner, the minimum, and size in canvas x/y, y up, same layout as ours
    // canvas space isnt mirrored on import, mesh space is
    private static Rect? RectMatsFilters(DataTreeDictionary data)
    {
        if ((data.TryGetNode("Rect") as DataTreeDictionary)?.TryGetNode("Data") is not DataTreeDictionary record)
            return null;
        float? Field(string name)
        {
            var node = record.TryGetNode(name);
            if (node is DataTreeDictionary holder && holder.TryGetNode("Data") is { } inner)
                node = inner;
            return node is DataTreeValue { Value: IConvertible value } && value is not string and not bool
                ? Convert.ToSingle(value, CultureInfo.InvariantCulture) : null;
        }
        if (Field("X") is not { } x || Field("Y") is not { } y || Field("Width") is not { } width || Field("Height") is not { } height)
            return null;
        if (!float.IsFinite(x) || !float.IsFinite(y) || !float.IsFinite(width) || !float.IsFinite(height))
            return null;
        return new Rect(x, y, width, height);
    }
}
