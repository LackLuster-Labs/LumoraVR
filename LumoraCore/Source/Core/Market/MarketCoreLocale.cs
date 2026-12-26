// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Net;
using Lumora.Core.Localization;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core;

// what publishing and trials report back, the screens show these as they come
public static class MarketCoreLocale
{
    public static readonly LocaleText NothingThere = "Market.Core.NothingThere".AsLocale("There's nothing there to publish.");
    public static readonly LocaleText SignIn = "Market.Core.SignIn".AsLocale("Sign in to use the Market.");
    public static readonly LocaleText Verify = "Market.Core.Verify".AsLocale("Verify your email to publish to the Market.");
    public static readonly LocaleText Rights = "Market.Core.Rights".AsLocale("Tick that you made it or have the right to share it.");
    public static readonly LocaleText Kind = "Market.Core.Kind".AsLocale("Pick what kind of item it is.");
    public static readonly LocaleText StillChecking = "Market.Core.StillChecking".AsLocale("Its protection is still being checked. Try again in a moment.");
    public static readonly LocaleText NoStore = "Market.Core.NoStore".AsLocale("Make your store first.");
    public static readonly LocaleText NotYours = "Market.Core.NotYours".AsLocale("Only something that is all your own can go on the Market.");
    public static readonly LocaleText PaidOff = "Market.Core.PaidOff".AsLocale("Paid items open later.");
    public static readonly LocaleText TooMany = "Market.Core.TooMany".AsLocale("That's a lot at once. Try again in a while.");
    public static readonly LocaleText Gone = "Market.Core.Gone".AsLocale("This listing is gone.");
    public static readonly LocaleText Unreachable = "Market.Core.Unreachable".AsLocale("The Market can't be reached right now.");
    public static LocaleText Failed(string why) => "Market.Core.Failed".AsLocale("The Market said no: {0}", why);

    public static readonly LocaleText Checking = "Market.Core.Publish.Checking".AsLocale("Checking it's all yours...");
    public static readonly LocaleText Sealing = "Market.Core.Publish.Sealing".AsLocale("Locking it to the listing...");
    public static readonly LocaleText NotSealed = "Market.Core.Publish.NotSealed".AsLocale("The lock for the listing couldn't be made. Try again later.");
    public static readonly LocaleText Turning = "Market.Core.Publish.Turning".AsLocale("Taking the turntable pictures...");
    public static readonly LocaleText Saving = "Market.Core.Publish.Saving".AsLocale("Saving the Market copy...");
    public static readonly LocaleText Uploading = "Market.Core.Publish.Uploading".AsLocale("Uploading...");
    public static readonly LocaleText UploadFailed = "Market.Core.Publish.UploadFailed".AsLocale("The upload didn't go through.");
    public static readonly LocaleText Listing = "Market.Core.Publish.Listing".AsLocale("Putting it on the Market...");
    public static LocaleText Published(string name) => "Market.Core.Publish.Done".AsLocale("\"{0}\" is on the Market.", name);
    public static LocaleText Updated(string name) => "Market.Core.Publish.Updated".AsLocale("\"{0}\" has a new version on the Market.", name);

    public static readonly LocaleText TrialUsed = "Market.Core.Trial.Used".AsLocale("You've had your trial of this one.");
    public static readonly LocaleText NoTrial = "Market.Core.Trial.None".AsLocale("This one has no trial.");
    public static readonly LocaleText Owned = "Market.Core.Trial.Owned".AsLocale("You have this one already.");
    public static LocaleText TrialEnded(string name) => "Market.Core.Trial.Ended".AsLocale("Your trial of \"{0}\" has ended.", name);

    // a refusal from the market service in words
    public static LocaleText Refusal(ApiResponse answer)
    {
        if (answer.Status == HttpStatusCode.Unauthorized)
            return SignIn;
        switch (answer.Error)
        {
            case MarketErrors.NotVerified:
                return Verify;
            case MarketErrors.NoStore:
                return NoStore;
            case MarketErrors.PaidOff:
                return PaidOff;
            case MarketErrors.NotYours:
            case MarketErrors.BadItem:
                return NotYours;
            case MarketErrors.RightsNeeded:
                return Rights;
            case MarketErrors.TrialUsed:
                return TrialUsed;
            case MarketErrors.Owned:
                return Owned;
            case MarketErrors.TooMany:
                return TooMany;
            case MarketErrors.Removed:
            case MarketErrors.NotFound:
                return Gone;
        }
        if (answer.Status == HttpStatusCode.Gone)
            return Gone;
        if (answer.Status is HttpStatusCode.ServiceUnavailable or HttpStatusCode.RequestTimeout or HttpStatusCode.BadGateway
            or HttpStatusCode.GatewayTimeout || (int)answer.Status >= 500)
            return Unreachable;
        return Failed(answer.Message ?? answer.Error ?? ((int)answer.Status).ToString());
    }
}
