// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core.Components.UI;

public static class AccountCardLocale
{
    public static readonly LocaleText Welcome = "Account.Card.Welcome".AsLocale("Welcome to Lumora");
    public static readonly LocaleText AtHome = "Account.Card.AtHome".AsLocale("Make yourself at home.");
    public static readonly LocaleText SignIn = "Account.Card.SignIn".AsLocale("Sign in");
    public static readonly LocaleText SignInHere = "Account.Card.SignInHere".AsLocale("Sign in from this widget on the workspace");
    public static readonly LocaleText Wherever = "Account.Card.Wherever".AsLocale("Your worlds and inventory, wherever you play.");
    public static readonly LocaleText YourAccount = "Account.Card.YourAccount".AsLocale("Your account");
    public static readonly LocaleText SignedIn = "Account.Card.SignedIn".AsLocale("Signed in");
    public static readonly LocaleText CloudStorage = "Account.Card.CloudStorage".AsLocale("Cloud storage");
    public static readonly LocaleText Loading = "Account.Card.Loading".AsLocale("Loading…");
    public static readonly LocaleText LoadingStorage = "Account.Card.LoadingStorage".AsLocale("Loading storage…");
    public static readonly LocaleText CheckingStorage = "Account.Card.CheckingStorage".AsLocale("Checking storage…");
    public static readonly LocaleText GroupStorage = "Account.Card.GroupStorage".AsLocale("Group storage");
    public static readonly LocaleText SignOut = "Account.Card.SignOut".AsLocale("Sign out");

    public static readonly LocaleText WelcomeBack = "Account.Card.WelcomeBack".AsLocale("Welcome back");
    public static readonly LocaleText SignInToAccount = "Account.Card.SignInToAccount".AsLocale("Sign in to your Lumora account");
    public static readonly LocaleText KeepSignedIn = "Account.Card.KeepSignedIn".AsLocale("Keep me signed in");
    public static readonly LocaleText UseCode = "Account.Card.UseCode".AsLocale("Use 2FA code");
    public static readonly LocaleText HideCode = "Account.Card.HideCode".AsLocale("Hide 2FA code");
    public static readonly LocaleText Cancel = "Dialog.Cancel".AsLocale("Cancel");
    public static readonly LocaleText UsernameOrEmail = "Account.Card.UsernameOrEmail".AsLocale("Username or email");
    public static readonly LocaleText AuthCode = "Account.Card.AuthCode".AsLocale("Authentication code");
    public static readonly LocaleText Password = "Account.Card.Password".AsLocale("Password");
    public static readonly LocaleText SigningIn = "Account.Card.SigningIn".AsLocale("Signing in…");
    public static readonly LocaleText VerifyAndSignIn = "Account.Card.VerifyAndSignIn".AsLocale("Verify & sign in");

    public static readonly LocaleText Offline = "Account.Card.Offline".AsLocale("Offline");
    public static readonly LocaleText NoService = "Account.Card.NoService".AsLocale("No account service.");
    public static readonly LocaleText NeedBoth = "Account.Card.NeedBoth".AsLocale("Username and password are needed.");
    public static readonly LocaleText SigningInDots = "Account.Card.SigningInDots".AsLocale("Signing in...");
    public static readonly LocaleText EnterCode = "Account.Card.EnterCode".AsLocale("Enter your two-factor code.");
    public static readonly LocaleText SignInFailed = "Account.Card.SignInFailed".AsLocale("Sign in failed.");
    public static readonly LocaleText TryAgain = "Account.Card.TryAgain".AsLocale("Unable to sign in. Please try again.");
    public static readonly LocaleText SigningOut = "Account.Card.SigningOut".AsLocale("Signing out...");
    public static readonly LocaleText SignedOutLocally = "Account.Card.SignedOutLocally".AsLocale("Signed out locally.");
    public static readonly LocaleText Expired = "Account.Card.Expired".AsLocale("Saved sign-in expired.");
    public static readonly LocaleText Unreachable = "Account.Card.Unreachable".AsLocale("Could not reach the sign-in service.");
    public static readonly LocaleText ProfileFailed = "Account.Card.ProfileFailed".AsLocale("Could not load your profile.");

    public static readonly LocaleText StorageUnavailable = "Account.Card.StorageUnavailable".AsLocale("Storage unavailable");
    public static readonly LocaleText Unavailable = "Account.Card.Unavailable".AsLocale("Unavailable");
    public static readonly LocaleText CheckConnection = "Account.Card.CheckConnection".AsLocale("Check your connection");
    public static LocaleText UsedOf(string used, string limit) => "Account.Card.UsedOf".AsLocale("{0} of {1}", used, limit);
    public static readonly LocaleText NoStorage = "Account.Card.NoStorage".AsLocale("No storage available");
    public static readonly LocaleText StorageFull = "Account.Card.StorageFull".AsLocale("Storage full");
    public static LocaleText Free(string size) => "Account.Card.Free".AsLocale("{0} free", size);
    public static LocaleText GroupCount(int count)
        => "Account.Card.GroupCount".AsLocale("{0, plural, one {Group storage · # group} other {Group storage · # groups}}", count);
    public static LocaleText GroupNamed(string name) => "Account.Card.GroupNamed".AsLocale("Group storage · {0}", name);
}
