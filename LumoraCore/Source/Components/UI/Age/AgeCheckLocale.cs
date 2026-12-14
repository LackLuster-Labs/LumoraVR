// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core.Components.UI;

public static class AgeCheckLocale
{
    public static readonly LocaleText Verify = LocaleText.Keyed("Age.Verify", "Verify age");
    public static readonly LocaleText Verified = LocaleText.Keyed("Age.Verified", "Age verified");

    public static readonly LocaleText Title = LocaleText.Keyed("Age.Title", "Verify your age");
    public static readonly LocaleText Body = LocaleText.Keyed("Age.Body",
        "k-ID checks your age in your browser. LumoraVR keeps only a yes or no, never your birth date, your age or any pictures.");
    public static readonly LocaleText HintScreen = LocaleText.Keyed("Age.Hint.Screen",
        "A face scan needs a camera. No webcam? Scan the code with your phone instead.");
    public static readonly LocaleText HintHeadset = LocaleText.Keyed("Age.Hint.Headset",
        "Scan the code with your phone and do the check there, or open it on this PC.");
    public static readonly LocaleText Scan = LocaleText.Keyed("Age.Scan", "Scan with your phone");

    public static readonly LocaleText Start = LocaleText.Keyed("Age.Start", "Start");
    public static readonly LocaleText Starting = LocaleText.Keyed("Age.Starting", "Starting...");
    public static readonly LocaleText TryAgain = LocaleText.Keyed("Age.TryAgain", "Try again");
    public static readonly LocaleText OpenBrowser = LocaleText.Keyed("Age.OpenBrowser", "Open in browser");
    public static readonly LocaleText OpenHere = LocaleText.Keyed("Age.OpenHere", "Open on this PC");
    public static readonly LocaleText Done = LocaleText.Keyed("Age.Done", "Done");
    public static readonly LocaleText Close = LocaleText.Keyed("Age.Close", "Close");
    public static readonly LocaleText OpenReason = LocaleText.Keyed("Age.OpenReason", "The age check page from k-ID, opened from LumoraVR.");

    public static readonly LocaleText Ready = LocaleText.Keyed("Age.Ready", "Press Start when you're ready.");
    public static readonly LocaleText WaitingScreen = LocaleText.Keyed("Age.Waiting.Screen",
        "Waiting for you to finish in your browser. This updates by itself.");
    public static readonly LocaleText WaitingHeadset = LocaleText.Keyed("Age.Waiting.Headset",
        "Waiting for you to finish on your phone. This updates by itself.");
    public static readonly LocaleText Opened = LocaleText.Keyed("Age.Opened",
        "Opened in your browser. Finish the check there, this updates by itself.");
    public static readonly LocaleText Passed = LocaleText.Keyed("Age.Passed",
        "Done. Your account is marked 18+ and worlds and groups for adults are open to you.");

    public static readonly LocaleText FailedCriteria = LocaleText.Keyed("Age.Failed.Criteria", "The check couldn't confirm that you're 18 or over.");
    public static readonly LocaleText FailedAttempts = LocaleText.Keyed("Age.Failed.Attempts", "The check couldn't finish after several tries.");
    public static readonly LocaleText FailedFraud = LocaleText.Keyed("Age.Failed.Fraud", "The check found a problem with this attempt.");
    public static readonly LocaleText FailedOther = LocaleText.Keyed("Age.Failed.Other", "The check didn't pass.");
    public static readonly LocaleText Revoked = LocaleText.Keyed("Age.Revoked",
        "The checking service withdrew its result, so your account isn't marked 18+ any more.");

    public static readonly LocaleText RetryNow = LocaleText.Keyed("Age.Retry.Now", "You can try again now.");
    public static LocaleText RetryAt(string when) => LocaleText.Keyed("Age.Retry.At", "You can try again after {0}.", when);
    public static readonly LocaleText RetryStaff = LocaleText.Keyed("Age.Retry.Staff", "Contact support to try again.");

    public static readonly LocaleText RefusedEmail = LocaleText.Keyed("Age.Refused.Email", "Verify your email address first, then start the age check.");
    public static readonly LocaleText RefusedPlace = LocaleText.Keyed("Age.Refused.Place",
        "We couldn't tell which country you're connecting from, and the check needs it. Try again later.");
    public static readonly LocaleText RefusedOff = LocaleText.Keyed("Age.Refused.Off", "Age checks aren't available right now.");
    public static readonly LocaleText RefusedService = LocaleText.Keyed("Age.Refused.Service", "The age check service didn't answer. Try again in a minute.");
    public static LocaleText RefusedLimit(string when) => LocaleText.Keyed("Age.Refused.Limit", "That's three checks today. You can try again after {0}.", when);
}
