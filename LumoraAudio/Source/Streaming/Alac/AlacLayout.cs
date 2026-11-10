// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.IO;

namespace Lumora.Audio;

// every packet but the last holds Config.FrameLength frames
internal sealed class AlacLayout : ClipLayout
{
    public AlacLayout(AlacConfig config, Mp4SampleTable table, long priming, long frames, string formatName)
    {
        Config = config;
        Table = table;
        Priming = priming;
        Frames = frames;
        FormatName = formatName;
    }

    public AlacConfig Config { get; }

    public Mp4SampleTable Table { get; }

    // decoded frames in front of the first heard one
    public long Priming { get; }

    public override int Channels => Config.Channels;
    public override int SampleRate => Config.SampleRate;
    public override long Frames { get; }
    public override uint ChannelMask => Config.ChannelMask;
    public override string FormatName { get; }

    public override ClipDecoder CreateDecoder(Stream stream) => new AlacClipDecoder(stream, this);
}
