// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.IO;

namespace Lumora.Audio;

// every sample decodes to one block of Config.FrameLength frames at the core rate, whatever the time base says
// so tick durations are only read to find Priming and Frames
internal sealed class Mp4AacLayout : ClipLayout
{
    public Mp4AacLayout(AacConfig config, Mp4SampleTable table, long priming, long frames, string formatName)
    {
        Config = config;
        Table = table;
        Priming = priming;
        Frames = frames;
        FormatName = formatName;
    }

    public AacConfig Config { get; }

    public Mp4SampleTable Table { get; }

    // decoded frames in front of the first heard one
    public long Priming { get; }

    public override int Channels => Config.Channels;
    public override int SampleRate => Config.SampleRate;
    public override long Frames { get; }
    public override uint ChannelMask => Config.ChannelMask;
    public override string FormatName { get; }

    public override ClipDecoder CreateDecoder(Stream stream) => new Mp4ClipDecoder(stream, this);
}
