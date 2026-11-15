// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Buffers;
using Lumora.Audio;
using Lumora.Core.Assets;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Assets/Audio/Clip Samples", Capability.WorldRead, Description = "A stretch of a clip's samples, count of them from start seconds in, and the rate they play at: one channel (0 first), or with channel -1 every channel averaged. A clip longer than 30 seconds plays from its file: it gives at most 4096 samples, of its first two channels, and right after a jump it can give fewer or none for a frame while that stretch is decoded.",
    Keywords = "audio data, pcm, read audio clip, samples of clip, visualizer, waveform")]
public sealed class ClipSamples : ReadNode
{
    [return: Port("samples")]
    public static ScriptList<float> Run(ScriptContext ctx, IAssetProvider<AudioClip>? clip, out int rate, out float length,
        float start = 0f, int count = 1024, int channel = -1)
    {
        rate = 0;
        length = 0f;
        var samples = new ScriptList<float>(ctx.Collections);
        var data = clip is Component provider && ScriptReads.Visible(ctx, provider) ? clip.Asset?.Data : null;
        if (data == null)
            return samples;
        rate = data.SampleRate;
        length = (float)data.Duration;
        int channels = data.Channels;
        if (count <= 0 || !float.IsFinite(start) || channel >= channels)
            return samples;

        int frames = data.FrameCount;
        // a time on a sample comes in as a float that can sit just under it
        int first = (int)System.Math.Clamp(System.Math.Floor((double)start * rate + 0.01), 0, frames);
        if (data.Stream is { } stream)
            return Streamed(stream, samples, first, count, channel);

        int n = System.Math.Min(System.Math.Min(count, ScriptAudioAnalysis.MaxSamples), frames - first);
        var pcm = data.Samples;
        for (int i = 0; i < n; i++)
        {
            int at = (first + i) * channels;
            if (channel >= 0)
            {
                samples.Add(pcm[at + channel]);
                continue;
            }
            float sum = 0f;
            for (int c = 0; c < channels; c++)
                sum += pcm[at + c];
            samples.Add(sum / channels);
        }
        return samples;
    }

    // reads the clip's window, decoded by the clip stream thread. nothing here touches the file
    private static ScriptList<float> Streamed(StreamedClip stream, ScriptList<float> samples, int first, int count, int channel)
    {
        if (channel >= 2)
            return samples;
        int want = System.Math.Min(count, StreamedClip.MaxWindowFrames);
        var window = ArrayPool<StereoSample>.Shared.Rent(want);
        try
        {
            int got = stream.ReadWindow(first, window.AsSpan(0, want));
            bool mono = stream.Channels == 1;
            for (int i = 0; i < got; i++)
            {
                var frame = window[i];
                samples.Add(channel == 0 || mono ? frame.left : channel == 1 ? frame.right : (frame.left + frame.right) * 0.5f);
            }
        }
        finally
        {
            ArrayPool<StereoSample>.Shared.Return(window);
        }
        return samples;
    }
}
