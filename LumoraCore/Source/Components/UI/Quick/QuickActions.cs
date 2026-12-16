// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Components.Chat;
using Lumora.Core.Localization;
using Lumora.Core.Management;
using Lumora.Core.Social;

namespace Lumora.Core.Components.UI;

// quick menu presses only ever reach screens and actions the big dash already has - xlinka
internal static class QuickActions
{
    private static WorldManager? Manager => Engine.Current?.WorldManager;

    private static World? FocusedWorld
    {
        get
        {
            var world = Manager?.FocusedWorld;
            return world != null && !world.IsDestroyed && !world.IsUserspace ? world : null;
        }
    }

    public static T? Screen<T>(Dashboard? dash) where T : DashboardScreen
    {
        if (dash == null)
            return null;
        foreach (var screen in dash.Screens)
        {
            if (screen is T found)
                return found;
        }
        return null;
    }

    public static bool Open<T>(Dashboard? dash, Action<T>? then = null) where T : DashboardScreen
    {
        var screen = Screen<T>(dash);
        if (dash == null || screen == null)
            return false;
        dash.SwitchTo(screen);
        then?.Invoke(screen);
        return true;
    }

    private static bool Big(Dashboard? dash, Action<QuickMenu> go)
    {
        if (dash is not { Simple: true, Quick: { } menu })
            return false;
        go(menu);
        return true;
    }

    public static bool Worlds(Dashboard? dash) => Big(dash, menu => menu.OpenBig(QuickMenu.BigTab.Worlds));

    public static bool Avatars(Dashboard? dash) => Big(dash, menu => menu.OpenBig(QuickMenu.BigTab.Avatars));

    public static bool Inventory(Dashboard? dash) => Open<InventoryScreen>(dash, inventory => inventory.ShowEverything());

    public static bool Friends(Dashboard? dash) => Big(dash, menu => menu.OpenSocial(QuickMenu.SocialSection.Friends));

    public static bool Groups(Dashboard? dash) => Open<GroupsScreen>(dash);

    public static bool Requests(Dashboard? dash) => Big(dash, menu => menu.OpenSocial(QuickMenu.SocialSection.Requests));

    public static bool Blocked(Dashboard? dash) => Big(dash, menu => menu.OpenSocial(QuickMenu.SocialSection.Blocked));

    public static bool Messages(Dashboard? dash)
    {
        var social = Engine.Current?.Social;
        string? unread = null;
        if (social is { IsReady: true })
        {
            foreach (var friend in social.Friends)
            {
                if (social.UnreadFrom(friend.UserId) > 0)
                {
                    unread = friend.UserId;
                    break;
                }
            }
        }
        return unread == null ? Big(dash, menu => menu.OpenSocial(QuickMenu.SocialSection.Messages)) : Chat(dash, unread);
    }

    public static bool Chat(Dashboard? dash, string accountId) => Big(dash, menu => menu.OpenChat(accountId));

    public static bool Person(Dashboard? dash, string accountId) => Big(dash, menu => menu.OpenPerson(accountId));

    public static bool Report(Dashboard? dash, string accountId)
    {
        var people = Screen<PeopleScreen>(dash);
        people?.ShowPerson(accountId, PersonView.Report);
        return people != null;
    }

    public static bool Session(Dashboard? dash) => Open<SessionScreen>(dash);

    public static bool Invite(Dashboard? dash) => Open<SessionScreen>(dash, session => session.OpenInvites());

    public static bool PeopleHere(Dashboard? dash) => Big(dash, menu => menu.OpenSocial(QuickMenu.SocialSection.Here));

    public static bool Settings(Dashboard? dash) => Open<SettingsScreen>(dash);

    public static bool Exit(Dashboard? dash)
    {
        var exit = Screen<ExitScreen>(dash);
        if (dash == null || exit == null)
            return false;
        dash.SwitchTo(exit);
        return true;
    }

    // the favourite home while it is open, else the built-in one
    public static World? HomeWorld
    {
        get
        {
            var favourite = FavouriteHome.Current;
            if (favourite != null && !favourite.IsDestroyed)
                return favourite;
            var home = Manager?.GetWorldByName("LocalHome");
            return home != null && !home.IsDestroyed ? home : null;
        }
    }

    public static bool AtHome => HomeWorld is { } home && ReferenceEquals(home, Manager?.FocusedWorld);

    public static bool GoHome()
    {
        var home = HomeWorld;
        var manager = Manager;
        if (home == null || manager == null)
            return false;
        manager.FocusWorld(home);
        return true;
    }

    public static bool CanRespawn => FocusedWorld?.LocalUser != null;

    public static bool Respawn()
    {
        var world = FocusedWorld;
        if (world?.LocalUser == null)
            return false;
        world.RunSynchronously(world.RequestLocalRespawn);
        return true;
    }

    // the clipboard into the world you're in, the same paste and the same refusals as the dash's own Paste. no
    // clipboard bridge on this build and it isn't offered at all
    public static bool PasteOffered => Lumora.Core.Components.Import.ImportHandlers.Clipboard != null;

