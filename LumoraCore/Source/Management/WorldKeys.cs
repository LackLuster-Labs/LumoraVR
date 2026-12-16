// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Components.UI;
using Lumora.Core.Input.Actions;

namespace Lumora.Core.Management;

internal static class WorldKeys
{
    private static readonly List<World> Open = new();

    public static void Step(InputBindingMap? actions)
    {
        var menu = actions?.Menu;
        if (menu == null)
            return;
        bool leave = menu.LeaveWorld.Pressed;
        // ctrl + shift + tab makes ctrl + tab as well, back wins
        int step = menu.PreviousWorld.Pressed ? -1 : menu.NextWorld.Pressed ? 1 : 0;
        if (!leave && step == 0)
            return;
        var manager = Engine.Current?.WorldManager;
        var userspace = manager?.UserspaceWorld;
        if (manager == null || userspace == null || userspace.IsDestroyed)
            return;
        userspace.RunSynchronously(() =>
        {
            if (leave)
                Leave(manager);
            else
                Cycle(manager, step);
        });
    }

    // the order the dash lists them, wrapping round
    private static void Cycle(WorldManager manager, int step)
    {
        Open.Clear();
        foreach (var world in manager.Worlds)
        {
            if (world != null && !world.IsDestroyed && !ReferenceEquals(world, manager.UserspaceWorld)
                && world.Focus is not (World.WorldFocus.Overlay or World.WorldFocus.PrivateOverlay)
                && world.State == World.WorldState.Running)
                Open.Add(world);
        }
        int at = Open.IndexOf(manager.FocusedWorld);
        World? target = Open.Count == 0 || (at >= 0 && Open.Count < 2) ? null
            : Open[at < 0 ? 0 : ((at + step) % Open.Count + Open.Count) % Open.Count];
        Open.Clear();
        if (target != null)
            manager.SwitchToWorld(target);
    }

    // a guest has nothing to lose so it goes at once, that's the panic button
    // a hosted world with people in it or unsaved work gets the dash's close confirm, home gets Exit
    private static void Leave(WorldManager manager)
    {
        var world = manager.FocusedWorld;
        if (world == null || world.IsDestroyed)
            return;
        if (WorldManager.IsLocalHome(world))
        {
            ShowOnDash<ExitScreen>(null);
            return;
        }
        if (!world.IsAuthority || (world.UserCount <= 1 && !world.HasUnsavedChanges()))
        {
            manager.LeaveWorld(world);
            return;
        }
        ShowOnDash<WorldsScreen>(screen => screen.CloseWorld(world));
    }

    private static void ShowOnDash<T>(Action<T>? then) where T : DashboardScreen
    {
        var dash = UserspaceDashboard.LocalInstance;
        if (dash == null || dash.IsDestroyed || dash.Dashboard is not { IsDestroyed: false } board)
            return;
        foreach (var screen in board.Screens)
        {
            if (screen is not T found)
                continue;
            if (!dash.IsOpen.Value)
                dash.Open();
            // the close question opens on its own, the simple menu has no worlds list to put it over
            if (!board.Simple || found is not WorldsScreen)
                board.SwitchTo(found);
            then?.Invoke(found);
            return;
        }
    }
}
