// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Diagnostics;
using System.Net;
using System.Threading;
using Lumora.Core.Components.Network;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.WorldBrowsing;

// the one place both world browsers read from. plain reads are snapshots that never block, the async calls finish
// off the update thread and bump Revision when they land, so a screen redraws when Revision moves -xlinka
public static partial class WorldDirectory
{
    private static int _revision;
    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private static long _polledAt = -100_000;
    private static long _sessionSignature;
    private static string? _account;

    // raised off the update thread, mark the screen dirty and redraw on its own update
    public static event Action? Changed;

    public static int Revision
    {
        get
        {
            Poll();
            return Volatile.Read(ref _revision);
        }
    }

    public static bool SignedIn => !string.IsNullOrEmpty(Client?.AccountUserId);

    public static bool DirectoryReachable => Browser() is { } browser && browser.IsScanning.Value && !browser.BackendUnreachable;

    internal static LumoraClient? Client => Engine.Current?.CDNClient;

    internal static SessionBrowser? Browser() => Engine.Current?.WorldManager?.UserspaceWorld?.RootSlot?.GetComponent<SessionBrowser>();

    // starts the shared session list if nothing has yet, and the account's lists and recents
    public static void Wake()
    {
        var browser = Browser();
        if (browser == null || !browser.IsScanning.Value)
            PublishedWorldDoor.WakeBrowser();
        CheckAccount();
        EnsureLists();
        EnsureRecents();
    }

    public static void Refresh()
    {
        Browser()?.RequestRefresh();
        FriendLookups.Clear();
        CheckAccount();
        if (SignedIn)
        {
            _ = LoadListsAsync();
            _ = LoadRecentsAsync();
        }
        MeasureRegions();
        Bump();
    }

    internal static void Bump()
    {
        Interlocked.Increment(ref _revision);
        try
        {
            Changed?.Invoke();
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"WorldDirectory: a change listener failed - {ex.Message}");
        }
    }

    // a sign-in change drops everything that belongs to the old account
    internal static void OnAccountChanged()
    {
        _account = Client?.AccountUserId;
        ForgetAccount();
        Bump();
    }

    private static void CheckAccount()
    {
        var account = Client?.AccountUserId;
        if (string.Equals(account, _account, StringComparison.Ordinal))
            return;
        _account = account;
        ForgetAccount();
        Bump();
    }

    private static void ForgetAccount()
    {
        ForgetLists();
        ForgetRecents();
        ForgetRecords();
        ForgetSaves();
    }

    // at most four times a second, the live list and the account are checked for changes nobody announced
    private static void Poll()
    {
        long now = Clock.ElapsedMilliseconds;
        if (now - Interlocked.Read(ref _polledAt) < 250)
            return;
        Interlocked.Exchange(ref _polledAt, now);
        CheckAccount();
        long signature = SessionSignature();
        if (Interlocked.Exchange(ref _sessionSignature, signature) != signature)
            Bump();
    }

    // service refusal code, else one from the status, else unreachable
    internal static string CodeOf(ApiResponse response)
    {
        if (!string.IsNullOrEmpty(response.Error))
            return response.Error!;
        return response.Status switch
        {
            HttpStatusCode.NotFound => "not-found",
            HttpStatusCode.Gone => "removed",
            HttpStatusCode.Unauthorized => "signed-out",
            HttpStatusCode.Forbidden => "forbidden",
            _ => "unreachable",
        };
    }
}
