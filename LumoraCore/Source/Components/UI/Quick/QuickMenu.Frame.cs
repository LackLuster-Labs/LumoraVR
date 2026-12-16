// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.UI;

public sealed partial class QuickMenu : IPageFrame
{
    Dashboard? IPageFrame.Dash => _dash;

    QuickWorldFeed IPageFrame.WorldFeed => WorldFeed;

    bool IPageFrame.Rich => false;

    void IPageFrame.OpenWorld(QuickWorldEntry world) => OpenWorld(world);

    void IPageFrame.OpenPerson(string accountId) => OpenPerson(accountId);

    void IPageFrame.OpenChat(string accountId) => OpenChat(accountId);

    bool IPageFrame.Writes(string accountId) => false;

    PeopleScreen? IPageFrame.TakePeople(Slot area)
    {
        var people = Host<PeopleScreen>(area);
        people?.Lend();
        return people;
    }

    void IPageFrame.LetPeople(PeopleScreen people)
    {
        people.ShowPart(PeopleScreen.Part.Whole);
        Unhost(people);
    }
}
