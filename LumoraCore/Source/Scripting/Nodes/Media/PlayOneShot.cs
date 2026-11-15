// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Audio;
using Lumora.Core.Assets;
using Lumora.Core.Audio;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Media/Play One Shot", Capability.Audio, Description = "Plays a clip once, then the sound removes itself. It goes under the parent and follows it, or under the object these nodes stand on when nothing is wired there. The point is a world position, like the one Global Position gives; with no point it plays right on the parent. Local Only plays it on this machine alone.",
    Keywords = "sound effect, sfx, play sound, one shot, play clip, local sound, root, play at slot, play at position, play at point")]
public sealed class PlayOneShot : ActionNode
{
    // first four are the old forms with point measured from where the sound goes. saved cards keep that so nothing
    // moves on them and new cards or form steps only ever get the world point ones below. parent sits in front of
    // point on those so the saved sig tells them apart, a bit shit but the sig is all a save keeps -xlinka
    [FormerForm]
    [return: Port("sound")]
    public static Slot? Run(ScriptContext ctx, IAssetProvider<AudioClip>? clip, float3 point, float volume = 1f, float speed = 1f,
        float spatialBlend = 1f, float doppler = 0f, float minDistance = 1f, float maxDistance = ScriptSounds.DefaultReach, int priority = 128)
        => ScriptSounds.PlayOnce(ctx, clip, point,
            new ScriptSounds.Sound(volume, speed, spatialBlend, doppler, minDistance, maxDistance, priority, Space: AudioDistanceSpace.Global));

    [FormerForm]
    [return: Port("sound")]
    public static Slot? Run(ScriptContext ctx, IAssetProvider<AudioClip>? clip, float3 point, float volume = 1f, float speed = 1f,
        float spatialBlend = 1f, float doppler = 0f, float minDistance = 1f, float maxDistance = ScriptSounds.DefaultReach, int priority = 128,
        AudioRolloffCurve rolloff = AudioRolloffCurve.LogarithmicFadeOff, AudioTypeGroup group = AudioTypeGroup.SoundEffect,
        AudioDistanceSpace distanceSpace = AudioDistanceSpace.Global, float minScale = 0f, float maxScale = 0f,
        bool ignoreEffects = false, bool global = false, [TellsUnwired] Slot? parent = null)
        => ScriptSounds.PlayOnce(ctx, clip, point,
            new ScriptSounds.Sound(volume, speed, spatialBlend, doppler, minDistance, maxDistance, priority, rolloff, group,
                distanceSpace, minScale, maxScale, ignoreEffects, global), parent, parent != null || !ctx.TookUnwired);

    [FormerForm]
    [return: Port("sound")]
    public static Slot? Run(ScriptContext ctx, IAssetProvider<AudioClip>? clip, float3 point, float volume = 1f, float speed = 1f,
        float spatialBlend = 1f, float doppler = 0f, float minDistance = 1f, float maxDistance = ScriptSounds.DefaultReach, int priority = 128,
        AudioRolloffCurve rolloff = AudioRolloffCurve.LogarithmicFadeOff, AudioTypeGroup group = AudioTypeGroup.SoundEffect,
        AudioDistanceSpace distanceSpace = AudioDistanceSpace.Global, float minScale = 0f, float maxScale = 0f,
        bool ignoreEffects = false, bool global = false, [TellsUnwired] Slot? parent = null, bool localOnly = false)
        => ScriptSounds.PlayOnce(ctx, clip, point,
            new ScriptSounds.Sound(volume, speed, spatialBlend, doppler, minDistance, maxDistance, priority, rolloff, group,
                distanceSpace, minScale, maxScale, ignoreEffects, global), parent, parent != null || !ctx.TookUnwired, localOnly);

    [FormerForm]
    [return: Port("sound")]
    public static Slot? Run(ScriptContext ctx, IAssetProvider<AudioClip>? clip, float3 point, float volume = 1f, float speed = 1f,
        float spatialBlend = 1f, float doppler = 0f, float minDistance = 1f, float maxDistance = ScriptSounds.DefaultReach, int priority = 128,
        [TellsUnwired] Slot? parent = null)
        => ScriptSounds.PlayOnce(ctx, clip, point,
            new ScriptSounds.Sound(volume, speed, spatialBlend, doppler, minDistance, maxDistance, priority, Space: AudioDistanceSpace.Global),
            parent, parent != null || !ctx.TookUnwired);

    [Preferred]
    [return: Port("sound")]
    public static Slot? Run(ScriptContext ctx, IAssetProvider<AudioClip>? clip, [TellsUnwired] Slot? parent,
        [TellsUnwired("on the parent")] float3 point, float volume = 1f, float speed = 1f, float spatialBlend = 1f, float doppler = 0f,
        float minDistance = 1f, float maxDistance = ScriptSounds.DefaultReach, int priority = 128)
    {
        bool parentWired = !ctx.IsUnwired(nameof(parent));
        bool pointGiven = !ctx.IsUnwired(nameof(point));
        return ScriptSounds.PlayOnce(ctx, clip, pointGiven ? point : float3.Zero,
            new ScriptSounds.Sound(volume, speed, spatialBlend, doppler, minDistance, maxDistance, priority, Space: AudioDistanceSpace.Global),
            parent, parentWired, worldPoint: pointGiven);
    }

    [return: Port("sound")]
    public static Slot? Run(ScriptContext ctx, IAssetProvider<AudioClip>? clip, [TellsUnwired] Slot? parent,
        [TellsUnwired("on the parent")] float3 point, float volume = 1f, float speed = 1f, float spatialBlend = 1f, float doppler = 0f,
        float minDistance = 1f, float maxDistance = ScriptSounds.DefaultReach, int priority = 128,
        AudioRolloffCurve rolloff = AudioRolloffCurve.LogarithmicFadeOff, AudioTypeGroup group = AudioTypeGroup.SoundEffect,
        AudioDistanceSpace distanceSpace = AudioDistanceSpace.Global, float minScale = 0f, float maxScale = 0f,
        bool ignoreEffects = false, bool global = false, bool localOnly = false)
    {
        bool parentWired = !ctx.IsUnwired(nameof(parent));
        bool pointGiven = !ctx.IsUnwired(nameof(point));
        return ScriptSounds.PlayOnce(ctx, clip, pointGiven ? point : float3.Zero,
            new ScriptSounds.Sound(volume, speed, spatialBlend, doppler, minDistance, maxDistance, priority, rolloff, group,
                distanceSpace, minScale, maxScale, ignoreEffects, global), parent, parentWired, localOnly, pointGiven);
    }
}
