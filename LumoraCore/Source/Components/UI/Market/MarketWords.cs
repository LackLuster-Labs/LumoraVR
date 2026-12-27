// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Localization;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI.Market;

// words the publishing side shares: what a kind is called, and what a refusal from the service means
internal static class MarketWords
{
    public static readonly LocaleText KindAvatar = "Market.Publish.Kind.Avatar".AsLocale("Avatar");
    public static readonly LocaleText KindAccessory = "Market.Publish.Kind.Accessory".AsLocale("Accessory");
    public static readonly LocaleText KindObject = "Market.Publish.Kind.Object".AsLocale("Object");
    public static readonly LocaleText AnotherTag = "Market.Publish.Tags.Another".AsLocale("Another tag");
    public static readonly LocaleText TagHint = "Market.Publish.Tags.Hint".AsLocale("Enter puts it with the others, a press on a tag takes it off again");
    public static readonly LocaleText Free = "Market.Publish.Price.Free".AsLocale("Free");
    public static readonly LocaleText PublishToMarket = "Market.Publish.Row".AsLocale("Publish to Market");

    private static readonly LocaleText Unreachable = "Market.Publish.Problem.Unreachable".AsLocale("The Market can't be reached right now. Nothing changed. Try again in a moment.");
    private static readonly LocaleText NotVerified = "Market.Publish.Problem.NotVerified".AsLocale("This needs a verified email address.");
    private static readonly LocaleText NoStore = "Market.Publish.Problem.NoStore".AsLocale("Make your store first.");
    private static readonly LocaleText NotYours = "Market.Publish.Problem.NotYours".AsLocale("Part of it isn't yours, so it can't go on the Market.");
    private static readonly LocaleText BadItem = "Market.Publish.Problem.BadItem".AsLocale("That item can't be published. Save it again and try once more.");
    private static readonly LocaleText Rights = "Market.Publish.Problem.Rights".AsLocale("Tick the rights box to publish.");
    private static readonly LocaleText HandleTaken = "Market.Publish.Problem.HandleTaken".AsLocale("Another store has that handle already.");
    private static readonly LocaleText HandleBad = "Market.Publish.Problem.HandleBad".AsLocale("A handle is 3 to 24 small letters, digits, dashes or underscores.");
    private static readonly LocaleText Removed = "Market.Publish.Problem.Removed".AsLocale("That listing has been removed.");
    private static readonly LocaleText MatureLocked = "Market.Publish.Problem.MatureLocked".AsLocale("A tag on it marks it as mature, so Mature stays on.");
    private static readonly LocaleText PaidOff = "Market.Publish.Problem.PaidOff".AsLocale("Paid items aren't open yet.");
    private static readonly LocaleText NotPending = "Market.Publish.Problem.NotPending".AsLocale("Nothing of it waits for a moderator any more.");
    private static readonly LocaleText Failed = "Market.Publish.Problem.Failed".AsLocale("That didn't work. Nothing changed. Try again in a moment.");

    public static LocaleText Kind(string kind) => kind switch
    {
        MarketKinds.Avatar => KindAvatar,
        MarketKinds.Accessory => KindAccessory,
        MarketKinds.Object => KindObject,
        _ => MarketLook.One(kind),
    };

    public static string Problem(string? code, string? message) => code switch
    {
        MarketErrors.NotVerified or "email_not_verified" => NotVerified.Resolve(),
        MarketErrors.NoStore => NoStore.Resolve(),
        MarketErrors.NotYours => NotYours.Resolve(),
        MarketErrors.BadItem => BadItem.Resolve(),
        MarketErrors.RightsNeeded => Rights.Resolve(),
        MarketErrors.HandleTaken => HandleTaken.Resolve(),
        MarketErrors.HandleBad => HandleBad.Resolve(),
        MarketErrors.Removed => Removed.Resolve(),
        MarketErrors.MatureLocked => MatureLocked.Resolve(),
        MarketErrors.PaidOff => PaidOff.Resolve(),
        MarketErrors.NotPending => NotPending.Resolve(),
        "signed_out" => MarketCoreLocale.SignIn.Resolve(),
        null => Unreachable.Resolve(),
        _ => Failed.Resolve(),
    };

    // 3 days ago and the like, the world lists own words
    public static string Ago(DateTime when) => Worlds.WorldAgo.Since(when);
}
