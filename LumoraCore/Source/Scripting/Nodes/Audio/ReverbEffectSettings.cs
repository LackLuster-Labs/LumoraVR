// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Audio;
using Lumora.Core.Components.Audio;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Audio/Reverb/Reverb Settings", Capability.WorldRead, Description = "A reverb effect's or a reverb zone's settings as one value, as its fields hold them.")]
[FormerName("ReverbZoneSettings", Signature = "reverbZone")]
public sealed class ReverbEffectSettings : ReadNode
{
    [return: Port("settings")]
    public static ReverbSettings Run(ScriptContext ctx, ReverbEffect? effect)
        => ScriptReads.Visible(ctx, effect) ? effect!.Settings : default;

    [return: Port("settings")]
    public static ReverbSettings Run(ScriptContext ctx, ReverbZone? zone)
        => ScriptReads.Visible(ctx, zone) ? zone!.Settings : default;
}
