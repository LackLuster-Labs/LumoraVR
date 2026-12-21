// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Localization;
using Lumora.Core.Management;
using Lumora.Core.Networking.Session;
using Lumora.Core.Security.Integrity;

namespace Lumora.Core.Components.UI.Worlds;

internal enum JoinProblem
{
    Other,
    Full,
    NoAccess,
    NeedsAge,
    NeedsEmail,
    NotAllowed,
    OtherVersion,
    CantReach,
    Closed,
    NeedsAccount,
}

// a failed join in plain words. the host's own sentence stays underneath as the detail, the headline says what it
// means and what to try. the wire strings are English and fixed, the shown ones may be localised, both are read -xlinka
internal sealed class JoinFailure
{
    private static readonly LocaleText FullTitle = "Worlds.JoinFail.Full".AsLocale("That session is full");
    private static readonly LocaleText FullHint = "Worlds.JoinFail.Full.Hint".AsLocale("Wait for a place to open, pick another session or start your own.");
    private static readonly LocaleText NoAccessTitle = "Worlds.JoinFail.NoAccess".AsLocale("You can't get into that session");
    private static readonly LocaleText NoAccessHint = "Worlds.JoinFail.NoAccess.Hint".AsLocale("Its host decides who comes in. Ask them for an invite or try another session.");
    private static readonly LocaleText AgeTitle = "Worlds.JoinFail.Age".AsLocale("That session is for verified adults");
    private static readonly LocaleText AgeHint = "Worlds.JoinFail.Age.Hint".AsLocale("Verify your age in Settings to join 18+ sessions.");
    private static readonly LocaleText EmailTitle = "Worlds.JoinFail.Email".AsLocale("Verify your email first");
    private static readonly LocaleText EmailHint = "Worlds.JoinFail.Email.Hint".AsLocale("Joining needs a verified email address on your account.");
    private static readonly LocaleText NotAllowedTitle = "Worlds.JoinFail.NotAllowed".AsLocale("You're not allowed back in right now");
    private static readonly LocaleText NotAllowedHint = "Worlds.JoinFail.NotAllowed.Hint".AsLocale("The host or its moderators removed you from this session.");
    private static readonly LocaleText VersionTitle = "Worlds.JoinFail.Version".AsLocale("Different game version");
    private static readonly LocaleText VersionHint = "Worlds.JoinFail.Version.Hint".AsLocale("You and the host run different builds. Whoever is behind needs to update.");
    private static readonly LocaleText ReachTitle = "Worlds.JoinFail.Reach".AsLocale("Couldn't reach the host");
    private static readonly LocaleText ReachHint = "Worlds.JoinFail.Reach.Hint".AsLocale("The host may have left or their connection is down. Try again in a moment.");
    private static readonly LocaleText ClosedTitle = "Worlds.JoinFail.Closed".AsLocale("That session has ended");
    private static readonly LocaleText ClosedHint = "Worlds.JoinFail.Closed.Hint".AsLocale("Its host closed it. Start your own session of this world or pick another.");
    private static readonly LocaleText AccountTitle = "Worlds.JoinFail.NeedsAccount".AsLocale("You need an account to join public sessions");
    private static readonly LocaleText AccountHint = "Worlds.JoinFail.NeedsAccount.Hint".AsLocale("Sign in or make one. Without an account you can still join sessions on your own network.");
    private static readonly LocaleText OtherTitle = "Worlds.JoinFail.Other".AsLocale("The join didn't work");
    private static readonly LocaleText OtherHint = "Worlds.JoinFail.Other.Hint".AsLocale("Try again, or pick another session.");

    public readonly JoinProblem Problem;
    public readonly string WorldName;
    // the host's or the loader's own sentence, shown under the headline
    public readonly string Detail;

    public JoinFailure(JoinProblem problem, string worldName, string detail)
    {
        Problem = problem;
        WorldName = worldName ?? string.Empty;
        Detail = detail ?? string.Empty;
    }

    public string Title => TitleOf(Problem).Resolve();

    public string Hint => HintOf(Problem).Resolve();

