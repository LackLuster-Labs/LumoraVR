// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Localization;
using Lumora.Core.Networking.Session;

namespace Lumora.Core.Components.UI;

public static class EditConsentLocale
{
    public static LocaleText PromptTitle(string asker) => "Consent.Prompt.Title".AsLocale("Let {0} edit you?", asker);

    public static LocaleText PromptMessage(string asker, string world)
        => "Consent.Prompt.Message".AsLocale(
            "{0} wants to edit you in {1}: your avatar, your user, where you stand and the things you hold.\nView only lets them look without changing anything. Allow is for this session, or remember this person on this device. Take it back in Session > Users.",
            asker, world);

    public static readonly LocaleText Remember = "Consent.Prompt.Remember".AsLocale("Remember on this device");
    public static readonly LocaleText RememberedMessage = "Consent.Granted.Remembered".AsLocale("This account can edit your avatar and held items whenever you meet on this device. Session > Users lists remembered access, including people who are offline, and lets you revoke it.");
    public static readonly LocaleText RememberedHeading = "Consent.Users.Remembered".AsLocale("Remembered edit access on this device");
    public static readonly LocaleText Forget = "Consent.Users.Forget".AsLocale("Revoke remembered access");

    public static readonly LocaleText Deny = "Consent.Prompt.Deny".AsLocale("Deny");
    public static readonly LocaleText ViewOnly = "Consent.Prompt.ViewOnly".AsLocale("View only");
    public static readonly LocaleText Allow = "Consent.Prompt.Allow".AsLocale("Allow for this session");

    public static LocaleText GrantedTitle(string asker) => "Consent.Granted.Title".AsLocale("{0} can edit you", asker);

    public static readonly LocaleText GrantedMessage =
        "Consent.Granted.Message".AsLocale("Your avatar, your user and the things you hold, until one of you leaves. Session > Users shows who can edit you.");

    public static LocaleText LookGrantedTitle(string asker) => "Consent.Look.Title".AsLocale("{0} can look at you", asker);

    public static readonly LocaleText LookGrantedMessage = "Consent.Look.Message".AsLocale(
        "In their inspector, read only: your avatar, your user and the things you hold, until one of you leaves. Nothing can be changed. Session > Users shows it.");

    public static readonly LocaleText TakeBack = "Consent.Granted.TakeBack".AsLocale("Take it back");
    public static readonly LocaleText Ok = "Consent.Granted.Ok".AsLocale("OK");

    public static LocaleText YesTitle(string owner) => "Consent.Notice.Yes.Title".AsLocale("{0} said yes", owner);

    public static LocaleText LetTitle(string owner) => "Consent.Notice.Let.Title".AsLocale("{0} lets you edit them", owner);

    public static LocaleText YesText(string owner)
        => "Consent.Notice.Yes.Text".AsLocale("You can edit {0}: their avatar, their user and what they hold, until one of you leaves or {0} takes it back.", owner);

    // the notice and the viewer's inspector line read the same
    public static LocaleText LookTitle(string owner) => "Consent.Notice.Look.Title".AsLocale("{0} lets you look, not edit", owner);

    public static LocaleText LookText(string owner)
        => "Consent.Notice.Look.Text".AsLocale("Open {0} in your inspector to look, read only. It lasts until one of you leaves or {0} takes it back.", owner);

    public static LocaleText LookTakenBackText(string owner)
        => "Consent.Notice.LookTakenBack.Text".AsLocale("You can no longer look at {0} in your inspector.", owner);

    public static LocaleText NoTitle(string owner) => "Consent.Notice.No.Title".AsLocale("{0} said no", owner);
    public static readonly LocaleText NoText = "Consent.Notice.No.Text".AsLocale("You can ask again in a few minutes.");

    public static LocaleText NoAnswerTitle(string owner) => "Consent.Notice.NoAnswer.Title".AsLocale("No answer from {0}", owner);
    public static readonly LocaleText NoAnswerText = "Consent.Notice.NoAnswer.Text".AsLocale("You can ask again in a minute.");

    public static LocaleText TakenBackTitle(string owner) => "Consent.Notice.TakenBack.Title".AsLocale("{0} took it back", owner);

    public static LocaleText TakenBackText(string owner)
        => "Consent.Notice.TakenBack.Text".AsLocale("You can no longer edit {0}.", owner);

