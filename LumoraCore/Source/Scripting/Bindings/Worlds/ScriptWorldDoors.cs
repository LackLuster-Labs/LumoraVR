// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Core.Components;
using Lumora.Core.Localization;
using Lumora.Core.Management;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// choose the route here, then join on a world thread through the normal world-opening services
// so account, age, access, ban and publication checks still apply - xlinka
internal static class ScriptWorldDoors
{
    public static readonly LocaleText NothingNamed = "Loom.Worlds.NothingNamed".AsLocale("give it a world link, a published world or a session");
    public static readonly LocaleText SeveralNamed = "Loom.Worlds.SeveralNamed".AsLocale(
        "give it one of a world link, a published world or a session, not several");
    public static readonly LocaleText LinkGone = "Loom.Worlds.LinkGone".AsLocale("the world link is gone");
    public static readonly LocaleText AlreadyJoining = "Loom.Worlds.AlreadyJoining".AsLocale("already joining a world");
    public static readonly LocaleText NoAddress = "Loom.Worlds.NoAddress".AsLocale("the link has no join address");
    public static readonly LocaleText FileElsewhere = "Loom.Worlds.FileElsewhere".AsLocale("the link's world file isn't on this machine");
    public static readonly LocaleText NoSession = "Loom.Worlds.NoSession".AsLocale("that session isn't listed for this account");
    public static readonly LocaleText SessionShut = "Loom.Worlds.SessionShut".AsLocale("that session is full or runs another version");
    public static readonly LocaleText DidNotOpen = "Loom.Worlds.DidNotOpen".AsLocale("the world didn't open");
    public static readonly LocaleText ClosedEarly = "Loom.Worlds.ClosedEarly".AsLocale("the world closed before it was ready");
    public static readonly LocaleText StillLoading = "Loom.Worlds.StillLoading".AsLocale("the world is still loading, Open Worlds lists it once it's in");

    private static readonly TimeSpan JoinWait = TimeSpan.FromSeconds(120);
    private static readonly TimeSpan LoadWait = TimeSpan.FromSeconds(300);
    private const int PollMs = 100;

    // FocusLater waits for a world opened outside the loading service to finish loading - xlinka
    private readonly record struct Arrival(World? World, WorldLoadingOperation? Joining, string? Refusal, bool FocusLater = false);

    // on the world thread inside the flow, everything read off the link happens here before anything goes async
    public static void Open(ScriptContext ctx, AwaitTicket<WorldOpened> ticket, WorldLink? link, string? publishedWorld, string? session, bool focus)
    {
        string published = publishedWorld?.Trim() ?? string.Empty;
        string sessionId = session?.Trim() ?? string.Empty;
        int named = (link != null ? 1 : 0) + (published.Length > 0 ? 1 : 0) + (sessionId.Length > 0 ? 1 : 0);
        if (named == 0)
        {
            Refuse(ticket, NothingNamed.Resolve());
            return;
        }
        if (named > 1)
        {
            Refuse(ticket, SeveralNamed.Resolve());
            return;
        }
        if (!ScriptWorlds.Chose(ctx, out var refusal))
        {
            Refuse(ticket, refusal);
            return;
        }
        if (ScriptWorlds.Manager(ctx) is not { } manager)
        {
            Refuse(ticket, ScriptWorlds.NotReady.Resolve());
            return;
        }

        Task<Arrival> going;
        if (link != null)
        {
            if (link.IsDestroyed || !ScriptReads.Visible(ctx, link))
            {
                Refuse(ticket, LinkGone.Resolve());
                return;
            }
            going = ThroughLink(manager, link, focus);
        }
        else if (published.Length > 0)
            going = Published(published, focus);
        else
            going = Session(manager, sessionId, focus);
        _ = Arrive(going, manager, focus, ticket);
    }

