// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Audio;
using Lumora.Core.Assets;
using Lumora.Core.Audio;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Audio;

public static class OneShotBuilder
{
    // a sound under another user's body goes to the world root at the same point
    public static Slot? Play(Slot under, IAssetProvider<AudioClip> clip, in float3 globalPoint, float volume, float speed,
        float minDistance, float maxDistance, bool localOnly, string name = "One Shot")
    {
        var world = under.World;
        if (world == null || under.IsDestroyed)
            return null;
        if (under.ActiveUserRoot is { } root && !ReferenceEquals(root, world.LocalUser?.Root))
            under = world.RootSlot;
        if (!localOnly && !world.IsLocalAllocationReady)
            localOnly = true;

        var slot = localOnly ? under.AddLocalSlot(name) : under.AddSlot(name);
        slot.Persistent.Value = false;
        slot.GlobalPosition = globalPoint;
        var player = slot.AttachComponent<AudioClipPlayer>();
        player.Clip.Target = clip;
        player.Speed.Value = speed;
        player.Playback.Speed = speed;
        var output = slot.AttachComponent<AudioOutput>();
        output.Source.Target = player;
        output.Volume.Value = volume;
        output.AudioTypeGroup.Value = AudioTypeGroup.SoundEffect;
        output.MinDistance.Value = minDistance;
        output.MaxDistance.Value = maxDistance;
        output.RolloffMode.Value = AudioRolloffCurve.LogarithmicFadeOff;
        output.DistanceSpace.Value = AudioDistanceSpace.Global;
        output.DopplerLevel.Value = 0f;
        slot.AttachComponent<OneShotSound>();
        player.Play();
        return slot;
    }
}
