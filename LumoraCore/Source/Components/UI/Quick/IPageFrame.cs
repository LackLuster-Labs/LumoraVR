// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;

namespace Lumora.Core.Components.UI;

// what a page needs from its host, either the simple menu or a window of the big dash - xlinka
internal interface IPageFrame
{
    Dashboard? Dash { get; }

    QuickWorldFeed WorldFeed { get; }

    // true in a window, theres room for the advanced parts. the simple menu says false
    bool Rich { get; }

    void OpenWorld(QuickWorldEntry world);

    void OpenPerson(string accountId);

    void OpenChat(string accountId);

    // true while accountId is typing to us
    bool Writes(string accountId);

    // theres only one people screen, so a page borrows it for an area and LetPeople hands it back
    PeopleScreen? TakePeople(Slot area);

    void LetPeople(PeopleScreen people);
}
