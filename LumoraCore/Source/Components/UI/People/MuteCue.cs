// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Audio;
using Lumora.Core.Localization;

namespace Lumora.Core.Components.UI;

// the mute key says nothing on its own, so each press gets a chime and on a screen a short corner notice. the dash
// buttons show their own state and leave this be -xlinka
[ComponentCategory("Hidden")]
public sealed class MuteCue : Component
{
    // the notice starts this far into its life so it goes after a couple of seconds, not the usual six
    private const float NoticeAge = 4f;

    private static readonly LocaleText Muted = "Dash.Voice.KeyMuted".AsLocale("Microphone muted");
    private static readonly LocaleText Unmuted = "Dash.Voice.KeyUnmuted".AsLocale("Microphone on");

    private int _heard;
    private NoticeChime? _chime;

    public override void OnAwake()
    {
        base.OnAwake();
        _heard = MicTalk.KeyFlips;
    }

    public override void OnCommonUpdate()
    {
        base.OnCommonUpdate();
        int flips = MicTalk.KeyFlips;
        if (flips == _heard)
            return;
        _heard = flips;
        bool muted = EngineSettings.MicrophoneMuted;

        if (EngineSettings.NoticeSoundMute && Slot is { IsDestroyed: false } slot)
        {
            if (_chime is not { IsDestroyed: false })
                _chime = NoticeChime.Make(slot);
            _chime.Play(muted ? NoticeChime.Kind.Mute : NoticeChime.Kind.Unmute);
        }

        // a headset has no corner and a card ahead would sit behind an open dash
        if (!EngineSettings.NoticeMute || Engine.Current?.InputInterface?.IsVRActive != false)
            return;
        var focus = Engine.Current?.WorldManager?.FocusedWorld;
        if (focus == null || focus.IsDestroyed)
            return;
        string title = (muted ? Muted : Unmuted).Resolve();
        focus.RunSynchronously(() => FavouriteNotice.ShowLocal(focus, null, title, string.Empty, age: NoticeAge));
    }
}
