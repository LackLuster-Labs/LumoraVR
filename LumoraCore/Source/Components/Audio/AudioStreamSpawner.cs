// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Audio;
using Lumora.Core.Math;
using Lumora.Core.Networking.Streams;

namespace Lumora.Core.Components.Audio;

public static class AudioStreamSpawner
{
    // must differ from the voice streams name, peers find streams by name
    public const string StreamName = "AudioStream";

    public static AudioStreamController? SpawnForLocalUser(World world, int bitrate, AudioInput? input)
    {
        if (world?.RootSlot == null)
            return null;

        var localUser = world.LocalUser;
        if (localUser == null)
            return null;

        DestroyExisting(world, localUser);

        // a group of its own not the bodys, audio is never thinned, poses are
        var stream = localUser.GetStreamOrAdd<OpusStream>(StreamName, s => s.Group = StreamName);
        if (stream == null)
            return null;

        // stereo, it's device audio not a voice
        stream.Channels.Value = 2;
        stream.Content.Value = Lumora.Audio.OpusContent.Music;
        stream.BitRate.Value = SettingsCatalog.DefaultStreamBitrateKbps.ClampInt(bitrate) * 1000;

        float3 position;
        floatQ rotation;
        var userRoot = localUser.Root;
        if (userRoot?.HeadSlot != null)
        {
            // -Z (Backward) is the view direction in our head convention, +Z is behind the user
            position = userRoot.HeadPosition + userRoot.HeadRotation * (float3.Backward * 1.0f);
            rotation = userRoot.HeadRotation;
        }
        else
        {
            position = new float3(0f, 1f, 1f);
            rotation = floatQ.Identity;
        }

        using var own = world.EnterSpawnAllocation();
        var slot = world.RootSlot.AddSlot("Audio Stream");
        slot.GlobalPosition = position;
        slot.GlobalRotation = rotation;
        slot.Persistent.Value = false;
        slot.AttachComponent<Lumora.Core.Components.Utility.DestroyWhenUserLeaves>().TargetUser.Target = localUser;

        // the kind and never the device, a devices name is this machines hardware and none of the rooms business -xlinka
        var root = slot.GetOrAttachComponent<ObjectRoot>();
        root.ObjectName.Value = input != null
            ? $"{localUser.UserName.Value} - {AudioInputTypes.Describe(input.InputType)}"
            : $"{localUser.UserName.Value} Audio Stream";

        var grab = slot.GetOrAttachComponent<Lumora.Core.Components.Grabbable>();
        grab.AllowGrab.Value = true;
        grab.Scalable.Value = true;

        var source = slot.AttachComponent<UserAudioStream>();
        source.Stream.Target = stream;
        // raw, the gate and normalizer are tuned for speech
        source.UseFilteredData.Value = false;
        // not a voice, so mic mute and host silencing don't apply
        source.IsVoiceCapture.Value = false;
        source.PreferredInput = input;

        var controller = slot.AttachComponent<AudioStreamController>();
        controller.Stream.Target = stream;
        controller.Source.Target = source;
        controller.DeviceKind.Value = input?.InputType ?? AudioInputType.Unknown;
        controller.Configure();
        return controller;
    }

    private static void DestroyExisting(World world, User localUser)
    {
        var found = new List<AudioStreamController>();
        world.RootSlot.GetComponentsInChildren(found);
        for (int i = 0; i < found.Count; i++)
        {
            var controller = found[i];
            if (controller == null || controller.IsDestroyed)
                continue;
            var owner = controller.Owner;
            if (owner != null && ReferenceEquals(owner, localUser))
                controller.Slot?.Destroy();
        }
    }
}
