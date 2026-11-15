// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Assets;
using Lumora.Core.Audio;
using Lumora.Core.Components.Audio;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Media/Play One Shot To End", Capability.Audio, Description = "Plays an audio clip once and answers ended once it has played through, or failed when it does not load or is cut off first. It goes under the parent and follows it, or under the object these nodes stand on when nothing is wired there. The point is a world position; with no point it plays right on the parent.",
    Keywords = "wait, await, finished, ended, on end, done, sound effect, play at slot, play at position")]
[Answers("ended", "failed")]
public sealed class OneShotToEnd : AwaitNode<SoundEnded>
{
    // old form with point measured from the object the nodes stand on. first declared so saved cards with no sig
    // still open on it -xlinka
    [FormerForm]
    public static void Start(ScriptContext ctx, AwaitTicket<SoundEnded> ticket, IAssetProvider<AudioClip>? clip, float3 point,
        float volume = 1f, float speed = 1f, float spatialBlend = 1f, float doppler = 0f, float minDistance = 1f,
        float maxDistance = ScriptSounds.DefaultReach, int priority = 128)
        => Play(ctx, ticket, clip, point, speed,
            new ScriptSounds.Sound(volume, speed, spatialBlend, doppler, minDistance, maxDistance, priority, Space: AudioDistanceSpace.Global),
            null, false, false);

    [Preferred]
    public static void Start(ScriptContext ctx, AwaitTicket<SoundEnded> ticket, IAssetProvider<AudioClip>? clip, [TellsUnwired] Slot? parent,
        [TellsUnwired("on the parent")] float3 point, float volume = 1f, float speed = 1f, float spatialBlend = 1f, float doppler = 0f,
        float minDistance = 1f, float maxDistance = ScriptSounds.DefaultReach, int priority = 128)
    {
        bool parentWired = !ctx.IsUnwired(nameof(parent));
        bool pointGiven = !ctx.IsUnwired(nameof(point));
        Play(ctx, ticket, clip, pointGiven ? point : float3.Zero, speed,
            new ScriptSounds.Sound(volume, speed, spatialBlend, doppler, minDistance, maxDistance, priority, Space: AudioDistanceSpace.Global),
            parent, parentWired, pointGiven);
    }

    private static void Play(ScriptContext ctx, AwaitTicket<SoundEnded> ticket, IAssetProvider<AudioClip>? clip, float3 point, float speed,
        in ScriptSounds.Sound how, Slot? parent, bool parentWired, bool worldPoint)
    {
        Slot? sound;
        string? why;
        try
        {
            sound = ScriptSounds.TryPlay(ctx, clip, point, how, parent, parentWired, false, out why, worldPoint);
        }
        catch
        {
            ticket.Abandon();
            throw;
        }
        if (sound == null)
        {
            ticket.Answer("failed", new SoundEnded(why ?? "the sound did not play"));
            return;
        }

        var player = sound.GetComponent<AudioClipPlayer>();
        string? error = null;
        // when the clip would end at its play speed, for a sound removed in the same long frame it finished in,
        // before a poll saw it finish
        double through = double.PositiveInfinity;
        ScriptWaits.Watch(ctx, ticket, () =>
        {
            double now = ctx.World.Time.TotalTime;
            if (player == null || player.IsDestroyed || sound.IsDestroyed)
            {
                if (error == null && now >= through)
                    return ("ended", new SoundEnded(string.Empty));
                return ("failed", new SoundEnded(error ?? "the sound stopped before its clip played through"));
            }
            if (player.LoadError is { } reason)
                error = "the clip does not load: " + reason;
            if (player.IsFinished)
                return ("ended", new SoundEnded(string.Empty));
            if (player.IsPlaying && player.ClipLength > 0.0 && speed > 0f)
                through = now + System.Math.Max(0.0, player.ClipLength - player.Position) / speed - 0.05;
            return null;
        });
    }
}