    public static string? PasteUnavailable => PasteWidgetPreset.Why(FocusedWorld);

    public static bool Paste()
    {
        if (PasteUnavailable != null)
            return false;
        PasteWidgetPreset.Run();
        return true;
    }

    private static CameraDirector? Director => CameraDirector.Local is { IsDestroyed: false } director ? director : null;

    public static bool CameraActive => Director is { Active: true };

    public static bool CameraShown => CameraActive && CameraPanel.IsOpen;

    public static string? CameraUnavailable
    {
        get
        {
            if (Director == null)
                return WidgetLocale.NoWorld.Resolve();
            if (Director.Active)
                return null;
            var world = FocusedWorld;
            if (world?.RootSlot == null)
                return WidgetLocale.NoWorld.Resolve();
            if (!world.AllowsItemSpawning
                || world.DataModelPermissions?.AllowsDomain(world.LocalUser, DataModelPermissionDomain.Spawn) == false)
                return WidgetLocale.SpawningOff.Resolve();
            return null;
        }
    }

    public static bool ToggleCamera()
    {
        var director = Director;
        if (director == null || (!director.Active && CameraUnavailable != null))
            return false;
        if (!director.Active)
        {
            director.Active = true;
            CameraPanel.Open();
        }
        else if (!CameraPanel.IsOpen)
        {
            CameraPanel.Open();
        }
        else
        {
            director.Active = false;
            CameraPanel.Remove();
        }
        return true;
    }

    // a missing Photos folder leaves the inventory at the top, nothing gets made for it
    public static bool Photos(Dashboard? dash)
    {
        if (!Inventory(dash))
            return false;
        string? account = InventorySync.Account;
        var world = dash?.World;
        if (account == null || world == null)
            return true;
        _ = System.Threading.Tasks.Task.Run(async () =>
        {
            try
            {
                var listing = await Lumora.Core.Inventory.ListAsync(Lumora.Core.Inventory.Root).ConfigureAwait(false);
                foreach (var entry in listing.Entries)
                {
                    if (!entry.IsFolder || entry.IsLink
                        || !string.Equals(entry.Name, Lumora.Core.Photos.PhotoPrint.PhotosFolder, StringComparison.OrdinalIgnoreCase))
                        continue;
                    world.RunSynchronously(() => Lumora.Core.Inventory.RequestOpen(
                        new InventoryOpenRequest(account, string.Empty, "folder", entry.Id, entry.Name)));
                    return;
                }
            }
            catch (Exception ex)
            {
                Logging.Logger.Warn($"QuickMenu: photos folder lookup failed: {ex.Message}");
            }
        });
        return true;
    }

    // FULL-BODY CALIBRATION, the desk card's own steps

    public static bool Calibrating => FocusedWorld is { } world && TrackerCalibration.FindActive(world) != null;

    // a running one can always be cancelled, starting needs a world and trackers
    public static string? CalibrationUnavailable
    {
        get
        {
            var world = FocusedWorld;
            if (world == null)
                return WidgetLocale.NoWorld.Resolve();
            if (TrackerCalibration.FindActive(world) != null)
                return null;
            return TrackerCalibration.TrackersReady(out var reason) ? null : reason;
        }
    }

    // runs on the focused world's update, done gets the refusal or null back on ui's, the dash goes once it starts
    public static bool ToggleCalibration(World? ui, Action<string?>? done = null)
    {
        var world = FocusedWorld;
        if (world == null)
            return false;
        world.RunSynchronously(() =>
        {
            string? failure = null;
            bool started = false;
            try
            {
                if (world.IsDisposed)
                    return;
                var active = TrackerCalibration.FindActive(world);
                if (active != null)
                    active.Cancel();
                else if (!TrackerCalibration.TryBeginForLocalUser(world, out var reason))
                    failure = reason;
                else
                    started = true;
            }
            catch (Exception ex)
            {
                Logging.Logger.Warn($"Tracker calibration failed: {ex.GetType().Name}");
                failure = "Settings.Tracking.Calibration.Failed".AsLocale("Calibration could not start. Try again.").Resolve();
            }
            finally
            {
                ui?.RunSynchronously(() =>
                {
                    done?.Invoke(failure);
                    if (started)
                        UserspaceDashboard.LocalInstance?.Close();
                });
            }
        });
        return true;
    }

    public static bool ChatHere()
    {
        if (FocusedWorld == null)
            return false;
        WorldChatPanel.Open();
        UserspaceDashboard.LocalInstance?.Close();
        return true;
    }

    public static bool CanLeave(World? world) => world != null && !world.IsDestroyed && !WorldManager.IsLocalHome(world)
        && !ReferenceEquals(world, FavouriteHome.Current);

    // confirm, fallback world and focus hand-off stay the Worlds screen's job
    public static bool Leave(Dashboard? dash)
    {
        var world = FocusedWorld;
        var worlds = Screen<WorldsScreen>(dash);
        if (!CanLeave(world) || worlds == null)
            return false;
        worlds.CloseWorld(world!);
        return true;
    }

    public static void CloseDash() => UserspaceDashboard.LocalInstance?.Close();
}
