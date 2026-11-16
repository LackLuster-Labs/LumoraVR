// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.Audio;
using Lumora.Core.Components.Media;
using Lumora.Core.Media;

namespace Lumora.Core.Scripting;

internal static class ScriptMedia
{
    public static IPlayable? Find(ScriptContext ctx, Slot? slot)
    {
        if (!ScriptReads.Reached(ctx, slot))
            return null;
        foreach (var component in slot!.Components)
        {
            if (component is IPlayable playable && !component.IsDestroyed)
                return playable;
        }
        ctx.Fail($"nothing on {ScriptReads.Named(slot)} plays");
        return null;
    }

    // the player wired in, for a slot that carries more than one
    public static IPlayable? Find(ScriptContext ctx, Component? player)
    {
        if (!ScriptReads.Reached(ctx, player, "player"))
            return null;
        if (player is IPlayable playable)
            return playable;
        ctx.Fail($"the {player!.GetType().Name} on {ScriptReads.Named(player)} does not play");
        return null;
    }

    public static void Control(ScriptContext ctx, Slot? slot, Action<IPlayable> act) => ControlFound(ctx, Find(ctx, slot), act);

    public static void Control(ScriptContext ctx, Component? player, Action<IPlayable> act) => ControlFound(ctx, Find(ctx, player), act);

    public static void ControlFound(ScriptContext ctx, IPlayable? playable, Action<IPlayable> act)
    {
        if (playable == null)
            return;
        // a cue plays only on the calling machine and writes nothing anyone else sees
        if (playable is AudioCuePlayer)
        {
            act(playable);
            return;
        }
        if (TransportOf(playable) is not { } transport)
        {
            ctx.Fail($"the player on {ScriptReads.Named(playable as Component)} cannot be controlled");
            return;
        }
        ScriptWrites.Check(ctx, transport);
        act(playable);
    }

    private static SyncPlayback? TransportOf(IPlayable playable) => playable switch
    {
        Animator animator => animator.Playback,
        VideoTextureProvider video => video.Playback,
        AudioClipPlayer clip => clip.Playback,
        VideoPlayer player => player.Provider?.Playback,
        AudioPlayer player => player.Transport?.Playback,
        _ => null,
    };
}
