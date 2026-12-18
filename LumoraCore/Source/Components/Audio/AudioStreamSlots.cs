// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Audio;
using Lumora.Core.Components.Variables;
using Lumora.Core.Math;
using Lumora.Core.Networking.Streams;

namespace Lumora.Core.Components.Audio;

public static class AudioStreamSlots
{
    // must differ from the voice streams name, peers find streams by name
    public const string StreamName = "AudioStream";

    // builders' graphs look these up by name, so a rename breaks their worlds
    public const string Tag = "AudioStream";
    public const string Scope = "AudioStream";
    public const string Playing = Scope + "/Playing";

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
        var slot = world.RootSlot.AddSlot("Live Audio");
        slot.GlobalPosition = position;
        slot.GlobalRotation = rotation;
        slot.Persistent.Value = false;
        slot.AttachComponent<Lumora.Core.Components.Utility.DestroyWhenUserLeaves>().TargetUser.Target = localUser;

        // the kind and never the device, a devices name is this machines hardware and none of the rooms business -xlinka
        var root = slot.GetOrAttachComponent<ObjectRoot>();
        root.ObjectName.Value = input != null
            ? $"{localUser.UserName.Value} - {AudioInputTypes.Describe(input.InputType)}"
            : $"{localUser.UserName.Value} Live Audio";

        var grab = slot.GetOrAttachComponent<Lumora.Core.Components.Grabbable>();
        grab.AllowGrab.Value = true;
        grab.Scalable.Value = true;

        var source = slot.AttachComponent<UserAudioStream>();
        source.Stream.Target = stream;
        // raw, the gate and normalizer are tuned for speech
        source.Filtered.Value = false;
        // not a voice, so mic mute and host silencing don't apply
        source.IsVoiceCapture.Value = false;
        source.PreferredInput = input;

        var controller = slot.AttachComponent<AudioStreamController>();
        controller.Stream.Target = stream;
        controller.Source.Target = source;
        controller.DeviceKind.Value = input?.InputType ?? AudioInputType.Unknown;
        controller.Configure();

        slot.Tag.Value = Tag;
        AddVariables(slot, localUser, controller);
        return controller;
    }

    private static void AddVariables(Slot slot, User owner, AudioStreamController controller)
    {
        slot.AttachComponent<VariableScope>().ScopeName.Value = Scope;
        slot.CreateReferenceVariable(Scope + "/Owner", owner);
        slot.CreateReferenceVariable(Scope + "/Stream", controller.Stream.Target);
        // plain components, the type speakers, analysers and graph nodes take. a variable only reads back as its own type
        slot.CreateReferenceVariable<Component>(Scope + "/Source", controller.Source.Target);
        slot.CreateReferenceVariable<Component>(Scope + "/Output", controller.AudioOutput.Target);
        // a copy, so a graph can't put a paused streamer back on air by writing it. the controller keeps it right
        slot.CreateVariable(Playing, controller.IsLive);
        Expose(slot, "Volume", controller.AudioOutput.Target.Volume);
        Expose(slot, "Title", controller.NowPlayingTitle);
        Expose(slot, "Artist", controller.NowPlayingArtist);
        Expose<Uri>(slot, "Cover", controller.NowPlayingArt);
    }

    private static void Expose<T>(Slot slot, string name, IField<T> field)
    {
        var variable = slot.AttachComponent<FieldVariable<T>>();
        variable.TargetField.Target = field;
        variable.VariableName.Value = Scope + "/" + name;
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
