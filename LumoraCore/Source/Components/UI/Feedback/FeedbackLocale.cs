// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI.Feedback;

public static class FeedbackLocale
{
    public static readonly LocaleText Section = "Feedback.Section".AsLocale("Feedback");
    public static readonly LocaleText OpenButton = "Feedback.Row.Open".AsLocale("Open");

    public static readonly LocaleText KindBug = "Feedback.Kind.Bug".AsLocale("Bug");
    public static readonly LocaleText KindFeature = "Feedback.Kind.Feature".AsLocale("Feature");
    public static readonly LocaleText KindProposal = "Feedback.Kind.Proposal".AsLocale("Proposal");
    public static readonly LocaleText KindSecurity = "Feedback.Kind.Security".AsLocale("Security problem");

    public static readonly LocaleText HeadBug = "Feedback.Head.Bug".AsLocale("Report a bug");
    public static readonly LocaleText HeadFeature = "Feedback.Head.Feature".AsLocale("Suggest a feature");
    public static readonly LocaleText HeadProposal = "Feedback.Head.Proposal".AsLocale("Put up a proposal");
    public static readonly LocaleText HeadSecurity = "Feedback.Head.Security".AsLocale("Report a security problem");

    public static readonly LocaleText RowBug = "Feedback.Row.Bug".AsLocale("Something broke or acts wrong. It becomes a public issue on GitHub");
    public static readonly LocaleText RowFeature = "Feedback.Row.Feature".AsLocale("Something you'd like Lumora to do. It becomes a public issue on GitHub");
    public static readonly LocaleText RowProposal = "Feedback.Row.Proposal".AsLocale("An idea or a change to talk through before anyone builds it. Public on GitHub");
    public static readonly LocaleText RowSecurity = "Feedback.Row.Security".AsLocale("A hole in the game or its servers, not a person to report. Only the admins see it, never public");

    public static readonly LocaleText SecurityFor = "Feedback.Security.For".AsLocale("For holes in the game or its servers: a way into accounts, files or computers, or a bug someone can use to crash other players. To report a person, press Report on them (their profile, the context menu on them or Safety). That goes to the moderators.");
    public static readonly LocaleText SecurityMeta = "Feedback.Security.Meta".AsLocale("Only the Lumora admins see this. It never goes on GitHub.");
    public static LocaleText SignedInAs(string name) => "Feedback.SignedInAs".AsLocale("Signed in as {0}", name);
    public static LocaleText StepOf(int step, int steps) => "Feedback.StepOf".AsLocale("step {0} of {1}", step, steps);
    public static LocaleText Left(int left, int of) => "Feedback.Left".AsLocale("{0} of {1} left", left, of);

    public static readonly LocaleText TitleLabel = "Feedback.Field.Title".AsLocale("Title");
    public static readonly LocaleText TitleBug = "Feedback.Field.Title.Bug".AsLocale("One line that says what's wrong");
    public static readonly LocaleText TitleFeature = "Feedback.Field.Title.Feature".AsLocale("One line that says what you'd like");
    public static readonly LocaleText TitleProposal = "Feedback.Field.Title.Proposal".AsLocale("One line that sums it up");
    public static readonly LocaleText TitleSecurity = "Feedback.Field.Title.Security".AsLocale("One line, kept private");
    public static readonly LocaleText Optional = "Feedback.Optional".AsLocale("optional");
    public static readonly LocaleText PickAny = "Feedback.PickAny".AsLocale("pick any that fit");
    public static readonly LocaleText PickOne = "Feedback.PickOne".AsLocale("pick one");
    public static LocaleText FilledVr(string os) => "Feedback.Filled.Vr".AsLocale("Filled in by the game. {0}, the headset and the graphics card go in too.", os);
    public static LocaleText FilledDesktop(string os) => "Feedback.Filled.Desktop".AsLocale("Filled in by the game. {0} and the graphics card go in too.", os);

