// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Threading.Tasks;

namespace Lumora.Core.Assets;

public sealed class LightmapAsset : LoadableAsset
{
    public const int MaxBytes = 512 * 1024 * 1024;
    public byte[]? RawBytes { get; private set; }

    protected override async Task LoadSelf()
    {
        var bytes = await AssetManager.RequestGather(AssetURL).ConfigureAwait(false);
        if (bytes == null || bytes.Length == 0 || bytes.Length > MaxBytes)
        {
            FailLoad("Missing or oversized lightmap asset");
            return;
        }
        RawBytes = bytes;
        Version++;
    }

    public override void Unload() => RawBytes = null;
}
