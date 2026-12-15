// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Assets;

public sealed record TextureVariantDescriptor(
    bool GenerateMipmaps,
    TextureWrapMode WrapU,
    TextureWrapMode WrapV,
    bool IsNormalMap,
    int MaxSize = 0,
    TextureCompressionKind Compression = TextureCompressionKind.Block,
    TextureProfile Profile = TextureProfile.Slot,
    TextureFilter Filter = TextureFilter.Slot) : IAssetVariantDescriptor
{
    internal bool BundledIcon { get; init; }

    public static readonly TextureVariantDescriptor Default =
        new(GenerateMipmaps: true, TextureWrapMode.Repeat, TextureWrapMode.Repeat, IsNormalMap: false);

    public TextureVariantId ResolveVariant(int sourceWidth, int sourceHeight) =>
        TextureVariantId.Select(sourceWidth, sourceHeight, MaxSize, GenerateMipmaps, Compression);
}