    private static Task<Arrival> ThroughLink(WorldManager manager, WorldLink link, bool focus)
    {
        string name = link.DisplayName.Value ?? string.Empty;
        switch (link.Kind.Value)
        {
            case WorldLinkKind.Session:
                if (Here(manager, link.SessionId.Value) is { } open)
                    return Task.FromResult(Focus(manager, open, focus));
                if (link.JoinUrl.Value is not { } url)
                    return Task.FromResult(new Arrival(null, null, NoAddress.Resolve()));
                return Task.FromResult(Join(manager, string.IsNullOrEmpty(name) ? url.Host : name, link.JoinAddresses(url), focus));
            case WorldLinkKind.SavedWorld:
                if (!link.SavedFileIsHere)
                    return Task.FromResult(new Arrival(null, null, FileElsewhere.Resolve()));
                var opened = manager.OpenSavedWorld(link.SavedWorldPath.Value, name, focus: focus);
                return Task.FromResult(opened != null ? new Arrival(opened, null, null) : new Arrival(null, null, DidNotOpen.Resolve()));
            case WorldLinkKind.PublishedWorld:
                return Published(link.PublishedWorldId.Value ?? string.Empty, focus);
            case WorldLinkKind.SavedItem:
                return SavedItem(link.ItemId.Value ?? string.Empty, link.ItemOwner.Value ?? string.Empty, link.ItemFolder.Value ?? string.Empty,
                    name, focus);
            default:
                return Task.FromResult(new Arrival(null, null, DidNotOpen.Resolve()));
        }
    }

    private static async Task<Arrival> Published(string worldId, bool focus)
    {
        var outcome = await PublishedWorldDoor.GoAsync(worldId, focus).ConfigureAwait(false);
        if (outcome.Way == PublishedWorldDoor.Way.Refused)
            return new Arrival(null, null, PublishedWorldWords.Problem(outcome.Code, outcome.Message));
        // the loading service hands back nothing when another join beat this one to it
        if (outcome.World == null && outcome.Joining == null)
            return new Arrival(null, null, outcome.Way is PublishedWorldDoor.Way.Joined or PublishedWorldDoor.Way.JoinedFriend
                ? AlreadyJoining.Resolve() : DidNotOpen.Resolve());
        return new Arrival(outcome.World, outcome.Joining, null);
    }

    private static async Task<Arrival> SavedItem(string item, string owner, string folder, string name, bool focus)
    {
        var (world, refused) = await SavedWorldLink.OpenWorldAsync(item, owner, folder, name, focus: focus).ConfigureAwait(false);
        return world != null ? new Arrival(world, null, null) : new Arrival(null, null, refused ?? DidNotOpen.Resolve());
    }

    // already open here is a focus, otherwise the directory or this networks list has to know it, same lookup as a
    // friends join
    private static async Task<Arrival> Session(WorldManager manager, string sessionId, bool focus)
    {
        if (Here(manager, sessionId) is { } open)
            return Focus(manager, open, focus);
        if (manager.UserspaceWorld is not { IsDestroyed: false } userspace)
            return new Arrival(null, null, ScriptWorlds.NotReady.Resolve());
        var browser = await PublishedWorldDoor.BrowserAsync(userspace).ConfigureAwait(false);
        var entry = browser == null ? null : await browser.FindSessionAsync(sessionId).ConfigureAwait(false);
        if (entry == null)
            return new Arrival(null, null, NoSession.Resolve());
        if (!PublishedWorldDoor.Joinable(entry))
            return new Arrival(null, null, SessionShut.Resolve());
        string name = string.IsNullOrEmpty(entry.Name) ? entry.JoinUrl!.Host : entry.Name;
        return await OnWorld(userspace, () => Here(manager, sessionId) is { } landed ? Focus(manager, landed, focus)
            : Join(manager, name, entry.AllJoinUrls, focus, entry.ListedWorldId)).ConfigureAwait(false);
    }

    private static World? Here(WorldManager manager, string? sessionId)
    {
        if (string.IsNullOrEmpty(sessionId) || sessionId == "Unknown")
            return null;
        foreach (var world in manager.Worlds)
        {
            if (world is { IsDestroyed: false } && string.Equals(world.SessionID?.Value, sessionId, StringComparison.OrdinalIgnoreCase))
                return world;
        }
        return null;
    }

    private static Arrival Focus(WorldManager manager, World world, bool focus)
    {
        if (focus)
            manager.FocusWorld(world);
        return new Arrival(world, null, null);
    }

    // one join at a time, same as the dash and the orb. the loading service does the email check for every join
    // listedWorldId only for an entry the directory listed, a link's own addresses never carry one
    private static Arrival Join(WorldManager manager, string name, IReadOnlyList<Uri> addresses, bool focus, string? listedWorldId = null)
    {
        if (addresses.Count == 0)
            return new Arrival(null, null, NoAddress.Resolve());
        var loader = Engine.Current?.WorldLoadingService;
        if (loader != null)
        {
            if (loader.IsLoading)
                return new Arrival(null, null, AlreadyJoining.Resolve());
            var joining = loader.JoinSessionAsync(name, addresses, focusWhenReady: focus, listedWorldId: listedWorldId);
            return joining != null ? new Arrival(null, joining, null) : new Arrival(null, null, AlreadyJoining.Resolve());
        }
        if (AccountEmail.JoinsHeld)
            return new Arrival(null, null, EmailJoinGate.Refusal);
        var world = manager.JoinSession(name, addresses[0]);
        return world != null ? new Arrival(world, null, null, FocusLater: focus) : new Arrival(null, null, DidNotOpen.Resolve());
    }

