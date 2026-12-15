// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Assets;

// index of a font inside a .ttc or .otc collection. 0 is the default variant so For returns null for it - xlinka
public sealed record FontFaceVariant(int Index) : IAssetVariantDescriptor
{
    public static FontFaceVariant? For(int index) => index > 0 ? new FontFaceVariant(index) : null;

    public static int IndexOf(LoadableAsset asset) => (asset.TargetVariant as FontFaceVariant)?.Index ?? 0;
}
