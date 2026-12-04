// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Social;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

internal static class NoticeTargets
{
    public static readonly Action SessionUsers = () => Show<SessionScreen>(session => session.ShowUsers());

    public static readonly Action Friends = () => Show<PeopleScreen>(people => people.ShowFriends());

    public static Action Chat(string accountId) => () => Show<PeopleScreen>(people => people.ShowPerson(accountId, PersonView.Chat));

    public static Action Person(string accountId) => () => Show<PeopleScreen>(people => people.ShowPerson(accountId));

    public static Action Join(ChatMessageInfo message, string title) => () => OnUserspace(() =>
        Find<PeopleScreen>()?.JoinFromNotice(message, why => Refused(title, why)));

    private static void Show<T>(Action<T> show) where T : DashboardScreen => OnUserspace(() =>
    {
        var local = UserspaceDashboard.LocalInstance;
        var dash = local?.Dashboard;
        var screen = Find<T>();
        if (local == null || local.IsDestroyed || dash == null || screen == null)
            return;
        if (!local.IsOpen.Value)
            local.Open();
        dash.SwitchTo(screen);
        show(screen);
    });

    private static T? Find<T>() where T : DashboardScreen
    {
        var dash = UserspaceDashboard.LocalInstance?.Dashboard;
        if (dash == null || dash.IsDestroyed)
            return null;
        foreach (var screen in dash.Screens)
        {
            if (screen is T found && !found.IsDestroyed)
                return found;
        }
        return null;
    }

    private static void OnUserspace(Action action)
    {
        // world cards can be clicked from a different world - xlinka
        var userspace = Engine.Current?.WorldManager?.UserspaceWorld;
        if (userspace == null || userspace.IsDestroyed)
            return;
        userspace.RunSynchronously(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                Logging.Logger.Error($"Notice: opening its target threw: {ex.Message}");
            }
        });
    }

    private static void Refused(string title, string why)
    {
        var focus = Engine.Current?.WorldManager?.FocusedWorld;
        if (focus == null || focus.IsDestroyed)
            return;
        focus.RunSynchronously(() => FavouriteNotice.ShowLocal(focus, null, title, why));
    }
}
