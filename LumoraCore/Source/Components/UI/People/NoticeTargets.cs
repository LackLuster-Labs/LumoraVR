// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Social;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

internal static class NoticeTargets
{
    public static readonly Action SessionUsers = () => Show<SessionScreen>(session => session.ShowUsers(),
        menu => menu.OpenSocial(QuickMenu.SocialSection.Here));

    public static readonly Action Friends = () => Show<PeopleScreen>(people => people.ShowFriends(),
        menu => menu.OpenSocial(QuickMenu.SocialSection.Friends));

    public static readonly Action Requests = () => Show<PeopleScreen>(people => people.ShowRequests(),
        menu => menu.OpenSocial(QuickMenu.SocialSection.Requests));

    public static readonly Action Devices = () => Show<SettingsScreen>(settings => settings.OpenPage("devices"),
        menu =>
        {
            menu.OpenBig(QuickMenu.BigTab.Settings);
            Find<SettingsScreen>()?.OpenPage("devices");
        });

    public static Action Chat(string accountId) => () => Show<PeopleScreen>(people => people.ShowPerson(accountId, PersonView.Chat),
        menu => menu.OpenChat(accountId));

    public static Action Person(string accountId) => () => Show<PeopleScreen>(people => people.ShowPerson(accountId),
        menu => menu.OpenPerson(accountId));

    public static Action Join(ChatMessageInfo message, string title) => () => OnUserspace(() =>
        Find<PeopleScreen>()?.JoinFromNotice(message, why => Refused(title, why)));

    // the ask can already be answered elsewhere while the card is up
    public static Action Answer(string key, bool letIn) => () => OnUserspace(() =>
    {
        if (letIn ? !JoinAskDesk.Current.LetIn(key) : !JoinAskDesk.Current.NotNow(key))
            Refused(JoinAskLocale.Over.Resolve(), JoinAskLocale.OverText.Resolve());
    });

    private static void Show<T>(Action<T> show, Action<QuickMenu> simple) where T : DashboardScreen => OnUserspace(() =>
    {
        var local = UserspaceDashboard.LocalInstance;
        var dash = local?.Dashboard;
        var screen = Find<T>();
        if (local == null || local.IsDestroyed || dash == null || screen == null)
            return;
        if (!local.IsOpen.Value)
            local.Open();
        if (dash is { Simple: true, Quick: { } menu })
        {
            simple(menu);
            return;
        }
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