    public static readonly LocaleText Pictures = "Feedback.Pictures".AsLocale("Pictures");
    public static LocaleText PictureCount(int count, int most) => "Feedback.Pictures.Count".AsLocale("{0} of {1}", count, most);
    public static LocaleText PicturesUpTo(int most) => "Feedback.Pictures.UpTo".AsLocale("up to {0}", most);
    public static readonly LocaleText TakeNow = "Feedback.Pictures.Take".AsLocale("Take one now");
    public static readonly LocaleText FromPhotos = "Feedback.Pictures.Photos".AsLocale("From my photos");
    public static readonly LocaleText PicturesNone = "Feedback.Pictures.None".AsLocale("None yet. Pictures go in the public issue with the text.");
    public static readonly LocaleText PicturesNoneSecurity = "Feedback.Pictures.NoneSecurity".AsLocale("None yet. Only the admins see them.");
    public static readonly LocaleText PictureBusy = "Feedback.Pictures.Busy".AsLocale("Getting the picture…");
    public static readonly LocaleText PictureFailed = "Feedback.Pictures.Failed".AsLocale("That picture didn't work. Try another one.");
    public static readonly LocaleText PictureAlreadyIn = "Feedback.Pictures.AlreadyIn".AsLocale("That photo is in already.");
    public static readonly LocaleText PictureShown = "Feedback.Pictures.Ready".AsLocale("Picture ready");

    public static readonly LocaleText GoesWith = "Feedback.GoesWith".AsLocale("Goes with it");
    public static readonly LocaleText SessionLog = "Feedback.Log.Session".AsLocale("This session's log");
    public static readonly LocaleText PreviousLog = "Feedback.Log.Previous".AsLocale("The last session's log");
    public static LocaleText LogHint(string size) => "Feedback.Log.Hint".AsLocale("{0}. Names, folders and addresses are blanked out first.", size);
    public static readonly LocaleText PreviousHint = "Feedback.Log.PreviousHint".AsLocale("It didn't close cleanly, so it may show a crash.");
    public static readonly LocaleText SeeLogs = "Feedback.Log.See".AsLocale("See what's in them");
    public static LocaleText Credit(string name) => "Feedback.Credit".AsLocale("Sent as {0}", name);
    public static readonly LocaleText CreditHint = "Feedback.Credit.Hint".AsLocale("Your name goes in the issue and the release notes.");

    public static readonly LocaleText Public = "Feedback.Public".AsLocale("Text and pictures go in a public issue on GitHub that anyone can read. Logs only go to the Lumora team.");
    public static readonly LocaleText PublicHeld = "Feedback.Public.Held".AsLocale("A moderator looks at it first, then text and pictures go in a public issue on GitHub. Logs only go to the Lumora team.");
    public static readonly LocaleText SecurityNote = "Feedback.Security.Note".AsLocale("Please keep it to yourself until it's fixed. An admin may write back to the email on your account.");
    public static LocaleText Limit(int count, int minutes, string at)
        => "Feedback.Limit".AsLocale("That's {0} in the last {1} minutes. The next one can go at {2}, and what you typed stays here till then.", count, minutes, at);

    public static readonly LocaleText Next = "Feedback.Next".AsLocale("Next");
    public static readonly LocaleText Back = "Feedback.Back".AsLocale("Back");
    public static readonly LocaleText Cancel = "Feedback.Cancel".AsLocale("Cancel");
    public static readonly LocaleText Send = "Feedback.Send".AsLocale("Send");
    public static readonly LocaleText SendAdmins = "Feedback.SendAdmins".AsLocale("Send to the admins");
    public static readonly LocaleText Done = "Feedback.Done".AsLocale("Done");
    public static readonly LocaleText Close = "Feedback.Close".AsLocale("Close");
    public static readonly LocaleText TryAgain = "Feedback.TryAgain".AsLocale("Try again");
    public static readonly LocaleText Copy = "Settings.Row.Copy".AsLocale("Copy");
    public static readonly LocaleText Copied = "Settings.Row.Copied".AsLocale("Copied");
    public static LocaleText Sending(int percent) => "Feedback.Sending".AsLocale("Sending… {0}%", percent);

