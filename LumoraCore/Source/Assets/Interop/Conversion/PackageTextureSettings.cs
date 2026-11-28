// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Globalization;
using Lumora.Core.Persistence;

namespace Lumora.Core.Assets.Interop;

public static partial class PackageMemberMapper
{
    private static void ApplyPicture(ImageProvider picture, DataTreeDictionary data)
    {
        if (StoredFlag(data, "MipMaps") is bool mips)
            picture.GenerateMipmaps.Value = mips;

        // no cap = nothing stored. a cap snaps to our size buckets when the texture loads
        if (StoredPicture(data, "MaxSize") is IConvertible cap and not string and not bool)
        {
            int size = Convert.ToInt32(cap, CultureInfo.InvariantCulture);
            if (size > 0)
                picture.MaxSizeOverride.Value = size;
        }

        bool uncompressed = StoredFlag(data, "Uncompressed") == true
            || StoredPicture(data, "PreferredFormat") is string format && format.StartsWith("Raw", StringComparison.Ordinal);
        if (uncompressed)
            picture.AllowCompression.Value = false;

        // no filter stored = package default, our slots already do that
        picture.Filter.Value = StoredPicture(data, "FilterMode") switch
        {
            "Point" => TextureFilter.Point,
            "Anisotropic" => TextureFilter.Anisotropic,
            "Bilinear" or "Trilinear" => TextureFilter.Linear,
            _ => TextureFilter.Slot,
        };
        // package wrap modes are always explicit, an unstored one means its default, repeat
        if (picture.WrapModeU.Value == TextureWrapMode.Slot)
            picture.WrapModeU.Value = TextureWrapMode.Repeat;
        if (picture.WrapModeV.Value == TextureWrapMode.Slot)
            picture.WrapModeV.Value = TextureWrapMode.Repeat;
    }

    private static object? StoredPicture(DataTreeDictionary data, string member) =>
        ((data.TryGetNode(member) as DataTreeDictionary)?.TryGetNode("Data") as DataTreeValue)?.Value;

    private static bool? StoredFlag(DataTreeDictionary data, string member) => StoredPicture(data, member) switch
    {
        bool flag => flag,
        string text when bool.TryParse(text, out bool parsed) => parsed,
        _ => null,
    };
}
