// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Net;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

// GUEST LISTS
// named sets of people on the account. a key can let in one of them instead of all the owner's friends, so on a
// server set to Friends only the owner and that list get in or see it. the service does the letting in, this page
// only picks - xlinka
public sealed partial class SettingsScreen
{
    private const long GuestOrder = 5000;
    private const int GuestNameMax = 48;

    private static readonly LocaleText GuestPickLabel = "Settings.Servers.Guests".AsLocale("Who Counts as Friends");
    private static readonly LocaleText GuestLine =
        "Settings.Servers.Guests.Hint".AsLocale("On a server set to Friends, only you and the chosen list get in and see it");
    private static readonly LocaleText GuestAll = "Settings.Servers.Guests.All".AsLocale("All my friends");
    private static readonly LocaleText GuestAllDetail = "Settings.Servers.Guests.All.Hint".AsLocale("Your whole friends list");
    private static readonly LocaleText GuestNoLists =
        "Settings.Servers.Guests.NoLists".AsLocale("You have no guest lists yet. Make one under Guest Lists on this page.");
    private static readonly LocaleText GuestBadName = "Settings.Servers.Lists.Error.BadName".AsLocale("A list name is 1 to 48 characters.");
    private static readonly LocaleText GuestGone = "Settings.Servers.Lists.Error.Gone".AsLocale("That list isn't there any more.");

    private List<GuestListInfo> _guestLists = new();
    // the lists came back on the last read, the pickers and the section wait for it - xlinka
    private bool _guestKnown;
    private GuestPicker? _guestPicker;

    // what the open New Key or Reset ask has picked, null is all my friends - xlinka
    private string? _hostAskList;
    private SettingsDropButton? _hostAskDrop;

    private void ForgetGuests()
    {
        _guestLists = new();
        _guestKnown = false;
        _guestPicker = null;
    }

    // ROWS

    private void AddGuestRows(bool signedIn)
    {
        if (!signedIn || !_guestKnown)
            return;
        bool keys = _hostKeys.Exists(k => !k.Revoked);
        if (_guestLists.Count == 0 && !keys && HostStandingNow is not (HostStanding.Allowed or HostStanding.Unknown))
            return;
        long order = GuestOrder;
        _hostRows.Add(HostRow(new ListingHeader("servers.h.lists", "Settings.Servers.Section.Lists".AsLocale("Guest Lists")), order));
        _hostRows.Add(HostRow(new ListingAction("servers.lists.new", "Settings.Servers.Lists.New".AsLocale("New List"))
        {
            DetailText = "Settings.Servers.Lists.New.Hint".AsLocale("A few people you pick, for a key to let in instead of all your friends"),
            ButtonLabel = "Settings.Servers.Lists.New.Button".AsLocale("New List"),
            Invoke = () => AskNewGuestList(string.Empty, LocaleText.Empty),
        }, ++order));
        foreach (var list in _guestLists)
        {
            var shown = list;
            string rowKey = "servers.list." + shown.Id;
            string used = GuestUsedBy(shown.Id);
            var opener = HostRow(new SettingsOpener(rowKey, shown.Name)
            {
                Inside = ServersPath + "/" + rowKey,
                DetailText = GuestCount(shown.Members.Count),
                Now = used.Length == 0 ? null : () => used,
                Open = _hostOpen.Contains(rowKey),
            }, ++order);
            _hostRows.Add(opener);
            foreach (var person in GuestRowsOf(shown, rowKey))
                _entries.Add(opener.Inside, person);
            _entries.Add(opener.Inside, new ListingAction(rowKey + ".add", "Settings.Servers.Lists.Add".AsLocale("Add People"))
            {
                DetailText = "Settings.Servers.Lists.Add.Hint".AsLocale("Your friends, or anyone by name or id"),
                ButtonLabel = "Settings.Servers.Lists.Add.Button".AsLocale("Add People"),
                Invoke = () => AskAddGuests(shown, LocaleText.Empty),
            });
            _entries.Add(opener.Inside, new ListingAction(rowKey + ".rename", "Settings.Servers.Rename".AsLocale("Rename"))
            {
                DetailText = "Settings.Servers.Lists.Rename.Hint".AsLocale("Only you see the name"),
                ButtonLabel = "Settings.Servers.Rename.Button".AsLocale("Rename"),
                Invoke = () => AskRenameGuestList(shown, shown.Name, LocaleText.Empty),
            });
            _entries.Add(opener.Inside, new ListingAction(rowKey + ".delete", "Settings.Servers.Lists.Delete".AsLocale("Delete"))
            {
                DetailText = "Settings.Servers.Lists.Delete.Hint".AsLocale("Keys using it go back to all your friends"),
                ButtonLabel = "Settings.Servers.Lists.Delete.Button".AsLocale("Delete"),
                Destructive = true,
                Invoke = () => AskDeleteGuestList(shown),
            });
        }
    }

