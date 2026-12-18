// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

// the page's copy of the profile while it is being changed. a save sends only what moved from what the service holds,
// an untouched field must never overwrite an edit made from another machine -xlinka
internal sealed class ProfileDraft
{
    public static readonly string[] Modes = { StatusModes.Online, StatusModes.Away, StatusModes.Busy, StatusModes.Invisible };
    public static readonly string[] Privacies = { LocationPrivacyModes.Friends, LocationPrivacyModes.Nobody };

    public string Bio = string.Empty;
    public string StatusText = string.Empty;
    public string Mode = StatusModes.Online;
    public string SeedMode = StatusModes.Online;
    public readonly List<string> Languages = new();
    public string Zone = string.Empty;
    public string Pronouns = string.Empty;
    public string? Avatar;
    public string? Banner;
    public bool AvatarPicked;
    public bool BannerPicked;
    public string? Privacy;
    public string? NameLook;
    // NameplateEffects id, "" for none
    public string Effect = string.Empty;
    // null = the account never picked, the service shows its first earned ones
    public List<string>? Shown;

    public void From(ProfileInfo profile, string? ownMode)
    {
        Bio = profile.Bio ?? string.Empty;
        StatusText = profile.StatusText ?? string.Empty;
        Mode = ownMode ?? (Array.IndexOf(Modes, profile.StatusMode) >= 0 ? profile.StatusMode : StatusModes.Online);
        SeedMode = Mode;
        Languages.Clear();
        Languages.AddRange(profile.Languages);
        Zone = profile.TimeZone ?? string.Empty;
        Pronouns = profile.Pronouns ?? string.Empty;
        Avatar = profile.AvatarHash;
        Banner = profile.BannerHash;
        AvatarPicked = false;
        BannerPicked = false;
        Privacy = profile.LocationPrivacy;
        NameLook = profile.NameLook;
        Effect = profile.NameplateEffect ?? string.Empty;
        Shown = profile.EarnedBadges == null ? null : ShownOf(profile);
    }

    // what shows now, in the order it shows
    public static List<string> ShownOf(ProfileInfo profile)
    {
        var shown = new List<string>();
        foreach (var badge in profile.ShownBadges)
        {
            if (!badge.IsLumora)
                shown.Add(badge.Key);
        }
        return shown;
    }

    // null when nothing moved. pronouns come in already normalised
    public ProfileUpdate? ToUpdate(ProfileInfo saved, string pronouns)
    {
        string statusText = StatusText.Trim();
        var update = new ProfileUpdate
        {
            Bio = Bio != saved.Bio ? Bio : null,
            StatusText = statusText != saved.StatusText ? statusText : null,
            StatusMode = Mode != SeedMode ? Mode : null,
            Languages = Same(Languages, saved.Languages) ? null : new List<string>(Languages),
            TimeZone = Zone != saved.TimeZone ? Zone : null,
            Pronouns = pronouns != (saved.Pronouns ?? string.Empty) ? pronouns : null,
            AvatarHash = (Avatar ?? string.Empty) != (saved.AvatarHash ?? string.Empty) ? Avatar ?? string.Empty : null,
            BannerHash = (Banner ?? string.Empty) != (saved.BannerHash ?? string.Empty) ? Banner ?? string.Empty : null,
            LocationPrivacy = Privacy != saved.LocationPrivacy ? Privacy : null,
            NameLook = NameLook != null && NameLook != saved.NameLook ? NameLook : null,
            ShownBadges = Shown != null && saved.EarnedBadges != null && !Same(Shown, ShownOf(saved)) ? new List<string>(Shown) : null,
            NameplateEffect = saved.Effects != null && Effect != (saved.NameplateEffect ?? string.Empty) ? Effect : null,
        };
        bool any = update.Bio != null || update.StatusText != null || update.StatusMode != null || update.Languages != null
            || update.TimeZone != null || update.Pronouns != null || update.AvatarHash != null || update.BannerHash != null
            || update.LocationPrivacy != null || update.NameLook != null || update.ShownBadges != null || update.NameplateEffect != null;
        return any ? update : null;
    }

    public bool Moved(ProfileInfo saved)
    {
        string pronouns = Lumora.Core.Social.ProfilePronouns.Normalize(Pronouns) ?? Pronouns;
        return ToUpdate(saved, pronouns) != null;
    }

    private static bool Same(List<string> a, List<string> b)
    {
        if (a.Count != b.Count)
            return false;
        for (int i = 0; i < a.Count; i++)
        {
            if (!string.Equals(a[i], b[i], StringComparison.Ordinal))
                return false;
        }
        return true;
    }
}