    public static readonly LocaleText SentThanks = "Feedback.Sent.Thanks".AsLocale("Sent, thanks");
    public static LocaleText IssueNow(int number) => "Feedback.Sent.Issue".AsLocale("It's issue #{0} on GitHub now", number);
    public static readonly LocaleText SentTeam = "Feedback.Sent.Team".AsLocale("Sent to the Lumora team");
    public static readonly LocaleText GoesSoon = "Feedback.Sent.Soon".AsLocale("It goes on GitHub soon.");
    public static readonly LocaleText HeldMeta = "Feedback.Sent.Held".AsLocale("A moderator looks at it before it goes on GitHub.");
    public static readonly LocaleText SentAdmins = "Feedback.Sent.Admins".AsLocale("Sent to the admins");
    public static readonly LocaleText AdminsMeta = "Feedback.Sent.AdminsMeta".AsLocale("Only the Lumora admins see it. It never goes on GitHub.");
    public static readonly LocaleText WhereItLives = "Feedback.Sent.Where".AsLocale("Where it lives");
    public static readonly LocaleText LinkWaits = "Feedback.Sent.LinkWaits".AsLocale("The link shows here when it's posted");
    public static readonly LocaleText FollowIt = "Feedback.Sent.Follow".AsLocale("Anyone can follow it and add to it there.");
    public static LocaleText Ticket(string id) => "Feedback.Sent.Ticket".AsLocale("Ticket {0}.", id);
    public static readonly LocaleText LogWent = "Feedback.Sent.LogWent".AsLocale("Your log went to the Lumora team with it.");
    public static readonly LocaleText LogsWent = "Feedback.Sent.LogsWent".AsLocale("Your logs went to the Lumora team with it.");
    public static LocaleText MoreLeft(int left, int minutes) => "Feedback.Sent.MoreLeft".AsLocale("You can send {0} more in the next {1} minutes.", left, minutes);
    public static LocaleText NoneLeft(string at) => "Feedback.Sent.NoneLeft".AsLocale("The next one can go at {0}.", at);
    public static readonly LocaleText AdminWrites = "Feedback.Sent.AdminWrites".AsLocale("An admin may write back to the email on your account.");

    public static readonly LocaleText SessionTab = "Feedback.Log.SessionTab".AsLocale("This session");
    public static readonly LocaleText PreviousTab = "Feedback.Log.PreviousTab".AsLocale("Last session");
    public static LocaleText Blanked(int count) => "Feedback.Log.Blanked".AsLocale("{0} things blanked", count);
    public static readonly LocaleText LogNote = "Feedback.Log.Note".AsLocale("Names, folders under your user, addresses, session ids and keys are blanked on this machine before it goes. The server checks again.");

    public static readonly LocaleText Reading = "Feedback.Reading".AsLocale("Getting the form…");
    public static readonly LocaleText Unread = "Feedback.Unread".AsLocale("The form didn't load. Check your connection and try again.");
    public static readonly LocaleText SignedOut = "Feedback.SignedOut".AsLocale("Sign in first, then open this again. It goes out under your account so the team can thank you and keep spam out.");
    public static readonly LocaleText Unverified = "Feedback.Unverified".AsLocale("Verify your email first. The link is in the email we sent when you signed up, and the account button on the dash sends it again.");
    public static readonly LocaleText Sanctioned = "Feedback.Sanctioned".AsLocale("Your account can't send this while it's suspended.");
    public static readonly LocaleText Blocked = "Feedback.Blocked".AsLocale("This account can't send feedback any more.");

    public static readonly LocaleText Marked = "Feedback.Need.Marked".AsLocale("Fields marked * need filling in.");
    public static LocaleText NeedMarked(int count) => "Feedback.Need.Several".AsLocale("{0} fields still need filling in, they're outlined in red.", count);
    public static readonly LocaleText NeedTitle = "Feedback.Need.Title".AsLocale("Give it a title first.");
    public static LocaleText NeedText(string label) => "Feedback.Need.Text".AsLocale("{0} needs filling in.", label);
    public static LocaleText NeedPick(string label) => "Feedback.Need.Pick".AsLocale("Pick at least one for {0}.", label);
    public static LocaleText TitleTooLong(int most) => "Feedback.Need.TitleLong".AsLocale("Make the title shorter, {0} letters at most.", most);
    public static LocaleText TooLong(string label, int most) => "Feedback.Need.Long".AsLocale("{0} is too long, {1} letters at most.", label, most);
    public static LocaleText PickAgain(string label) => "Feedback.Need.Again".AsLocale("Pick again for {0}, the choices changed.", label);
    public static readonly LocaleText Refused = "Feedback.Refused".AsLocale("The team's server didn't take that. Check what you wrote and try again.");
    public static readonly LocaleText TooLarge = "Feedback.TooLarge".AsLocale("That's too big to send. Take a picture out and try again.");
    public static readonly LocaleText Offline = "Feedback.Offline".AsLocale("It didn't send. Check your connection and try again.");
    public static readonly LocaleText Failed = "Feedback.Failed".AsLocale("It didn't send. Try again in a moment.");

