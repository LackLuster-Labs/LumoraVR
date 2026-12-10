// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components.Network;
using Lumora.Core.Localization;
using Lumora.Core.Management;

namespace Lumora.Core.Components.UI.Worlds;

internal enum JoinStage
{
    Idle,
    Joining,
    Waiting,
    Failed,
}

// the one join path both menus press. it reads the loader, so a join started by an orb, a portal, an invite or a
// friend's row shows here too and cancels the same way. a failure stays until it is dismissed or another join starts.
// waiting for a place watches the listing and joins the moment it shows room, nobody holds a place in line for you,
// a real first-come line needs the host to keep one -xlinka
internal static class JoinFlow
{
    private const float WaitCheckSeconds = 2f;
    // a failure older than this is history, the screens stop showing it
    private static readonly TimeSpan FailureShown = TimeSpan.FromMinutes(2);

    private static readonly LocaleText StageReach = "Worlds.Joining.Reach".AsLocale("Reaching the host");
    private static readonly LocaleText StageAsk = "Worlds.Joining.Ask".AsLocale("Asking to come in");
    private static readonly LocaleText StageDownload = "Worlds.Joining.Download".AsLocale("Downloading the world");
    private static readonly LocaleText StageSetup = "Worlds.Joining.Setup".AsLocale("Setting up");
    private static readonly LocaleText StageArrive = "Worlds.Joining.Arrive".AsLocale("Arriving");
    private static readonly LocaleText StageWaiting = "Worlds.Joining.Waiting".AsLocale("Waiting for a place to open");

    public static event Action? Changed;

    private static WorldLoadingService? _hooked;
    private static WorldLoadingOperation? _shownFailure;
    private static DateTime _failedAt;
    private static bool _dismissed;

    private static SessionListEntry? _waitingFor;
    private static int _waitTicket;
    // the join a wait started, a full refusal for it goes back to waiting
    private static WorldLoadingOperation? _waitJoin;

    // the last join pressed here, so a failure can offer the same one again
    private static WorldLoadingOperation? _lastJoin;
    private static SessionListEntry? _lastEntry;

    private static WorldLoadingService? Loader => Engine.Current?.WorldLoadingService;

    public static JoinStage Stage
    {
        get
        {
            Hook();
            var loader = Loader;
            if (loader != null && loader.IsLoading)
                return JoinStage.Joining;
            if (_waitingFor != null)
                return JoinStage.Waiting;
            return Failure != null ? JoinStage.Failed : JoinStage.Idle;
        }
    }

    // the session the wait is for, else the loading one's name lives on Current
    public static SessionListEntry? WaitingFor => _waitingFor;

    public static WorldLoadingOperation? Current
    {
        get
        {
            var loader = Loader;
            return loader != null && loader.IsLoading ? loader.CurrentOperation : null;
        }
    }

    public static string WorldName => Current?.WorldName ?? _waitingFor?.Name ?? Failure?.WorldName ?? string.Empty;

    public static float Progress => Current?.Progress ?? 0f;

    // the session the shown failure was a join of, when it was pressed here, for Try again and Wait for a place
    public static SessionListEntry? FailedTarget
    {
        get
        {
            var failed = Loader?.LastFailed;
            return failed != null && ReferenceEquals(failed, _lastJoin) ? _lastEntry : null;
        }
    }

    public static string StageText
    {
        get
        {
            var operation = Current;
            if (operation == null)
                return _waitingFor != null ? StageWaiting.Resolve() : string.Empty;
            return (operation.Phase switch
            {
                WorldLoadingPhase.Connecting => StageReach,
                WorldLoadingPhase.WaitingForJoinGrant => StageAsk,
                WorldLoadingPhase.DownloadingWorldData => StageDownload,
                WorldLoadingPhase.InitializingWorld => StageSetup,
                _ => StageArrive,
            }).Resolve();
        }
    }

    public static JoinFailure? Failure
    {
        get
        {
            var failed = Loader?.LastFailed;
            if (failed == null || _dismissed && ReferenceEquals(failed, _shownFailure))
                return null;
            if (!ReferenceEquals(failed, _shownFailure))
            {
                _shownFailure = failed;
                _failedAt = Loader!.LastFailedAt;
                _dismissed = false;
            }
            if (DateTime.UtcNow - _failedAt > FailureShown)
                return null;
            return JoinFailure.From(failed);
        }
    }

