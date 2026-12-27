// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components.UI.Worlds;
using Lumora.Core.Math;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

// where one of your own listings stands with staff. only the owner ever gets a review, so a shopper's card is always Live
internal static class MarketReviewLook
{
    public enum Stage
    {
        Live,
        Waiting,
        Changes,
        Rejected,
        ChangesRejected,
        Withdrawn,
    }

    public static Stage Of(MarketDetail listing) => listing.Review switch
    {
        { State: MarketReviewStates.Pending, Live: var live } => live ? Stage.Changes : Stage.Waiting,
        { State: MarketReviewStates.Rejected, Live: var live } => live ? Stage.ChangesRejected : Stage.Rejected,
        { State: MarketReviewStates.Withdrawn, Live: false } => Stage.Withdrawn,
        _ => Stage.Live,
    };

    public static bool Pending(MarketDetail listing) => listing.Review?.State == MarketReviewStates.Pending;

    public static (string Word, color Ink) Chip(Stage stage) => stage switch
    {
        Stage.Waiting => (MarketLocale.ReviewWaiting.Resolve(), DashTheme.Accent),
        Stage.Changes => (MarketLocale.ReviewChanges.Resolve(), DashTheme.Accent),
        Stage.Rejected => (MarketLocale.ReviewRejected.Resolve(), DashTheme.Negative),
        Stage.Withdrawn => (MarketLocale.ReviewWithdrawn.Resolve(), DashTheme.TextDim),
        _ => (MarketLocale.ReviewLive.Resolve(), DashTheme.Positive),
    };

    // the line under a row's facts, empty for one that is simply live
    public static string Line(MarketDetail listing)
    {
        var review = listing.Review;
        string ago = review == null ? string.Empty : WorldAgo.Since(review.SubmittedAt);
        return Of(listing) switch
        {
            Stage.Waiting => MarketLocale.ReviewWaitingLine(ago).Resolve(),
            Stage.Changes => MarketLocale.ReviewChangesLine(ago).Resolve(),
            Stage.Withdrawn => MarketLocale.ReviewWithdrawnLine(ago).Resolve(),
            Stage.Rejected => Why(review),
            Stage.ChangesRejected => MarketLocale.ReviewChangesWhy(Why(review)).Resolve(),
            _ => string.Empty,
        };
    }

    public static color LineInk(Stage stage) => stage is Stage.Rejected or Stage.ChangesRejected ? DashTheme.Negative : DashTheme.TextDim;

    // the reason staff picked and the note that came with it, an "other" says nothing past the note
    public static string Why(MarketReview? review)
    {
        string note = review?.Note?.Trim() ?? string.Empty;
        string reason = review?.Reason switch
        {
            MarketReviewReasons.Rules => MarketLocale.ReasonRules.Resolve(),
            MarketReviewReasons.Stolen => MarketLocale.ReasonStolen.Resolve(),
            MarketReviewReasons.MatureUnmarked => MarketLocale.ReasonMature.Resolve(),
            MarketReviewReasons.Broken => MarketLocale.ReasonBroken.Resolve(),
            MarketReviewReasons.Misleading => MarketLocale.ReasonMisleading.Resolve(),
            _ => note.Length > 0 ? string.Empty : MarketLocale.ReasonOther.Resolve(),
        };
        if (note.Length == 0)
            return reason;
        string said = MarketLocale.ReviewNote(note).Resolve();
        return reason.Length == 0 ? said : reason + " " + said;
    }
}