    private static async Task Arrive(Task<Arrival> going, WorldManager manager, bool focus, AwaitTicket<WorldOpened> ticket)
    {
        string? refusal;
        World? world = null;
        try
        {
            var arrival = await going.ConfigureAwait(false);
            refusal = arrival.Refusal;
            if (refusal == null && arrival.Joining is { } joining)
                (world, refusal) = await Joined(joining, ticket.Cancelled).ConfigureAwait(false);
            else if (refusal == null)
                world = arrival.World;
            if (refusal == null && world != null)
                refusal = await Running(world, ticket.Cancelled).ConfigureAwait(false);
            if (refusal == null && world != null && arrival.FocusLater)
                manager.FocusWorld(world);
            if (refusal == null && world != null && !focus)
                Behind(manager, world);
        }
        catch (OperationCanceledException)
        {
            ticket.Abandon();
            return;
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"Loom: Open World stopped part way: {ex.Message}");
            refusal = DidNotOpen.Resolve();
        }
        if (ticket.Cancelled.IsCancellationRequested)
        {
            ticket.Abandon();
            return;
        }
        if (refusal == null && ScriptWorld.Of(world) is { } handle)
            ticket.Answer("opened", new WorldOpened(handle, string.Empty));
        else
            Refuse(ticket, refusal ?? DidNotOpen.Resolve());
    }

    // a held join is the email check, its status line is the reason the loading panel shows too
    private static async Task<(World?, string?)> Joined(WorldLoadingOperation joining, CancellationToken stop)
    {
        var until = DateTime.UtcNow + JoinWait;
        while (DateTime.UtcNow < until)
        {
            stop.ThrowIfCancellationRequested();
            if (joining.IsHeld)
                return (null, joining.StatusMessage ?? EmailJoinGate.Refusal);
            if (joining.IsFailed)
                return (null, joining.ErrorMessage ?? DidNotOpen.Resolve());
            if (joining.IsCancelled)
                return (null, DidNotOpen.Resolve());
            if (joining.IsComplete)
                return joining.World != null ? (joining.World, null) : (null, DidNotOpen.Resolve());
            await Task.Delay(PollMs, stop).ConfigureAwait(false);
        }
        return (null, DidNotOpen.Resolve());
    }

    private static async Task<string?> Running(World world, CancellationToken stop)
    {
        var until = DateTime.UtcNow + LoadWait;
        while (DateTime.UtcNow < until)
        {
            stop.ThrowIfCancellationRequested();
            if (world.IsDestroyed || world.State is World.WorldState.Destroyed)
                return ClosedEarly.Resolve();
            if (world.State == World.WorldState.Failed)
                return string.IsNullOrWhiteSpace(world.InitializationFailureReason)
                    ? DidNotOpen.Resolve() : Security.Integrity.BuildRefusals.Localize(world.InitializationFailureReason);
            if (world.State == World.WorldState.Running && !world.IsSessionStartPending)
                return null;
            await Task.Delay(PollMs, stop).ConfigureAwait(false);
        }
        return StillLoading.Resolve();
    }

    // a world opened behind turns up with its person marked present, the host sets that on join, and nobody ever
    // switched away from it to say otherwise. without this the first switch to it would fire no focus event at all
    private static void Behind(WorldManager manager, World world)
        => world.RunSynchronously(() =>
        {
            if (world.LocalUser is { IsDestroyed: false } person && person.IsPresent.Value
                && !ReferenceEquals(world, manager.FocusedWorld) && !ReferenceEquals(world, manager.PendingFocusWorld))
                person.IsPresent.Value = false;
        });

    private static void Refuse(AwaitTicket<WorldOpened> ticket, string refusal)
        => ticket.Answer("failed", new WorldOpened(null, refusal));

    private static Task<Arrival> OnWorld(World world, Func<Arrival> act)
    {
        var done = new TaskCompletionSource<Arrival>(TaskCreationOptions.RunContinuationsAsynchronously);
        world.RunSynchronously(() =>
        {
            try
            {
                done.TrySetResult(act());
            }
            catch (Exception ex)
            {
                done.TrySetException(ex);
            }
        });
        return done.Task;
    }
}
