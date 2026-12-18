// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Core.Audio;

// speakers own machine. mute sends nothing, a whisper waits till the host has the mode cos the mode goes reliable and the
// voice doesnt so a few packets would beat it and go out at normal range. nobody near means nothing sent -xlinka
internal static class VoiceSendGate
{
    [System.ThreadStatic]
    private static List<User>? _users;

    public static bool Holds(User owner)
    {
        var mode = owner.voiceMode.Value;
        if (mode == VoiceMode.Mute)
            return true;
        if (mode != VoiceMode.Whisper)
            return false;
        if (!owner.voiceMode.IsConfirmed)
            return true;
        return !AnyoneNear(owner);
    }

    private static bool AnyoneNear(User owner)
    {
        var world = owner.World;
        var root = owner.Root;
        if (world == null || root == null || root.IsDestroyed)
            return false;
        var from = root.VoicePresence.Point(root);
        var users = _users ??= new List<User>();
        users.Clear();
        world.GetAllUsers(users);
        try
        {
            foreach (var user in users)
            {
                if (user == null || ReferenceEquals(user, owner) || user.IsDestroyed)
                    continue;
                var other = user.Root;
                if (other == null || other.IsDestroyed)
                    continue;
                if (WhisperReach.Distance(from, other.VoicePresence.Point(other)) <= WhisperReach.Radius + WhisperReach.SendMargin)
                    return true;
            }
            return false;
        }
        finally
        {
            users.Clear();
        }
    }
}
