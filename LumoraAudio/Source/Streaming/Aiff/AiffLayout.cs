// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.IO;

namespace Lumora.Audio;

internal sealed class AiffLayout : ClipLayout
{
    public AiffLayout(int channels, int sampleRate, long frames, long dataOffset, AiffEncoding encoding, int width)
    {
        Channels = channels;
        SampleRate = sampleRate;
        Frames = frames;
        DataOffset = dataOffset;
        Encoding = encoding;
        Width = width;
    }

    public override int Channels { get; }
    public override int SampleRate { get; }
    public override long Frames { get; }
    public override string FormatName => "AIFF";

    public long DataOffset { get; }
    public AiffEncoding Encoding { get; }

    // bytes per sample
    public int Width { get; }

    public int BlockAlign => Channels * Width;

    public override ClipDecoder CreateDecoder(Stream stream) => new AiffClipDecoder(stream, this);
}
