// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;
using Lumora.Core.Social;

namespace Lumora.Core.Components.UI;

// the friends page borrows this pane for one job at a time, a chat, a report or your profile editor,
// and draws everything round it itself - xlinka
public sealed partial class PeopleScreen
{
    internal enum Part
    {
        Whole,
        Chat,
        Report,
        Editor,
    }

    // below this height the compose box drops to one line or the chat above it has no room left
    private const float LowRoom = 260f;
    private const float LowCompose = 50f;

    private bool _partOver;
    private float _composeTall = PeopleMetrics.ComposeHeight;

    internal Part Shows { get; private set; }

    // fires when a report is sent or given up, the editor is saved or left, or the friend in the chat gets unfriended
    internal event Action? PartOver;

    internal void ShowPart(Part part, string accountId = "")
    {
        _ = ContentSlot;
        bool changed = Shows != part;
        Shows = part;
        _partOver = false;
        PeopleShow.Set(_personPane, part != Part.Whole);
        switch (part)
        {
            case Part.Chat:
                OpenPerson(accountId, PersonTab.Chat);
                break;
            case Part.Report:
                OpenReport(accountId);
                break;
            case Part.Editor:
                OpenSelf();
                BeginEdit();
                break;
            default:
                if (_tab == PersonTab.Edit)
                    CancelEdit();
                if (_pane is PaneView.Pick)
                    ClosePicker();
                if (_pane is PaneView.Report)
                    CloseReport();
                break;
        }
        if (!changed)
            return;
        _laidWidth = -1f;
        _paneDirty = true;
        _headerDirty = true;
    }

    private void TickPart()
    {
        float tall = Shows == Part.Chat && SettingsUI.Rect(_personPane!).ArrangedRect is { height: > 1f and < LowRoom } ? LowCompose : PeopleMetrics.ComposeHeight;
        if (tall != _composeTall)
        {
            _composeTall = tall;
            _headerDirty = true;
        }
        if (Shows == Part.Whole || _partOver || !Slot.ActiveSelf.Value)
            return;
        bool busy = _pane == PaneView.Pick || Shows switch
        {
            Part.Chat => _pane == PaneView.Person && _tab == PersonTab.Chat,
            Part.Report => _pane == PaneView.Report,
            _ => _pane == PaneView.Person && _tab == PersonTab.Edit,
        };
        if (busy)
            return;
        _partOver = true;
        PartOver?.Invoke();
    }

    internal static void Forget(Dashboard dash, string accountId)
    {
        if (QuickActions.Screen<PeopleScreen>(dash) is not { } people || people._chatFor != accountId)
            return;
        people.ClearedChat(accountId);
        people._paneDirty = true;
    }

    private static bool ShowSimply(Dashboard? dash, string accountId, PersonView view)
    {
        if (dash is not { Simple: true, Quick: { } menu })
            return false;
        bool friend = Social?.IsFriend(accountId) == true;
        if (view == PersonView.Chat && friend || view == PersonView.Last && friend && PeopleOpenOn.Chat)
            menu.OpenChat(accountId);
        else
            menu.OpenPerson(accountId);
        if (view == PersonView.Report)
            (menu.BigPageOf(QuickMenu.BigTab.Social) as BigSocialPage)?.ShowReport(accountId);
        return true;
    }
}
