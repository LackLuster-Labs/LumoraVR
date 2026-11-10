// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Audio;
using Lumora.Core.Audio;
using Lumora.Core.Math;
using Lumora.Core.Persistence;

namespace Lumora.Core.Components.Audio;

// whisper absent on purpose, an avatar doesnt get to retune how far a whisper travels -xlinka
[ComponentCategory("Audio")]
public class AvatarAudioConfiguration : UserRootComponent
{
    public readonly VoiceModeConfig Normal = new();
    public readonly VoiceModeConfig Shout = new();
    public readonly VoiceModeConfig Broadcast = new();

    private bool _seeded;

    // seed presets only on the machine that MADE the component, peers get the values with it
    // OnAwake runs on every decode so each joiner would stomp all over the owners voice settings -xlinka
    public override void OnInit()
    {
        base.OnInit();
        if (IsMintedHere)
            SeedPresets();
    }

    // a save from before a mode existed leaves it at the plain field defaults, that mode gets its preset
    public override void Load(DataTreeNode node, LoadControl control)
    {
        base.Load(node, control);
        if (!Normal.ValueCameFromData)
            Normal.ApplyPreset(VoiceMode.Normal);
        if (!Shout.ValueCameFromData)
            Shout.ApplyPreset(VoiceMode.Shout);
        if (!Broadcast.ValueCameFromData)
            Broadcast.ApplyPreset(VoiceMode.Broadcast);
    }

    private void SeedPresets()
    {
        if (_seeded)
            return;
        _seeded = true;
        Normal.ApplyPreset(VoiceMode.Normal);
        Shout.ApplyPreset(VoiceMode.Shout);
        Broadcast.ApplyPreset(VoiceMode.Broadcast);
    }

    public VoiceModeConfig? TryGetConfig(VoiceMode mode) => mode switch
    {
        VoiceMode.Normal => Normal,
        VoiceMode.Shout => Shout,
        VoiceMode.Broadcast => Broadcast,
        _ => null,
    };
}
