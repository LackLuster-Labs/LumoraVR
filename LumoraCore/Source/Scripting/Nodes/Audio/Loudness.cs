// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.Audio;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// RMS, peak = amplitude over 50 ms, full-scale sine 0.707 and 1. momentary, short-term, integrated = EBU R128 LUFS
// over 400 ms, 3 s, since start
// -infinity for silence. an analyser out of the scripts view reads silence
[Node("Audio/Analysis/Loudness", Capability.WorldRead, Description = "How loud an analyser hears its output.",
    Keywords = "volume, level, how loud, rms, peak, lufs, meter, amplitude")]
public sealed class Loudness : ReadNode
{
    public static void Run(ScriptContext ctx, AudioAnalyzer? analyzer, out float rms, out float peak, out float momentary,
        out float shortTerm, out float integrated)
    {
        bool visible = ScriptReads.Visible(ctx, analyzer);
        rms = visible ? analyzer!.Rms : 0f;
        peak = visible ? analyzer!.Peak : 0f;
        momentary = visible ? analyzer!.MomentaryLoudness : float.NegativeInfinity;
        shortTerm = visible ? analyzer!.ShortTermLoudness : float.NegativeInfinity;
        integrated = visible ? analyzer!.IntegratedLoudness : float.NegativeInfinity;
    }
}