    public static readonly LocaleText CrashTitle = "Feedback.Crash.Title".AsLocale("Lumora didn't close cleanly last time");
    public static readonly LocaleText CrashMessage = "Feedback.Crash.Message".AsLocale("Report it? A bug report opens with that session's log ticked, and you see what's in it before anything is sent.");
    public static readonly LocaleText CrashReport = "Feedback.Crash.Report".AsLocale("Report");
    public static readonly LocaleText CrashNotNow = "Feedback.Crash.NotNow".AsLocale("Not now");

    public static LocaleText KindName(string kind) => kind switch
    {
        FeedbackKinds.Feature => KindFeature,
        FeedbackKinds.Proposal => KindProposal,
        FeedbackKinds.Security => KindSecurity,
        _ => KindBug,
    };

    public static LocaleText Heading(string kind) => kind switch
    {
        FeedbackKinds.Feature => HeadFeature,
        FeedbackKinds.Proposal => HeadProposal,
        FeedbackKinds.Security => HeadSecurity,
        _ => HeadBug,
    };

    public static LocaleText TitleHint(string kind) => kind switch
    {
        FeedbackKinds.Feature => TitleFeature,
        FeedbackKinds.Proposal => TitleProposal,
        FeedbackKinds.Security => TitleSecurity,
        _ => TitleBug,
    };

    // the template words come from GitHub in English. a field this build knows gets its own words, but only while the
    // template still says what the table was written for, a changed template shows its new English instead of a stale
    // translation
    public static string FieldLabel(string kind, FeedbackField field)
        => Known(Names, kind, field.Id, field.Label) ?? field.Label;

    public static string FieldHint(string kind, FeedbackField field)
    {
        string hint = field.Placeholder ?? field.Description ?? string.Empty;
        return Known(Hints, kind, field.Id, hint) ?? hint;
    }

    private static string? Known((string Kind, string Id, LocaleText Words)[] table, string kind, string id, string english)
    {
        foreach (var (k, i, words) in table)
        {
            if (k == kind && i == id && words.Fallback == english)
                return words.Resolve();
        }
        return null;
    }