    // false when another join is already loading, the caller says so
    public static bool Join(SessionListEntry entry)
    {
        if (entry?.JoinUrl == null)
            return false;
        Hook();
        var loader = Loader;
        string name = string.IsNullOrEmpty(entry.Name) ? entry.JoinUrl.Host : entry.Name;
        if (loader == null)
        {
            var manager = Engine.Current?.WorldManager;
            if (manager == null)
                return false;
            ushort port = entry.JoinUrl.Port > 0 ? (ushort)entry.JoinUrl.Port : (ushort)0;
            var world = manager.JoinSession(name, entry.JoinUrl.Host, port);
            if (world != null)
                manager.SwitchToWorld(world);
            return world != null;
        }
        if (loader.IsLoading)
            return false;
        Dismiss();
        // focus only after Running so failed or partial joins cannot leave the view on an unusable world - xlinka
        var operation = loader.JoinSessionAsync(name, entry.AllJoinUrls, focusWhenReady: true, listedWorldId: entry.ListedWorldId);
        if (operation != null)
        {
            _lastJoin = operation;
            _lastEntry = entry;
        }
        if (_waitingFor != null && string.Equals(_waitingFor.SessionId, entry.SessionId, StringComparison.OrdinalIgnoreCase))
            _waitJoin = operation;
        else
            StopWaiting();
        Raise();
        return operation != null;
    }

    public static void Cancel()
    {
        StopWaiting();
        Loader?.CancelCurrentOperation();
        Raise();
    }

    public static void Dismiss()
    {
        if (_shownFailure != null || Loader?.LastFailed != null)
        {
            _shownFailure = Loader?.LastFailed;
            _dismissed = true;
        }
        Raise();
    }

    // joins the moment the listing shows room. a session that leaves the listing ends the wait
    public static bool WaitForSpace(SessionListEntry entry)
    {
        if (entry == null || string.IsNullOrEmpty(entry.SessionId))
            return false;
        Hook();
        Dismiss();
        _waitingFor = entry;
        _waitJoin = null;
        int ticket = ++_waitTicket;
        Schedule(ticket);
        Raise();
        return true;
    }

    public static bool IsWaitingFor(string? sessionId)
        => _waitingFor != null && sessionId != null && string.Equals(_waitingFor.SessionId, sessionId, StringComparison.OrdinalIgnoreCase);

    private static void StopWaiting()
    {
        _waitingFor = null;
        _waitJoin = null;
        _waitTicket++;
    }

    private static void Schedule(int ticket)
    {
        var userspace = Engine.Current?.WorldManager?.UserspaceWorld;
        if (userspace == null || userspace.IsDisposed)
            return;
        userspace.RunInSeconds(WaitCheckSeconds, () => CheckWait(ticket));
    }

    private static void CheckWait(int ticket)
    {
        if (ticket != _waitTicket || _waitingFor == null)
            return;
        var loader = Loader;
        if (loader != null && loader.IsLoading)
        {
            Schedule(ticket);
            return;
        }
        var browser = Engine.Current?.WorldManager?.UserspaceWorld?.RootSlot?.GetComponent<SessionBrowser>();
        var listed = browser?.GetSession(_waitingFor.SessionId);
        if (browser != null && listed == null && browser.DirectoryAnswered)
        {
            // gone from every list, nothing left to wait for
            StopWaiting();
            Raise();
            return;
        }
        if (listed != null)
            _waitingFor = listed;
        if (listed != null && listed.HasSpace && listed.JoinUrl != null)
        {
            Join(listed);
            Schedule(ticket);
            return;
        }
        Raise();
        Schedule(ticket);
    }

    private static void Hook()
    {
        var loader = Loader;
        if (loader == null || ReferenceEquals(loader, _hooked))
            return;
        if (_hooked != null)
        {
            _hooked.OnLoadingProgress -= OnLoader;
            _hooked.OnLoadingComplete -= OnComplete;
            _hooked.OnLoadingFailed -= OnFailed;
            _hooked.OnLoadingStarted -= OnLoader;
        }
        loader.OnLoadingProgress += OnLoader;
        loader.OnLoadingComplete += OnComplete;
        loader.OnLoadingFailed += OnFailed;
        loader.OnLoadingStarted += OnLoader;
        _hooked = loader;
    }

    private static void OnLoader(WorldLoadingOperation operation) => Raise();

    private static void OnComplete(WorldLoadingOperation operation)
    {
        if (ReferenceEquals(operation, _waitJoin))
            StopWaiting();
        Raise();
    }

    // a wait's own join refused for being full goes back to waiting, anything else ends the wait
    private static void OnFailed(WorldLoadingOperation operation)
    {
        if (_waitingFor != null && ReferenceEquals(operation, _waitJoin))
        {
            var failure = JoinFailure.From(operation);
            _waitJoin = null;
            if (failure.Problem == JoinProblem.Full)
            {
                _shownFailure = operation;
                _dismissed = true;
            }
            else
                StopWaiting();
        }
        Raise();
    }

    // loader events land on its own task, the screens read on their world's update so only a flag moves here
    private static void Raise()
    {
        var userspace = Engine.Current?.WorldManager?.UserspaceWorld;
        if (userspace == null || userspace.IsDisposed)
        {
            Changed?.Invoke();
            return;
        }
        userspace.RunSynchronously(() => Changed?.Invoke());
    }
}