    public static JoinFailure From(WorldLoadingOperation operation)
    {
        // the world keeps the raw refusal after a dispose, the operation's message may be the localised one
        string raw = operation.World?.InitializationFailureReason ?? string.Empty;
        string shown = operation.ErrorMessage ?? string.Empty;
        var problem = Classify(raw);
        if (problem == JoinProblem.Other)
            problem = Classify(shown);
        // the account sentence is the headline and the hint together, as the detail it would only say it all twice
        if (problem == JoinProblem.NeedsAccount)
            return new JoinFailure(problem, operation.WorldName ?? string.Empty, AccountTitle.Resolve());
        return new JoinFailure(problem, operation.WorldName ?? string.Empty, shown.Length > 0 ? shown : BuildRefusals.Localize(raw));
    }

    public static LocaleText TitleOf(JoinProblem problem) => problem switch
    {
        JoinProblem.Full => FullTitle,
        JoinProblem.NoAccess => NoAccessTitle,
        JoinProblem.NeedsAge => AgeTitle,
        JoinProblem.NeedsEmail => EmailTitle,
        JoinProblem.NotAllowed => NotAllowedTitle,
        JoinProblem.OtherVersion => VersionTitle,
        JoinProblem.CantReach => ReachTitle,
        JoinProblem.Closed => ClosedTitle,
        JoinProblem.NeedsAccount => AccountTitle,
        _ => OtherTitle,
    };

    public static LocaleText HintOf(JoinProblem problem) => problem switch
    {
        JoinProblem.Full => FullHint,
        JoinProblem.NoAccess => NoAccessHint,
        JoinProblem.NeedsAge => AgeHint,
        JoinProblem.NeedsEmail => EmailHint,
        JoinProblem.NotAllowed => NotAllowedHint,
        JoinProblem.OtherVersion => VersionHint,
        JoinProblem.CantReach => ReachHint,
        JoinProblem.Closed => ClosedHint,
        JoinProblem.NeedsAccount => AccountHint,
        _ => OtherHint,
    };

    // the host's refusal sentences, see SessionConnectionManager. starts-with for the ones that carry a name or count
    public static JoinProblem Classify(string? reason)
    {
        if (string.IsNullOrWhiteSpace(reason))
            return JoinProblem.Other;
        string text = reason.Trim();

        if (text.StartsWith("Session is full", StringComparison.Ordinal)
            || text == SessionConnectionManager.OutOfRoomRefusal
            || text == "Session has no remaining user allocation slots")
            return JoinProblem.Full;

        if (text == BuildRefusals.Modified || text == BuildRefusals.HostModified || text == BuildRefusals.OtherVersion
            || text == IntegrityLocale.Modified.Resolve() || text == IntegrityLocale.HostModified.Resolve()
            || text == IntegrityLocale.OtherVersion.Resolve())
            return JoinProblem.OtherVersion;

        if (text == AgeJoinGate.Refusal || text == AgeJoinGate.GuestRefusal
            || text == AgeJoinGate.RefusedText.Resolve() || text == AgeJoinGate.GuestRefusedText.Resolve())
            return JoinProblem.NeedsAge;

        if (text == EmailJoinGate.Refusal || text == EmailJoinGate.Unverifiable)
            return JoinProblem.NeedsEmail;

        if (text == GuestDoor.Refusal || text == GuestDoor.RefusalText.Resolve())
            return JoinProblem.NeedsAccount;

        if (text == SessionModeration.KickedRefusal || text == SessionModeration.BannedRefusal
            || text == SessionModeration.KickedRefusalText.Resolve() || text == SessionModeration.BannedRefusalText.Resolve()
            || text.StartsWith("You are banned from", StringComparison.Ordinal))
            return JoinProblem.NotAllowed;

        if (text == SessionConnectionManager.PrivateRefusal || text == SessionConnectionManager.LocalRefusal
            || text == "This world is for the host's friends"
            || text.StartsWith("This world is for members of", StringComparison.Ordinal)
            || text == "You can't join this world"
            || text == "This world is not accepting joins"
            || text.StartsWith("The host's friends list hasn't loaded yet", StringComparison.Ordinal)
            || text == JoinProof.ServerUnproven || text == JoinProof.ServerUnprovenText.Resolve())
            return JoinProblem.NoAccess;

        if (text == "Failed to connect to server" || text == "Connection timeout" || text == "Join challenge timed out"
            || text == JoinProof.HostUnproven || text == JoinProof.HostUnprovenText.Resolve())
            return JoinProblem.CantReach;

        if (text == "World no longer available" || text == "World is not available"
            || text == "The world closed before it was ready")
            return JoinProblem.Closed;

        return JoinProblem.Other;
    }
}