    private static readonly (string Kind, string Id, LocaleText Words)[] Names =
    {
        (FeedbackKinds.Bug, "Describe", "Feedback.Template.Bug.Describe".AsLocale("Describe the bug")),
        (FeedbackKinds.Bug, "reproduction", "Feedback.Template.Bug.Reproduction".AsLocale("Steps to Reproduce")),
        (FeedbackKinds.Bug, "expected-behavior", "Feedback.Template.Bug.Expected".AsLocale("Expected Behavior")),
        (FeedbackKinds.Bug, "labels", "Feedback.Template.Labels".AsLocale("Labels")),
        (FeedbackKinds.Bug, "version", "Feedback.Template.Bug.Version".AsLocale("LumoraVR Version")),
        (FeedbackKinds.Bug, "platforms", "Feedback.Template.Bug.Platforms".AsLocale("Platforms")),
        (FeedbackKinds.Bug, "additional-context", "Feedback.Template.Context".AsLocale("Additional Context")),
        (FeedbackKinds.Feature, "problem", "Feedback.Template.Feature.Problem".AsLocale("Related Problem")),
        (FeedbackKinds.Feature, "solution", "Feedback.Template.Feature.Solution".AsLocale("Proposed Solution")),
        (FeedbackKinds.Feature, "alternatives", "Feedback.Template.Feature.Alternatives".AsLocale("Alternatives Considered")),
        (FeedbackKinds.Feature, "additional-context", "Feedback.Template.Context".AsLocale("Additional Context")),
        (FeedbackKinds.Proposal, "kind", "Feedback.Template.Proposal.Kind".AsLocale("Kind")),
        (FeedbackKinds.Proposal, "about", "Feedback.Template.Proposal.About".AsLocale("What is it about")),
        (FeedbackKinds.Proposal, "who", "Feedback.Template.Proposal.Who".AsLocale("Who does this concern")),
        (FeedbackKinds.Proposal, "pros", "Feedback.Template.Proposal.Pros".AsLocale("Why it would be good")),
        (FeedbackKinds.Proposal, "cons", "Feedback.Template.Proposal.Cons".AsLocale("Why it might be bad")),
        (FeedbackKinds.Proposal, "labels", "Feedback.Template.Labels".AsLocale("Labels")),
        (FeedbackKinds.Proposal, "additional-context", "Feedback.Template.Context".AsLocale("Additional Context")),
        (FeedbackKinds.Security, "problem", "Feedback.Template.Security.Problem".AsLocale("What's the problem")),
        (FeedbackKinds.Security, "trigger", "Feedback.Template.Security.Trigger".AsLocale("How to trigger it")),
        (FeedbackKinds.Security, "impact", "Feedback.Template.Security.Impact".AsLocale("What someone could do with it")),
    };

    private static readonly (string Kind, string Id, LocaleText Words)[] Hints =
    {
        (FeedbackKinds.Bug, "Describe", "Feedback.Template.Bug.Describe.Hint".AsLocale("What went wrong?")),
        (FeedbackKinds.Bug, "reproduction", "Feedback.Template.Bug.Reproduction.Hint".AsLocale("How can we reproduce it? Screenshots or a video help.")),
        (FeedbackKinds.Bug, "expected-behavior", "Feedback.Template.Bug.Expected.Hint".AsLocale("What did you expect to happen?")),
        (FeedbackKinds.Bug, "additional-context", "Feedback.Template.Context.Hint".AsLocale("Anything else we should know?")),
        (FeedbackKinds.Feature, "problem", "Feedback.Template.Feature.Problem.Hint".AsLocale("What are you trying to do, and what's getting in the way?")),
        (FeedbackKinds.Feature, "solution", "Feedback.Template.Feature.Solution.Hint".AsLocale("What would you like to change? Include examples or useful links.")),
        (FeedbackKinds.Feature, "alternatives", "Feedback.Template.Feature.Alternatives.Hint".AsLocale("Have you tried another way?")),
        (FeedbackKinds.Feature, "additional-context", "Feedback.Template.Context.Hint".AsLocale("Anything else we should know?")),
        (FeedbackKinds.Proposal, "about", "Feedback.Template.Proposal.About.Hint".AsLocale("The idea, plan or change, in a few sentences.")),
        (FeedbackKinds.Proposal, "who", "Feedback.Template.Proposal.Who.Hint".AsLocale("Players, creators, hosts, staff, a platform, everyone?")),
        (FeedbackKinds.Proposal, "pros", "Feedback.Template.Proposal.Pros.Hint".AsLocale("What gets better, and for whom.")),
        (FeedbackKinds.Proposal, "cons", "Feedback.Template.Proposal.Cons.Hint".AsLocale("Costs, risks, who loses out, what it could break.")),
        (FeedbackKinds.Proposal, "additional-context", "Feedback.Template.Proposal.Context.Hint".AsLocale("Links, examples, earlier issues or anything else that helps.")),
        (FeedbackKinds.Security, "problem", "Feedback.Template.Security.Problem.Hint".AsLocale("What did you find?")),
        (FeedbackKinds.Security, "trigger", "Feedback.Template.Security.Trigger.Hint".AsLocale("The steps, as exact as you can.")),
        (FeedbackKinds.Security, "impact", "Feedback.Template.Security.Impact.Hint".AsLocale("What could someone get at or break with it?")),
    };
}
