// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Audio;

// holds nothing, so one serves every player and Dispose is a no-op
internal sealed class DecodedClipTap : ClipTap
{
    private readonly AudioClipData _clip;

    public DecodedClipTap(AudioClipData clip)
    {
        _clip = clip;
    }

    public override StereoSample FrameAt(int frame) => _clip.FrameAt(frame);

    public override WideSample WideFrameAt(int frame) => _clip.WideFrameAt(frame);
}
