// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Assets;
using Lumora.Core.Files;

namespace Lumora.Core.Components.Assets;

[ComponentCategory("Assets")]
public sealed class TextFileProvider : StaticAssetProvider<TextFileAsset>
{
    // every peer loads this as soon as it sees it so a file: or web address here would read that peers disk or call a
    // strangers server. fuck that
    protected override Uri ProcessURL(Uri assetURL)
        => StoredFiles.IsStoreAddress(assetURL) ? base.ProcessURL(assetURL) : null!;
}
