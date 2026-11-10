// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Audio;

// decoded clips share one tap across players, streamed clips give each player its own tap and decoder so two
// far-apart players never fight over a read position
// FrameAt is for the one thread reading the tap, usually the mixer, and never blocks -xlinka
public abstract class ClipTap : IDisposable
{
    // stereo. silence out of range or for a streamed frame not decoded yet
    public abstract StereoSample FrameAt(int frame);

    // the same frame with every channel the clip plays, for a source that keeps them apart
    public virtual WideSample WideFrameAt(int frame) => WideSample.FromStereo(FrameAt(frame));

    // next read position and whether it wraps, so a streamed tap decodes ahead
    // any thread. a paused player calls it from the world frame so a seek is ready before play is pressed
    public virtual void Expect(int frame, bool loop)
    {
    }

    // reading thread only, like FrameAt. false on a streamed tap while its block is still decoding
    // lets a player wait out a seek in silence and fade in, not play half a block
    public virtual bool Ready(int frame) => true;

    // frames served as silence because they weren't decoded in time
    public virtual long Missed => 0;

    public virtual bool IsStreamed => false;

    public virtual void Dispose()
    {
    }
}
