// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core.Components.UI;

internal static class ProfileLocale
{
    public static readonly LocaleText SectionPictures = "Profile.Section.Pictures".AsLocale("Picture & banner");
    public static readonly LocaleText SectionName = "Profile.Section.Name".AsLocale("Name & nameplate");
    public static readonly LocaleText SectionPrivacy = "Profile.Section.Privacy".AsLocale("Privacy");
    public static readonly LocaleText SectionSupport = "Profile.Section.Support".AsLocale("Support Lumora");

    public static readonly LocaleText SubPictures = "Profile.Sub.Pictures".AsLocale("Beside your name in lists, chats and on your profile");
    public static readonly LocaleText SubName = "Profile.Sub.Name".AsLocale("What shows above your head and next to your name everywhere");
    public static readonly LocaleText SubAbout = "Profile.Sub.About".AsLocale("Your status, a few words and how to call you");
    public static readonly LocaleText SubBadges = "Profile.Sub.Badges".AsLocale("Badges from Lumora always show. Pick up to three of your own to go with them");
    public static readonly LocaleText SubPrivacy = "Profile.Sub.Privacy".AsLocale("Who can see where you are");
    public static readonly LocaleText SubSupport = "Profile.Sub.Support".AsLocale("What your supporter tier gives your profile");

    public static readonly LocaleText AnimatedHint = "Profile.Picture.Animated".AsLocale("Animated pictures play with any supporter tier");

    public static readonly LocaleText NameColour = "Profile.NameColour".AsLocale("Name colour");
    public static readonly LocaleText White = "Profile.Look.White".AsLocale("White");
    public static readonly LocaleText LookFree = "Profile.Look.Free".AsLocale("Free");
    public static readonly LocaleText LookTier = "Profile.Look.Tier".AsLocale("Unlocked");
    public static readonly LocaleText LookOwned = "Profile.Look.Owned".AsLocale("Yours");
    public static readonly LocaleText LookLocked = "Profile.Look.Locked".AsLocale("Locked");
    public static readonly LocaleText LookNote = "Profile.Look.Note".AsLocale(
        "Your tier unlocks every colour at or below it, swap any time. Colours you own stay yours, tier or not.");
    public static LocaleText LookNeeds(string tier) => "Profile.Look.Needs".AsLocale("That colour comes with the {0} tier.", tier);
    public static readonly LocaleText LookRefused = "Profile.Look.Refused".AsLocale("That colour isn't unlocked on this account.");
    public static readonly LocaleText NoColours = "Profile.Look.None".AsLocale("Colours could not be loaded. Try again in a moment.");

    public static readonly LocaleText Effect = "Profile.Effect".AsLocale("Effect");
    public static readonly LocaleText EffectNone = "Profile.Effect.None".AsLocale("None");
    public static readonly LocaleText EffectSnowfall = "Profile.Effect.Snowfall".AsLocale("Snowfall");
    public static readonly LocaleText EffectNote = "Profile.Effect.Note".AsLocale("Effects you own stay yours. More come later.");
    public static readonly LocaleText EffectDecember = "Profile.Effect.December".AsLocale("Everyone who signs in during December 2026 keeps Snowfall.");
    public static readonly LocaleText EffectRefused = "Profile.Effect.Refused".AsLocale("That effect isn't yours yet.");

    public static readonly LocaleText BadgesLumora = "Profile.Badges.Lumora".AsLocale("From Lumora");
    public static readonly LocaleText BadgesAlways = "Profile.Badges.Always".AsLocale("Always shown");
    public static readonly LocaleText BadgesLumoraLine = "Profile.Badges.LumoraLine".AsLocale("Shows while you hold the role, nobody can pick or hide it");
    public static readonly LocaleText BadgesYours = "Profile.Badges.Yours".AsLocale("Yours to pick, up to three");
    public static LocaleText BadgesCount(int picked, int most) => "Profile.Badges.Count".AsLocale("{0} of {1}", picked, most);
    public static readonly LocaleText BadgesNone = "Profile.Badges.None".AsLocale("Badges you earn land here. A supporter tier comes with one.");
    public static readonly LocaleText BadgesFull = "Profile.Badges.Full".AsLocale("Three are on, switch one off to pick another.");
    public static readonly LocaleText BadgeRefused = "Profile.Badges.Refused".AsLocale("That badge can't be shown on this account.");
    public static readonly LocaleText BadgeSupporter = "Profile.Badge.Supporter".AsLocale("Supporter");
    public static LocaleText BadgeSince(string when) => "Profile.Badge.Since".AsLocale("Supporter since {0}", when);

    public static readonly LocaleText SupportTier = "Profile.Support.Tier".AsLocale("Your tier");
    public static readonly LocaleText SupportNone = "Profile.Support.None".AsLocale("No supporter tier on this account");
    public static readonly LocaleText SupportGives = "Profile.Support.Gives".AsLocale("On your profile");
    public static LocaleText SupportColours(string tier) => "Profile.Support.Colours".AsLocale("Name colours up to and including {0}", tier);
    public static readonly LocaleText SupportColoursNone = "Profile.Support.ColoursNone".AsLocale("White, and any colour you own");
    public static readonly LocaleText SupportPictures = "Profile.Support.Pictures".AsLocale("Animated pictures and banners play");
    public static readonly LocaleText SupportPicturesNone = "Profile.Support.PicturesNone".AsLocale("Pictures and banners show still");
    public static LocaleText SupportBadge(string tier) => "Profile.Support.Badge".AsLocale("The {0} badge to pick", tier);
    public static LocaleText SupportOwned(int count) => "Profile.Support.Owned".AsLocale("Colours you own: {0}", count);

    public static readonly LocaleText PreviewCard = "Profile.Preview.Card".AsLocale("How others see you");
    public static readonly LocaleText PreviewHead = "Profile.Preview.Head".AsLocale("Above your head");

    public static readonly LocaleText Unsaved = "Profile.Unsaved".AsLocale("Unsaved changes");
    public static readonly LocaleText Saving = "Profile.Saving".AsLocale("Saving…");
    public static readonly LocaleText Saved = "Profile.Saved".AsLocale("Saved. People with you see it in a moment.");
    public static readonly LocaleText SignedOut = "Profile.SignedOut".AsLocale("Sign in to edit your profile.");
}
