// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Audio;
using Lumora.Core.Assets;
using Lumora.Core.Components.Audio;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// an output gives its source's count and how many of those it plays. anything that isn't a sound gives 0 and an empty name
[Node("Audio/Channels/Channel Count", Capability.WorldRead, Description = "How many channels an audio source or a clip has and what speakers they are for (Mono, Stereo, Quad, 5.1, 7.1). Given an output, also how many of its source's channels it plays. Channel numbers start at 0, in the usual order: front left, front right, center, sub, then the surround pairs, back before side. A layout without some of these skips them, so on quad 2 and 3 are the back pair.",
    Keywords = "surround, 5.1, 7.1, quad, mono, stereo, speakers, multichannel, how many channels, channel count, surround clip, speakers of clip")]
[FormerName("ClipChannels", Signature = "audioclip")]
public sealed class ChannelCount : ReadNode
{
    [return: Port("channels")]
    public static int Run(ScriptContext ctx, Component? source, out int carried, out string speakers)
    {
        carried = 0;
        speakers = string.Empty;
        if (!ScriptReads.Visible(ctx, source))
            return 0;
        var output = source as AudioOutput;
        IAudioDataSource? sound = output != null ? output.ResolvedSource : source as IWorldAudioDataSource;
        if (sound == null)
            return 0;
        int channels = System.Math.Clamp(sound.ChannelCount, 1, WideSample.MaxChannels);
        speakers = AudioSpeakerLayout.For(channels, sound.ChannelMask).Name;
        carried = output != null ? output.CarriedChannels : channels;
        return channels;
    }

    [return: Port("channels")]
    public static int Run(ScriptContext ctx, IAssetProvider<AudioClip>? clip, out string speakers)
    {
        speakers = string.Empty;
        var data = clip is Component provider && ScriptReads.Visible(ctx, provider) ? clip.Asset?.Data : null;
        if (data == null)
            return 0;
        speakers = data.Channels > WideSample.MaxChannels ? $"{data.Channels} channels" : data.Layout.Name;
        return data.Channels;
    }
}