    private List<SettingsPerson> GuestRowsOf(GuestListInfo list, string rowKey)
    {
        var rows = new List<SettingsPerson>();
        foreach (var member in list.Members)
        {
            string userId = member.Id;
            var person = GuestShown(member);
            rows.Add(new SettingsPerson(rowKey + ".m." + userId, person.Name)
            {
                UserId = userId,
                NameTint = person.Tint,
                AvatarHash = person.Hash,
                Moving = person.Moving,
                Line = person.Line,
                Word = "Settings.Servers.Lists.Remove".AsLocale("Remove"),
                Press = () => RemoveGuest(list, userId, person.Name),
            });
        }
        rows.Sort((a, b) => string.Compare(a.Label, b.Label, StringComparison.CurrentCultureIgnoreCase));
        return rows;
    }

    // the list carries every name, a friend also brings their colour and face from the friends list - xlinka
    private static (string Name, color Tint, string? Hash, bool Moving, string Line) GuestShown(GuestListMember member)
    {
        if (Engine.Current?.Social?.FindFriend(member.Id) is { } friend)
            return (friend.Username, PeopleFormat.NameColor(friend.NameColor), friend.AvatarHash, friend.AnimatedPictures, string.Empty);
        if (string.IsNullOrWhiteSpace(member.Name))
            return (GroupsFormat.ShortId(member.Id), DashTheme.TextDim, null, false, "Settings.Servers.Lists.Gone".AsLocale("No account has this id now").Resolve());
        return (member.Name, DashTheme.Text, null, false, "Settings.Servers.Lists.NotFriend".AsLocale("Not on your friends list").Resolve());
    }

    private static LocaleText GuestCount(int people) => people switch
    {
        0 => "Settings.Servers.Lists.Count.None".AsLocale("No one on it yet"),
        1 => "Settings.Servers.Lists.Count.One".AsLocale("1 person"),
        _ => "Settings.Servers.Lists.Count".AsLocale("{0} people", people),
    };

    private string GuestUsedBy(string listId)
    {
        string? one = null;
        int uses = 0;
        foreach (var key in _hostKeys)
        {
            if (key.Revoked || key.GuestListId != listId)
                continue;
            uses++;
            one = key.Name;
        }
        return uses == 0 ? string.Empty
            : uses == 1 ? "Settings.Servers.Lists.UsedBy".AsLocale("Used by {0}", one!).Resolve()
            : "Settings.Servers.Lists.UsedByMany".AsLocale("Used by {0} keys", uses).Resolve();
    }

    // THE PICKER ON A KEY

    private static int GuestIndex(List<GuestListInfo> lists, string? listId)
    {
        if (listId == null)
            return 0;
        int at = lists.FindIndex(l => l.Id == listId);
        return at < 0 ? 0 : at + 1;
    }

    private string GuestNameOf(string? listId)
        => listId != null && _guestLists.Find(l => l.Id == listId) is { } list ? list.Name : GuestAll.Resolve();

