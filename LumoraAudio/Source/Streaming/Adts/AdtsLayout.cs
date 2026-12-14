// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.IO;

namespace Lumora.Audio;

internal sealed class AdtsLayout : ClipLayout
{
    public AdtsLayout(AacConfig config, AdtsFrameIndex index)
    {
        Config = config;
        Index = index;
        Frames = index.BlockCount * config.FrameLength;
    }

    public AacConfig Config { get; }

    public AdtsFrameIndex Index { get; }

    public override int Channels => Config.Channels;
    public override int SampleRate => Config.SampleRate;
    public override long Frames { get; }
    public override uint ChannelMask => Config.ChannelMask;
    public override string FormatName => "AAC";

    public override ClipDecoder CreateDecoder(Stream stream) => new AdtsClipDecoder(stream, this);
}
