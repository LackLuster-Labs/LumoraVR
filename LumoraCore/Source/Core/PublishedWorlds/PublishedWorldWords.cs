// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core;

public static class PublishedWorldWords
{
    public static readonly LocaleText Unreachable = "Worlds.Publish.Problem.Unreachable".AsLocale("The server can't be reached right now. Nothing changed. Try again in a moment.");
    public static readonly LocaleText SignedOut = "Worlds.Publish.Problem.SignedOut".AsLocale("Sign in first.");
    public static readonly LocaleText Email = "Worlds.Publish.Problem.Email".AsLocale("Publishing needs a verified email address. Verify yours from your account, then try again.");
    public static readonly LocaleText Quota = "Worlds.Publish.Problem.Quota".AsLocale("Your storage is full, so this can't be published yet. Free up some room in your inventory and try again.");
    public static readonly LocaleText Blocked = "Worlds.Publish.Problem.Blocked".AsLocale("Something in this world was taken down, so it can't be published.");
    public static readonly LocaleText NeedsAdmin = "Worlds.Publish.Problem.NeedsAdmin".AsLocale("Only this group's admins can make its worlds public. You can still publish it as Private.");
    public static readonly LocaleText NeedsApproval = "Worlds.Publish.Problem.NeedsApproval".AsLocale("Only a moderator of this group can delete its worlds. Ask one of them.");
    public static readonly LocaleText ReadOnly = "Worlds.Publish.Problem.ReadOnly".AsLocale("You can only look at this one, not change it.");
    public static readonly LocaleText Forbidden = "Worlds.Publish.Problem.Forbidden".AsLocale("This world isn't yours to change.");
    public static readonly LocaleText Locked = "Worlds.Publish.Problem.Locked".AsLocale("This group's storage is locked because its owner's support lapsed.");
    public static readonly LocaleText NoStorage = "Worlds.Publish.Problem.NoStorage".AsLocale("You have no storage set in this group. Its owner can give you a share.");
    public static readonly LocaleText NotWorld = "Worlds.Publish.Problem.NotWorld".AsLocale("Only a saved world can be published.");
    public static readonly LocaleText NotUploaded = "Worlds.Publish.Problem.NotUploaded".AsLocale("Your save is still uploading. Try again when it has finished.");
    public static readonly LocaleText Unreadable = "Worlds.Publish.Problem.Unreadable".AsLocale("Only the machine that made this save can read it. Open it there and save it again, then publish.");
    public static readonly LocaleText Removed = "Worlds.Publish.Problem.Removed".AsLocale("This world has been removed.");
    public static readonly LocaleText NotFound = "Worlds.Publish.Problem.NotFound".AsLocale("This world isn't there any more, or you can't see it.");
    public static readonly LocaleText Age = "Worlds.Publish.Problem.Age".AsLocale("This world is for accounts with a verified age.");
    public static readonly LocaleText Busy = "Worlds.Publish.Problem.Busy".AsLocale("You are already joining a world. One at a time.");
    public static readonly LocaleText Failed = "Worlds.Publish.Problem.Failed".AsLocale("That didn't work. Nothing changed. Try again in a moment.");

    public static string Problem(string? code, string? message)
    {
        switch (code)
        {
            case "email_not_verified": return Email.Resolve();
            case "quota": return Quota.Resolve();
            case "blocked": return Blocked.Resolve();
            case "needs-admin": return NeedsAdmin.Resolve();
            case "needs-approval": return NeedsApproval.Resolve();
            case "read-only": return ReadOnly.Resolve();
            case "forbidden": return Forbidden.Resolve();
            case "locked": return Locked.Resolve();
            case "no-storage": return NoStorage.Resolve();
            case "not-a-world": return NotWorld.Resolve();
            case "not-uploaded": return NotUploaded.Resolve();
            case "unreadable": return Unreadable.Resolve();
            case "removed": return Removed.Resolve();
            case "not-found": return NotFound.Resolve();
            case "age_not_verified": return Age.Resolve();
            case "already-joining": return Busy.Resolve();
            case "not-signed-in": return SignedOut.Resolve();
            case "unreachable": return Unreachable.Resolve();
            case "bad-tag":
            case "reserved-tag":
            case "too-many-tags":
            case "bad-name":
            case "bad-description":
            case "bad-reason":
            case "too-many":
                return string.IsNullOrEmpty(message) ? Failed.Resolve() : message!;
        }
        return code == null ? Unreachable.Resolve() : Failed.Resolve();
    }
}
