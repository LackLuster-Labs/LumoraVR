// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core.Social;

public static class SocialLocale
{
    public static readonly LocaleText NoAccount = "Social.Error.NoAccount".AsLocale("No account");
    public static readonly LocaleText NoSuchStatus = "Social.Error.NoSuchStatus".AsLocale("No such status");
    public static readonly LocaleText NothingToSend = "Social.Error.NothingToSend".AsLocale("Nothing to send");
    public static readonly LocaleText FriendsOnly = "Social.Error.FriendsOnly".AsLocale("You can only message your friends");
    public static readonly LocaleText UploadFailed = "Social.Error.UploadFailed".AsLocale("The recording did not go up");
    public static readonly LocaleText NoSuchRecording = "Social.Error.NoSuchRecording".AsLocale("No such recording");
    public static readonly LocaleText FetchFailed = "Social.Error.FetchFailed".AsLocale("The recording did not come down");
    public static readonly LocaleText Damaged = "Social.Error.Damaged".AsLocale("The recording came down damaged");
    public static readonly LocaleText NoMessage = "Social.Error.NoMessage".AsLocale("No message");
    public static readonly LocaleText SignedOut = "Social.Error.SignedOut".AsLocale("Not signed in");
    public static readonly LocaleText NoContentStore = "Social.Error.NoContentStore".AsLocale("No content store");
    public static readonly LocaleText NoVoice = "Social.Error.NoVoice".AsLocale("Voice messages aren't available");
}
