// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Audio;
using Lumora.Core.Components.Interaction;

namespace Lumora.Core.Components.Audio;

// Runs on the holder. World limits, mute and whisper still apply; release preserves manual voice changes made while held.
[ComponentCategory("Audio")]
public sealed class StageMicrophone : GrabEventBehaviour
{
    public readonly Sync<VoiceMode> HeldVoiceMode;

    private VoiceMode? _before;
    private VoiceMode _given;

    public StageMicrophone()
    {
        HeldVoiceMode = new Sync<VoiceMode>(this, VoiceMode.Shout);
    }

    public bool IsRaising => _before != null;

    protected override void OnGrabbed(Grabbable carrier)
    {
        var user = World?.LocalUser;
        if (user == null || user.IsDestroyed || _before != null)
            return;
        var current = user.VoiceMode;
        if (current is VoiceMode.Mute or VoiceMode.Whisper)
            return;
        var wanted = HeldVoiceMode.Value;
        if (wanted > user.MaxAllowedVoiceMode)
            wanted = user.MaxAllowedVoiceMode;
        if (wanted <= current)
            return;
        _before = current;
        _given = wanted;
        user.VoiceMode = wanted;
    }

    protected override void OnReleased(Grabbable carrier) => GiveBack();

    public override void OnDestroy()
    {
        GiveBack();
        base.OnDestroy();
    }

    private void GiveBack()
    {
        if (_before is not { } before)
            return;
        _before = null;
        var user = World?.LocalUser;
        if (user == null || user.IsDestroyed || user.VoiceMode != _given)
            return;
        user.VoiceMode = before;
    }
}
