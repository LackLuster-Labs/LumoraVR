// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Lumora.Core.Social;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

// pictures come with the member list when the service sends them, friends and this account are already known. the rest
// cost one profile read each, so a few at a time and only for rows on show - xlinka
internal sealed class GroupFaces
{
    private const int AtOnce = 3;
    private static readonly TimeSpan Keep = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan RetryAfter = TimeSpan.FromMinutes(1);

    internal readonly record struct Look(string? Hash, bool Animated);

    private readonly Dictionary<string, (Look Look, DateTime Until)> _known = new(StringComparer.Ordinal);
    private readonly HashSet<string> _asked = new(StringComparer.Ordinal);
    private readonly Queue<string> _waiting = new();
    private readonly List<(string UserId, Task<ApiResponse<ProfileInfo>> Call)> _calls = new();

    // animated null = the service sent no picture fields with the list
    public Look Of(string userId, string? hash, bool? animated)
    {
        if (animated.HasValue || !string.IsNullOrEmpty(hash))
            return new Look(hash, animated == true);
        var social = Engine.Current?.Social;
        if (social == null || string.IsNullOrEmpty(userId))
            return default;
        if (social.SelfId == userId)
            return new Look(social.OwnAvatarHash, social.OwnAnimatedPictures);
        if (social.FindFriend(userId) is { } friend)
            return new Look(friend.AvatarHash, friend.AnimatedPictures);

        bool have = _known.TryGetValue(userId, out var known);
        if ((!have || known.Until < DateTime.UtcNow) && _asked.Add(userId))
            _waiting.Enqueue(userId);
        return have ? known.Look : default;
    }

    // the picture moved, the next Of asks again
    public void Forget(string userId) => _known.Remove(userId);

    // called every frame while the page shows, true = a picture arrived and the rows need a refresh
    public bool Tick()
    {
        bool landed = false;
        for (int i = _calls.Count - 1; i >= 0; i--)
        {
            var (userId, call) = _calls[i];
            if (!call.IsCompleted)
                continue;
            _calls.RemoveAt(i);
            _asked.Remove(userId);
            var profile = call.IsCompletedSuccessfully && call.Result.Success ? call.Result.Data : null;
            if (profile == null)
            {
                _known[userId] = (_known.TryGetValue(userId, out var old) ? old.Look : default, DateTime.UtcNow + RetryAfter);
                continue;
            }
            var look = new Look(profile.AvatarHash, profile.AnimatedPictures);
            landed |= !_known.TryGetValue(userId, out var before) || before.Look != look;
            _known[userId] = (look, DateTime.UtcNow + Keep);
        }

        var social = Engine.Current?.Social;
        while (social != null && _calls.Count < AtOnce && _waiting.Count > 0)
        {
            string next = _waiting.Dequeue();
            _calls.Add((next, social.GetProfileAsync(next)));
        }
        return landed;
    }

    public void Clear()
    {
        _known.Clear();
        _asked.Clear();
        _waiting.Clear();
        _calls.Clear();
    }
}
