// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.IO;

namespace Lumora.Audio;

// always 48 kHz whatever the source rate
// channel order is mono/stereo as is, family 1 remapped from Vorbis order, family 255 as stored with mask 0
// so up to 8 of those play as the default speakers for the count, past 8 the first 8 play as 7.1
internal sealed class OpusLayout : ClipLayout
{
    private readonly OpusPageIndex _index;

    public OpusLayout(OpusPageIndex index) => _index = index;

    public override int Channels => _index.Head.Channels;
    public override int SampleRate => OpusPacketDecoder.SampleRate;
    public override long Frames => _index.Frames;
    public override string FormatName => "Opus";

    public override ClipDecoder CreateDecoder(Stream stream) => new OpusClipDecoder(stream, _index);
}
