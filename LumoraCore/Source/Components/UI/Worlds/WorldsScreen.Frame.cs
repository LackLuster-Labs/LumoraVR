// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Lumora.Core.Components.UI.Worlds;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

public sealed partial class WorldsScreen : IPageFrame
{
    private QuickWorldFeed? _worldFeed;

    internal QuickWorldFeed Feed => _worldFeed ??= new QuickWorldFeed(Slot, new WorldFilter()) { HereSource = OpenEntries };

    Dashboard? IPageFrame.Dash => _dashboard ?? ResolveDashboard();

    QuickWorldFeed IPageFrame.WorldFeed => Feed;

    bool IPageFrame.Rich => true;

    void IPageFrame.OpenWorld(QuickWorldEntry world) => OpenWorld(world);

    void IPageFrame.OpenPerson(string accountId) => QuickActions.Open<PeopleScreen>(_dashboard, people => people.Page?.ShowPerson(accountId));

    void IPageFrame.OpenChat(string accountId) => QuickActions.Open<PeopleScreen>(_dashboard, people => people.Page?.ShowChat(accountId));

    bool IPageFrame.Writes(string accountId) => false;

    PeopleScreen? IPageFrame.TakePeople(Slot area) => null;

    void IPageFrame.LetPeople(PeopleScreen people)
    {
    }

    internal void OpenWorld(QuickWorldEntry world)
    {
        if (ContentSlot == null || InMenu)
            return;
        ThePage().OpenWorld(world);
    }

    internal void Manage(QuickWorldEntry entry)
    {
        if (entry.Record is { CanEdit: true } info)
            ShowPublish(info.Name).OpenForWorld(info, Lumora.Core.PublishedWorldDoor.OpenHere(info.Id));
    }
}
