// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Localization;

namespace Lumora.Core.Components.Twitch;

public static class TwitchLocale
{
    public static readonly LocaleText Title = "TwitchChat.Title".AsLocale("Chat");
    public static readonly LocaleText NoChannel = "TwitchChat.Status.NoChannel".AsLocale("No channel");
    public static readonly LocaleText Idle = "TwitchChat.Status.Idle".AsLocale("Idle");
    public static readonly LocaleText Connecting = "TwitchChat.Status.Connecting".AsLocale("Connecting");
    public static readonly LocaleText Live = "TwitchChat.Status.Live".AsLocale("Live");
    public static readonly LocaleText Reconnecting = "TwitchChat.Status.Reconnecting".AsLocale("Reconnecting");
    public static LocaleText ReconnectingWhy(string reason) => "TwitchChat.Status.ReconnectingWhy".AsLocale("Reconnecting: {0}", reason);
    public static LocaleText Failed(string reason) => "TwitchChat.Status.Failed".AsLocale("Failed: {0}", reason);

    public static readonly LocaleText Cleared = "TwitchChat.Row.Cleared".AsLocale("Chat cleared");
    public static LocaleText ConnectedTo(string channel) => "TwitchChat.Row.Connected".AsLocale("Connected to twitch.tv/{0}", channel);
    public static LocaleText ConnectingTo(string channel) => "TwitchChat.Row.Connecting".AsLocale("Connecting to twitch.tv/{0}...", channel);
    public static readonly LocaleText Lost = "TwitchChat.Row.Lost".AsLocale("Connection lost, reconnecting...");

    // the chat keeps its state as these English words, comparisons read them
    public static LocaleText Shown(string? status)
    {
        if (status == null)
            return NoChannel;
        const string failed = "Failed: ";
        const string reconnecting = "Reconnecting: ";
        return status switch
        {
            "Idle" => Idle,
            "Connecting" => Connecting,
            "Live" => Live,
            "Reconnecting" => Reconnecting,
            _ when status.StartsWith(failed, StringComparison.Ordinal) => Failed(status.Substring(failed.Length)),
            _ when status.StartsWith(reconnecting, StringComparison.Ordinal) => ReconnectingWhy(status.Substring(reconnecting.Length)),
            _ => LocaleText.Plain(status),
        };
    }
}