    private ListingDropdown HostGuestsRow(string rowKey, HostKeyInfo key)
    {
        var lists = _guestLists;
        var names = new List<string> { GuestAll.Resolve() };
        var details = new List<string> { GuestAllDetail.Resolve() };
        foreach (var list in lists)
        {
            names.Add(list.Name);
            details.Add(GuestCount(list.Members.Count).Resolve());
        }
        return new ListingDropdown(rowKey + ".guests", GuestPickLabel)
        {
            DetailText = GuestLine,
            ListHint = lists.Count == 0 ? GuestNoLists : LocaleText.Empty,
            Options = names,
            OptionDetails = details,
            Read = () => GuestIndex(lists, key.GuestListId),
            Write = index => SetHostKeyGuests(key, index <= 0 || index > lists.Count ? null : lists[index - 1]),
        };
    }

    private void SetHostKeyGuests(HostKeyInfo key, GuestListInfo? list)
    {
        string? listId = list?.Id;
        if (string.Equals(key.GuestListId, listId, StringComparison.Ordinal) || !HostCanAsk())
            return;
        HostCall(client => client.SetHostKeyGuestList(key.KeyId, listId), answer =>
        {
            if (answer is { Success: true })
            {
                KeepKeyGuests(key.KeyId, listId);
                LoadHostKeys(force: true, list == null
                    ? "Settings.Servers.Guests.SetAll".AsLocale("{0} counts all your friends again.", key.Name)
                    : "Settings.Servers.Guests.Set".AsLocale("{0} now counts only {1} as friends.", key.Name, list.Name));
                return;
            }
            LoadHostKeys(force: true, HostExplain(answer));
        });
    }

    // the page shows the pick at once, the reload after only confirms it - xlinka
    private void KeepKeyGuests(string keyId, string? listId)
    {
        _hostKeys = _hostKeys.ConvertAll(k => k.KeyId == keyId ? k with { GuestListId = listId } : k);
        RebuildHostRows();
    }

    // the same pick inside New Key and Reset Key, a dialog over the dialog. the ask under it is built again when this one
    // closes, so the button it had is gone and the new one gets the words - xlinka
    private void AskHostGuests()
    {
        if (ModalHost.For(Slot) is not { } modal)
            return;
        var lists = _guestLists;
        var request = new ModalRequest
        {
            Title = GuestPickLabel,
            Message = lists.Count == 0 ? GuestNoLists : LocaleText.Empty,
            SelectedChoice = GuestIndex(lists, _hostAskList),
            SearchChoices = true,
            CloseOnChoice = true,
            Invoker = Slot,
            ChoiceChanged = index =>
            {
                _hostAskList = index <= 0 || index > lists.Count ? null : lists[index - 1].Id;
                _hostAskDrop?.Show(GuestNameOf(_hostAskList), true);
            },
        };
        request.AddChoice(GuestAll, GuestAllDetail);
        foreach (var list in lists)
            request.AddChoice(list.Name, GuestCount(list.Members.Count));
        request.AddOption(HostCancel);
        modal.Open(request);
    }

    // LISTS

    private void AskNewGuestList(string typed, LocaleText problem)
    {
        if (!HostCanAsk())
            return;
        ModalHost.Ask(Slot, "Settings.Servers.Lists.New.Title".AsLocale("New Guest List"),
            problem.IsEmpty ? "Settings.Servers.Lists.New.Message".AsLocale("Only you see its name. Put people on it, then pick it for a key.") : problem,
            typed, text => MakeGuestList(text ?? string.Empty), "Settings.Servers.Lists.Name.Placeholder".AsLocale("Close Friends"));
    }

    private void MakeGuestList(string typed)
    {
        string name = typed.Trim();
        if (name.Length == 0 || name.Length > GuestNameMax)
        {
            AskNewGuestList(typed, GuestBadName);
            return;
        }
        HostCall(client => client.CreateGuestList(name), answer =>
        {
            if (answer is { Success: true, Data: { Id.Length: > 0 } made })
            {
                _hostOpen.Add("servers.list." + made.Id);
                LoadHostKeys(force: true, "Settings.Servers.Lists.Made".AsLocale("{0} is ready. Add the people who should get in.", made.Name));
                return;
            }
            SetHostStatus(LocaleText.Empty);
            AskNewGuestList(typed, GuestExplain(answer));
        });
    }

