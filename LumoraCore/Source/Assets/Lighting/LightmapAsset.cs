// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Threading.Tasks;

namespace Lumora.Core.Assets;

public sealed class LightmapAsset : LoadableAsset
{
    // counted in stored bytes so block compressed layers count at the size they take compressed - xlinka
    public const int MaxBytes = 512 * 1024 * 1024;
    public byte[]? RawBytes { get; private set; }

    // set by the renderer, block compressed is 1 byte a texel a layer instead of 8 - xlinka
    public static Func<bool>? BlockCompression { get; set; }
    public static Func<long>? BakeVideoMemory { get; set; }
    private static bool? _blockCompressed;

    public static bool BlockCompressed
    {
        get
        {
            if (_blockCompressed is { } known) return known;
            if (BlockCompression is not { } ask) return false;
            bool answer = ask();
            _blockCompressed = answer;
            return answer;
        }
    }

    public static int StoredBytesPerTexel => BlockCompressed ? 1 : 8;

    // 0 when the renderer cant tell - xlinka
    public static long BakeVideoMemoryBytes => BakeVideoMemory?.Invoke() ?? 0;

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

    // a hook lets the file go once its lighting is up, a whole world held 125 MB of it for nothing, and reads it back
    // from the store if it ever needs it again - xlinka
    public void ReleaseBytes() => RawBytes = null;

    public async Task<byte[]?> ReadBytesAsync()
    {
        if (RawBytes is { } held) return held;
        var bytes = await AssetManager.RequestGather(AssetURL).ConfigureAwait(false);
        return bytes is { Length: > 0 } && bytes.Length <= MaxBytes ? bytes : null;
    }

    public override void Unload() => RawBytes = null;
}
