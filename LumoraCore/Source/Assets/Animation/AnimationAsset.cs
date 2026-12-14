// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Threading.Tasks;
using Lumora.Core.Assets.Animation;

namespace Lumora.Core.Assets;

public sealed class AnimationAsset : LoadableAsset
{
    public AnimationClip? Clip { get; private set; }

    // seconds, 0 when nothing is loaded
    public float Duration => Clip?.Duration ?? 0f;

    public int TrackCount => Clip?.TrackCount ?? 0;

    protected override async Task LoadSelf()
    {
        var bytes = await AssetManager.RequestGather(AssetURL).ConfigureAwait(false);
        if (bytes == null || bytes.Length == 0)
        {
            FailLoad($"No animation data gathered for {AssetURL}");
            return;
        }

        if (!AnimationClip.LooksLikeClip(bytes))
        {
            // bad magic is nearly always a URL pointing at the wrong asset so fail with that here, not some shit
            // parse exception from the decoder
            FailLoad($"Data at {AssetURL} is not an animation clip");
            return;
        }

        try
        {
            Clip = AnimationClip.FromBytes(bytes);
        }
        catch (System.Exception ex)
        {
            FailLoad($"Failed to decode animation clip from {AssetURL}: {ex.Message}");
            return;
        }

        Version++;
    }

    public override void Unload()
    {
        Clip = null;
    }
}