    private void AskRenameGuestList(GuestListInfo list, string typed, LocaleText problem)
    {
        if (!HostCanAsk())
            return;
        ModalHost.Ask(Slot, "Settings.Servers.Rename.Title".AsLocale("Rename {0}", list.Name),
            problem.IsEmpty ? "Settings.Servers.Lists.Rename.Message".AsLocale("Only you see the name. The people on it stay.") : problem,
            typed, text => RenameGuestList(list, text ?? string.Empty));
    }

    private void RenameGuestList(GuestListInfo list, string typed)
    {
        string name = typed.Trim();
        if (name == list.Name)
            return;
        if (name.Length == 0 || name.Length > GuestNameMax)
        {
            AskRenameGuestList(list, typed, GuestBadName);
            return;
        }
        HostCall(client => client.RenameGuestList(list.Id, name), answer =>
        {
            if (answer is { Success: true })
            {
                LoadHostKeys(force: true, "Settings.Servers.Renamed".AsLocale("Renamed to {0}.", name));
                return;
            }
            if (answer?.Status == HttpStatusCode.NotFound)
            {
                LoadHostKeys(force: true, GuestGone);
                return;
            }
            SetHostStatus(LocaleText.Empty);
            AskRenameGuestList(list, typed, GuestExplain(answer));
        });
    }

    private void AskDeleteGuestList(GuestListInfo list)
    {
        if (!HostCanAsk())
            return;
        int uses = _hostKeys.FindAll(k => !k.Revoked && k.GuestListId == list.Id).Count;
        var one = _hostKeys.Find(k => !k.Revoked && k.GuestListId == list.Id);
        ModalHost.Confirm(Slot, "Settings.Servers.Lists.Delete.Title".AsLocale("Delete {0}?", list.Name),
            uses == 0 ? "Settings.Servers.Lists.Delete.Message".AsLocale("No key uses it. You can't undo this.")
            : uses == 1 ? "Settings.Servers.Lists.Delete.MessageOne".AsLocale("{0} uses it and goes back to letting in all your friends. You can't undo this.", one!.Name)
            : "Settings.Servers.Lists.Delete.MessageMany".AsLocale("{0} keys use it and go back to letting in all your friends. You can't undo this.", uses),
            "Settings.Servers.Lists.Delete.Do".AsLocale("Delete List"), () => DeleteGuestList(list));
    }

    private void DeleteGuestList(GuestListInfo list)
    {
        HostCall(client => client.DeleteGuestList(list.Id), answer =>
        {
            if (answer is { Success: true } || answer?.Status == HttpStatusCode.NotFound)
            {
                bool used = _hostKeys.Exists(k => !k.Revoked && k.GuestListId == list.Id);
                // the service moves its keys back to all friends, the page shows that now - xlinka
                _hostKeys = _hostKeys.ConvertAll(k => k.GuestListId == list.Id ? k with { GuestListId = null } : k);
                _guestLists = _guestLists.FindAll(l => l.Id != list.Id);
                _hostOpen.Remove("servers.list." + list.Id);
                RebuildHostRows();
                LoadHostKeys(force: true, used
                    ? "Settings.Servers.Lists.DeletedUsed".AsLocale("{0} is deleted. Keys that used it let in all your friends again.", list.Name)
                    : "Settings.Servers.Lists.Deleted".AsLocale("{0} is deleted.", list.Name));
                return;
            }
            SetHostStatus(GuestExplain(answer));
        });
    }

    // PEOPLE

    private void AskAddGuests(GuestListInfo list, LocaleText problem, GuestPicker? picker = null)
    {
        if (!HostCanAsk() || ModalHost.For(Slot) is not { } modal || _dashboard == null)
            return;
        var taken = list.Members.ConvertAll(m => m.Id);
        if (CloudAccount is { } self)
            taken.Add(self);
        picker ??= new GuestPicker(_fonts, _dashboard, taken);
        picker.Problem = problem;
        var asked = picker;
        _guestPicker = asked;
        var request = new ModalRequest
        {
            Title = "Settings.Servers.Lists.Add.Title".AsLocale("Add People to {0}", list.Name),
            Invoker = Slot,
            CancelIndex = 0,
            BodyHeight = GuestPicker.BodyHeight,
            BuildBody = (body, host) => asked.Build(body, host),
            Completed = result =>
            {
                if (ReferenceEquals(_guestPicker, asked))
                    _guestPicker = null;
                if (result.Index == 1 && asked.Chosen.Count > 0)
                    AddGuests(list, asked);
            },
        };
        request.AddOption(HostCancel);
        request.AddOption("Settings.Servers.Lists.Add.Do".AsLocale("Add"), ModalOptionStyle.Accent);
        modal.Open(request);
    }

