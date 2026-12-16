// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core.Components.UI;

public static class JoinAskLocale
{
    public static readonly LocaleText Ask = "JoinAsk.Button".AsLocale("Ask to join");
    public static readonly LocaleText AskShort = "JoinAsk.Button.Short".AsLocale("Ask");
    public static LocaleText AskTip(string name) => "JoinAsk.Button.Tip".AsLocale(
        "Asks {0} to let you in. If they can't invite people there, they can put you to the host.", name);
    public static readonly LocaleText Asked = "JoinAsk.Asked".AsLocale("Asked");
    public static readonly LocaleText Waiting = "JoinAsk.Waiting".AsLocale("No answer yet");
    public static readonly LocaleText Failed = "JoinAsk.Failed".AsLocale("Couldn't join this time");
    public static readonly LocaleText FailedTip = "JoinAsk.Failed.Tip".AsLocale("You can ask again in a few minutes.");
    public static readonly LocaleText Invited = "JoinAsk.Invited".AsLocale("You're invited");

    public static readonly LocaleText LetIn = "JoinAsk.LetIn".AsLocale("Let in");
    public static readonly LocaleText AskHost = "JoinAsk.AskHost".AsLocale("Ask the host");
    public static readonly LocaleText NotNow = "JoinAsk.NotNow".AsLocale("Not now");

    public static LocaleText WantsIn(string name) => "JoinAsk.Notice.Friend".AsLocale("{0} wants to join you", name);
    public static LocaleText In(string world) => "JoinAsk.Notice.In".AsLocale("In {0}.", world);
    public static readonly LocaleText HostDecides = "JoinAsk.Notice.HostDecides".AsLocale("You can't invite people here, so a yes asks the host.");
    public static LocaleText AsksIn(string name) => "JoinAsk.Notice.Guest".AsLocale("{0} asks to join", name);
    public static LocaleText FriendOf(string friend, string world) => "JoinAsk.Notice.FriendOf".AsLocale("{0}'s friend. In {1}.", friend, world);

    public static readonly LocaleText Section = "JoinAsk.Section".AsLocale("Asking to join");
    public static LocaleText RowFriend(string world) => "JoinAsk.Row.Friend".AsLocale("Wants to join you in {0}", world);
    public static LocaleText RowGuest(string friend, string world) => "JoinAsk.Row.Guest".AsLocale("{0}'s friend, wants in to {1}", friend, world);
    public static readonly LocaleText RowInviting = "JoinAsk.Row.Inviting".AsLocale("Sending the invite...");
    public static readonly LocaleText RowWithHost = "JoinAsk.Row.WithHost".AsLocale("With the host now");

    public static LocaleText Sent(string name) => "JoinAsk.Sent".AsLocale("{0} can come in", name);
    public static readonly LocaleText SentText = "JoinAsk.Sent.Text".AsLocale("Your invite is in the chat with them.");
    public static LocaleText NotIn(string name) => "JoinAsk.NotIn".AsLocale("{0} couldn't be let in this time", name);
    public static readonly LocaleText Over = "JoinAsk.Over".AsLocale("That's settled already");
    public static readonly LocaleText OverText = "JoinAsk.Over.Text".AsLocale("Someone answered it, or it ran out.");
}