    public static LocaleText RefusedTitle(string owner) => "Consent.Notice.Refused.Title".AsLocale("That is {0}'s", owner);

    public static LocaleText RefusedText(string owner)
        => "Consent.Notice.Refused.Text".AsLocale("Only {0} changes their body, their avatar and what they hold. Ask {0} from the tool's ring or the inspector.", owner);

    public static readonly LocaleText AskItem = "Consent.Ring.Ask".AsLocale("Ask to Edit");
    public static readonly LocaleText AskedItem = "Consent.Ring.Asked".AsLocale("Asked");
    public static readonly LocaleText WaitItem = "Consent.Ring.Wait".AsLocale("Ask Later");
    public static readonly LocaleText LookItem = "Consent.Ring.Look".AsLocale("View Only");

    public static LocaleText InspectorLocked(string owner)
        => "Consent.Inspector.Locked".AsLocale("Part of {0}: you can look, not change it.", owner);

    public static LocaleText InspectorAsk(string owner) => "Consent.Inspector.Ask".AsLocale("Ask {0} for permission", owner);

    public static LocaleText InspectorPending(string owner)
        => "Consent.Inspector.Pending".AsLocale("Asked {0}, waiting for an answer.", owner);

    public static LocaleText InspectorDenied(string owner, string wait)
        => "Consent.Inspector.Denied".AsLocale("{0} said no. You can ask again in {1}.", owner, wait);

    public static LocaleText InspectorWaiting(string owner, string wait)
        => "Consent.Inspector.Waiting".AsLocale("You can ask {0} again in {1}.", owner, wait);

    public static LocaleText InspectorGranted(string owner)
        => "Consent.Inspector.Granted".AsLocale("{0} lets you edit them this session.", owner);

    public static LocaleText ReadOnlyTip(string owner) => "Consent.Inspector.ReadOnlyTip".AsLocale("Part of {0}: ask them first", owner);

    public static readonly LocaleText UsersAsk = "Consent.Users.Ask".AsLocale("Ask to edit them");
    public static readonly LocaleText UsersAsked = "Consent.Users.Asked".AsLocale("Asked");
    public static readonly LocaleText UsersDenied = "Consent.Users.Denied".AsLocale("Said no");
    public static readonly LocaleText UsersWait = "Consent.Users.Wait".AsLocale("Ask later");
    public static readonly LocaleText UsersCanEdit = "Consent.Users.CanEdit".AsLocale("You can edit them");
    public static readonly LocaleText UsersCanLook = "Consent.Users.CanLook".AsLocale("You can look");
    public static readonly LocaleText UsersTakeBack = "Consent.Users.TakeBack".AsLocale("Stop their edits");
    public static readonly LocaleText UsersLet = "Consent.Users.Let".AsLocale("Let them edit me");
    public static readonly LocaleText UsersLetLook = "Consent.Users.LetLook".AsLocale("Let them look");
    public static readonly LocaleText UsersStopLook = "Consent.Users.StopLook".AsLocale("Stop their view");

    public static LocaleText LetLookTitle(string viewer) => "Consent.LetLook.Title".AsLocale("Let {0} look at you?", viewer);

    public static LocaleText LetLookMessage(string viewer, string world)
        => "Consent.LetLook.Message".AsLocale(
            "{0} can look at your avatar, your user and the things you hold in their inspector in {1}, but not change anything, until one of you leaves. Stop their view takes it back.",
            viewer, world);

    public static LocaleText LetMessage(string grantee, string world)
        => "Consent.Let.Message".AsLocale(
            "{0} can change your avatar, your user, where you stand and the things you hold in {1}, until one of you leaves. Stop their edits takes it back.",
            grantee, world);

    // m:ss, waits are mostly a few minutes
    public static string Clock(long seconds)
    {
        seconds = System.Math.Max(0, seconds);
        return $"{seconds / 60}:{seconds % 60:00}";
    }

    public static LocaleText AskLabel(EditAskState state) => state switch
    {
        EditAskState.Pending => UsersAsked,
        EditAskState.Denied => UsersDenied,
        EditAskState.Waiting => UsersWait,
        EditAskState.Granted => UsersCanEdit,
        EditAskState.Viewing => UsersCanLook,
        _ => UsersAsk,
    };
}