    // one add per pick in pick order, never the whole set, sending the set back would drop anyone added from another
    // machine in the meantime. the first refusal stops it, the ones before it stay added and the rest stay picked - xlinka
    private void AddGuests(GuestListInfo list, GuestPicker picker)
    {
        var people = new List<GuestPicker.Person>(picker.Chosen);
        if (people.Count > 0)
            AddNextGuest(list, picker, people, 0);
    }

    private void AddNextGuest(GuestListInfo list, GuestPicker picker, List<GuestPicker.Person> people, int at)
    {
        var person = people[at];
        HostCall(client => client.AddGuestListMember(list.Id, person.UserId), answer =>
        {
            if (answer is { Success: true })
            {
                KeepGuestList(answer.Data);
                picker.Took(person.UserId);
                if (at + 1 < people.Count)
                {
                    AddNextGuest(list, picker, people, at + 1);
                    return;
                }
                LoadHostKeys(force: true, GuestAdded(people, people.Count, list.Name));
                return;
            }
            if (answer?.Status == HttpStatusCode.NotFound)
            {
                LoadHostKeys(force: true, GuestGone);
                return;
            }
            if (at > 0)
                LoadHostKeys(force: true, GuestAdded(people, at, list.Name));
            else
                SetHostStatus(LocaleText.Empty);
            AskAddGuests(_guestLists.Find(l => l.Id == list.Id) ?? list, GuestExplain(answer), picker);
        });
    }

    private static LocaleText GuestAdded(List<GuestPicker.Person> people, int added, string list) => added == 1
        ? "Settings.Servers.Lists.Added".AsLocale("Added {0} to {1}.", people[0].Name, list)
        : "Settings.Servers.Lists.AddedMany".AsLocale("Added {0} people to {1}.", added, list);

    private void RemoveGuest(GuestListInfo list, string userId, string name)
    {
        if (!HostCanAsk())
            return;
        HostCall(client => client.RemoveGuestListMember(list.Id, userId), answer =>
        {
            if (answer is { Success: true })
            {
                KeepGuestList(answer.Data);
                LoadHostKeys(force: true, "Settings.Servers.Lists.Removed".AsLocale("Removed {0} from {1}.", name, list.Name));
                return;
            }
            SetHostStatus(GuestExplain(answer));
        });
    }

    // the member routes answer with the whole list, the page shows it before the reload lands - xlinka
    private void KeepGuestList(GuestListInfo? list)
    {
        if (list is not { Id.Length: > 0 })
            return;
        _guestLists = _guestLists.ConvertAll(l => l.Id == list.Id ? list : l);
        RebuildHostRows();
    }

    private static LocaleText GuestExplain(ApiResponse? answer)
    {
        switch (answer?.Error)
        {
            case "bad_name":
                return GuestBadName;
            case "bad_member":
                return "Settings.Servers.Lists.Error.BadId".AsLocale("That isn't an account id. They start with U-.");
            case "unknown_member":
                return "Settings.Servers.Lists.Error.NoAccount".AsLocale("One of them has no account any more.");
            case "too_many_members":
                return "Settings.Servers.Lists.Error.Full".AsLocale("A list holds up to 200 people.");
            case "too_many_lists":
                return "Settings.Servers.Lists.Error.TooMany".AsLocale("An account can keep 20 guest lists. Delete one first.");
            case "not_found":
                return GuestGone;
        }
        return answer?.Status == HttpStatusCode.NotFound ? GuestGone : HostExplain(answer);
    }
}
