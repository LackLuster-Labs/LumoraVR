// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Core.Components.UI;

// only faces still waiting on a picture get stepped, nothing runs while there are none - xlinka
[ComponentCategory("Hidden")]
[UserspaceOnly]
public sealed class QuickFaces : Component
{
    internal const int RowSize = 256;
    internal const int PageSize = 512;
    // friend pictures fetched up front so the first page opens with them loaded
    private const int FetchedAhead = 48;

    private PeoplePictureCache? _cache;
    private readonly List<IQuickWaiting> _waiting = new();
    private readonly HashSet<string> _ahead = new();

    internal PeoplePictureCache Cache
    {
        get
        {
            if (_cache == null)
            {
                var host = Slot.AddSlot("Pictures");
                host.ActiveSelf.Value = false;
                _cache = new PeoplePictureCache(host);
            }
            return _cache;
        }
    }

    internal static QuickFaces Of(Dashboard dash)
    {
        var held = dash.Slot.FindChild("QuickFaces", recursive: false)?.GetComponent<QuickFaces>();
        return held ?? dash.Slot.AddSlot("QuickFaces").AttachComponent<QuickFaces>();
    }

    internal static int SizeFor(float units, bool moving)
        => moving ? PeoplePictureCache.MovingMaxSize : units > 72f ? PageSize : RowSize;

    internal void Wait(IQuickWaiting picture)
    {
        if (!_waiting.Contains(picture))
            _waiting.Add(picture);
    }

    internal void Forget(IQuickWaiting picture) => _waiting.Remove(picture);

    // online friends first, every social page starts with them
    internal void FetchAhead(Lumora.Core.Social.ISocialService social)
    {
        for (int pass = 0; pass < 2; pass++)
        {
            foreach (var friend in social.Friends)
            {
                if (_ahead.Count >= FetchedAhead)
                    return;
                if (PeopleFormat.IsOnline(friend.Presence?.Mode) != (pass == 0) || friend.AvatarHash == null || !_ahead.Add(friend.AvatarHash))
                    continue;
                int size = SizeFor(52f, friend.AnimatedPictures);
                // returned straight away, it still loads and then waits among the idle ones
                if (Cache.Take(friend.AvatarHash, size) != null)
                    Cache.Return(friend.AvatarHash, size);
            }
        }
    }

    public override void OnCommonUpdate()
    {
        base.OnCommonUpdate();
        if (_waiting.Count == 0 || World == null)
            return;
        float delta = World.Time.WallDelta;
        for (int i = _waiting.Count - 1; i >= 0; i--)
        {
            if (_waiting[i].Step(delta))
                _waiting.RemoveAt(i);
        }
    }

    public override void OnDestroy()
    {
        _waiting.Clear();
        _cache?.Clear();
        _cache = null;
        base.OnDestroy();
    }
}
