// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.Audio;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// this machines mixer measures it and only while something asks, so the first read after a quiet while is 0
[Node("Audio/Channels/Channel Level", Capability.WorldRead, Description = "How loud one of the channels an output plays was in the last mixer block, 0 the first: RMS (a sine of amplitude A reads 0.707 A), peak, and RMS in decibels.",
    Keywords = "channel meter, per channel volume, vu meter, surround meter, speaker level")]
public sealed class ChannelLevel : ReadNode
{
    [return: Port("level")]
    public static float Run(ScriptContext ctx, Component? output, int channel, out float peak, out float decibels)
    {
        peak = 0f;
        float level = output is AudioOutput sound && ScriptReads.Visible(ctx, sound) ? sound.ChannelLevel(channel, out peak) : 0f;
        decibels = ScriptAudioAnalysis.Decibels(level);
        return level;
    }
}
