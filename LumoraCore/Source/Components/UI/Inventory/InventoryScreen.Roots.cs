// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Lumora.Core.Localization;
using Lumora.Core.Components.UI.Worlds;
using Lumora.Core.Math;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

public sealed partial class InventoryScreen
{
    private static readonly color ShareFill = InventoryCard.ShareInk.WithAlpha(0.32f);

    // root first, last = open folder. a step into something shared carries its owner since the chain can cross accounts
    private readonly List<InventoryPlace> _chain = new() { InventoryPlace.OwnRoot };
    private readonly List<InventoryRoot> _roots = new();
    private readonly List<GroupInfo> _groups = new();
    private int _rootIndex;
    private int _groupsSerial;
    private string? _rootsAccount;
    private InventoryAccess _access = InventoryAccess.Owner;
    private bool _canShare = true;
    // a group's inventory only, false while this account's role there asks before deleting. null until the service says
    private bool? _canDelete;
    private GroupInventoryQuota? _groupQuota;
    // per group, storage as this account sees it, status, room, and pending delete request count
    private readonly Dictionary<string, GroupInventoryQuota> _quotas = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _requestCounts = new(StringComparer.Ordinal);
    private int _statesSerial;
    private string? _myName;
    // library role when on staff, and the library name, from the top row
    private string? _libraryRole;
    private string? _libraryName;

    private string LibraryName => _libraryName ?? (Here.IsLibrary ? Here.OwnerName : string.Empty);

    private InventoryPlace Here => _chain[_chain.Count - 1];
    private string FolderName => Here.Name;
    private InventoryRoot ActiveRoot => _rootIndex < _roots.Count ? _roots[_rootIndex] : OwnRoot();

    // pasted links always land in the own inventory, here if its yours else the root
    private InventoryPlace LinkHome => Here.IsOwn ? Here : InventoryPlace.OwnRoot;

    private static InventoryRoot OwnRoot()
        => new(InventoryPlace.OwnRoot, string.Empty, null, DashTheme.Accent, DashTheme.Text, string.Empty, false, true, null);

    private static int RoleRank(string? role) => role switch
    {
        "Owner" => 0,
        "Admin" => 1,
        "Moderator" => 2,
        "Builder" => 3,
        "Member" => 4,
        _ => 5,
    };

    private InventoryRoot GroupRoot(GroupInfo group)
    {
        int rank = RoleRank(group.MyRole);
        bool builds = rank <= 3;
        _quotas.TryGetValue(group.Id, out var quota);
        _requestCounts.TryGetValue(group.Id, out int requests);
        bool locked = quota is { IsLocked: true };
        bool grace = quota is { InGrace: true };
        bool storage = HasStorage(group);
        bool room = quota == null || quota.HasRoom;
        string? refusal = !builds ? InventoryScreenLocale.GroupViewOnly(group.Name).Resolve()
            : locked ? InventoryScreenLocale.GroupLocked(group.Name).Resolve()
            : !storage ? InventoryScreenLocale.GroupNoStorage(group.Name).Resolve()
            : !room ? (quota!.FromPool ? InventoryScreenLocale.GroupPoolFull(group.Name) : InventoryScreenLocale.GroupShareFull(group.Name)).Resolve()
            : null;
        string note = (locked ? InventoryScreenLocale.NoteLocked : !builds ? InventoryScreenLocale.NoteViewOnly
            : !storage ? InventoryScreenLocale.NoteNoStorage : !room ? InventoryScreenLocale.NoteFull : grace ? InventoryScreenLocale.NoteGrace
            : InventoryScreenLocale.NoteRole(group.MyRole ?? "Member", (group.MyRole ?? "member").ToLowerInvariant())).Resolve();
        return new InventoryRoot(new InventoryPlace(group.Id, Inventory.Root, group.Name, group.Name), group.Tag, group.IconHash,
            GroupsFormat.Tint(group.Color), GroupsFormat.Ink(group.Color), note, true, builds && !locked && storage && room, refusal,
            rank <= 2 ? requests : 0, locked || grace || (builds && !storage));
    }

    // service quota wins, till it returns the slice on the group list applies
    private bool HasStorage(GroupInfo group)
    {
        if (RoleRank(group.MyRole) <= 1)
            return true;
        return _quotas.TryGetValue(group.Id, out var quota) ? !quota.NoStorage : group.MyAllocatedBytes > 0;
    }

    private void RefreshGroupStates()
    {
        int serial = ++_statesSerial;
        if (_source is not CloudInventorySource || Inventory.Client is not { IsAuthenticated: true } client)
            return;
        var groups = new List<GroupInfo>(_groups);
        string? libraryRole = _libraryRole;
        Await(System.Threading.Tasks.Task.Run(async () =>
        {
            if (_myName == null && await client.GetCurrentUser().ConfigureAwait(false) is { Success: true, Data: { } me })
                _myName = me.Username;
            var quotas = new Dictionary<string, GroupInventoryQuota>(StringComparer.Ordinal);
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var group in groups)
            {
                var quota = await client.GetGroupInventoryQuota(group.Id).ConfigureAwait(false);
                if (quota.Success && quota.Data != null)
                    quotas[group.Id] = quota.Data;
                if (RoleRank(group.MyRole) <= 2)
                {
                    var waiting = await client.GetInventoryDeleteRequests(group.Id).ConfigureAwait(false);
                    if (waiting.Success && waiting.Data != null)
                        counts[group.Id] = waiting.Data.Count;
                }
            }
            if (RoleRank(libraryRole) <= 2)
            {
                var waiting = await client.GetInventoryDeleteRequests(Inventory.LibraryId).ConfigureAwait(false);
                if (waiting.Success && waiting.Data != null)
                    counts[Inventory.LibraryId] = waiting.Data.Count;
            }
            return (quotas, counts);
        }), states =>
        {
            if (serial != _statesSerial)
                return;
            _quotas.Clear();
            foreach (var pair in states.quotas)
                _quotas[pair.Key] = pair.Value;
            _requestCounts.Clear();
            foreach (var pair in states.counts)
                _requestCounts[pair.Key] = pair.Value;
            if (Here.IsGroup && _quotas.TryGetValue(Here.OwnerId!, out var here))
                _groupQuota = here;
            RebuildRoots();
            ShowHead();
        });
    }

    // locked group storage, nothing new in but existing items can still come out
    private bool LockedHere => Here.IsGroup && _quotas.TryGetValue(Here.OwnerId!, out var quota) && quota.IsLocked;

    // builder or moderator with no storage slice in the open group
    private bool NoStorageHere => Here.IsGroup && GroupOf(Here.OwnerId) is { } group && RoleRank(group.MyRole) <= 3 && !HasStorage(group);

    private bool CanEditHere => _access.CanChange() && !LockedHere && !NoStorageHere;

    // status line reason a rename, move or new folder is blocked, what = move, folder or rename
    private string EditRefusal(string what) => (LockedHere ? InventoryScreenLocale.RefusalLocked(ActiveRoot.Place.Name, what)
        : NoStorageHere ? InventoryScreenLocale.RefusalNoStorage(ActiveRoot.Place.Name, what)
        : InventoryScreenLocale.RefusalViewOnly(FolderName, what)).Resolve();

    private int RankIn(string? groupId) => RoleRank(groupId == Inventory.LibraryId ? _libraryRole : GroupOf(groupId)?.MyRole);

    private void RefreshGroups()
    {
        int serial = ++_groupsSerial;
        if (!_source.SignedIn)
        {
            _groups.Clear();
            RebuildRoots();
            return;
        }
        Await(_source.Groups(), groups =>
        {
            if (serial != _groupsSerial || groups == null)
                return;
            _groups.Clear();
            // staff find the library in their groups, here it stays the one gold folder at the top not a second root
            foreach (var group in groups)
            {
                if (group.Id != Inventory.LibraryId)
                    _groups.Add(group);
            }
            _groups.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            RebuildRoots();
            RefreshGroupStates();
        });
    }

    // keeps the open root open, a group the user left falls back to their own
    private void RebuildRoots()
    {
        string? open = _rootIndex < _roots.Count ? _roots[_rootIndex].Place.OwnerId : null;
        _roots.Clear();
        _roots.Add(OwnRoot());
        foreach (var group in _groups)
            _roots.Add(GroupRoot(group));
        int found = 0;
        for (int i = 1; i < _roots.Count; i++)
        {
            if (_roots[i].Place.OwnerId == open)
                found = i;
        }
        if (open != null && found == 0)
        {
            NavigateToRoot();
            return;
        }
        _rootIndex = found;
        if (_chain.Count > 0 && _chain[0].OwnerId == _roots[_rootIndex].Place.OwnerId)
            _chain[0] = _roots[_rootIndex].Place;
        if (Here.IsGroup && Here.OwnerId == ActiveRoot.Place.OwnerId)
            _access = ProvisionalAccess();
        RebuildTree();
        TellOpenFolder();
        RebuildBar();
    }

    private void RebuildTree()
    {
        _sidebar?.SetTree(_roots, _rootIndex, _chain);
        _sidebar?.SetActions(_source.SignedIn && CanEditHere, _source.SignedIn);
    }

    // another account signed in since the roots were built, back to its root with its groups
    private bool AccountMoved()
    {
        var account = InventorySync.Account ?? InventorySync.Service?.Account;
        if (account == _rootsAccount)
            return false;
        _rootsAccount = account;
        _groups.Clear();
        _libraryRole = null;
        _libraryName = null;
        RefreshGroups();
        NavigateToRoot();
        return true;
    }

    // NAVIGATION

    private void NavigateToRoot()
    {
        _rootIndex = 0;
        _chain.Clear();
        _chain.Add(InventoryPlace.OwnRoot);
        AfterNavigate();
    }

    private void OpenRoot(int index)
    {
        if (index < 0 || index >= _roots.Count)
            return;
        if (_carried.HasValue)
            CancelCarry();
        _rootIndex = index;
        _chain.Clear();
        _chain.Add(_roots[index].Place);
        AfterNavigate();
    }

    // a shared folder opens in its owner's inventory, limited to the share, chain still under the root it was found in
    private void NavigateInto(InventoryEntry folder)
    {
        if (!folder.IsFolder)
            return;
        if (folder.IsLink && folder.LinkAccess == InventoryAccess.None)
        {
            SetStatus(InventoryScreenLocale.NoLongerShared(Inventory.OwnerLabel(folder), folder.Name).Resolve(), DashTheme.Warning);
            return;
        }
        if (_carried.HasValue)
            CancelCarry();
        // a search result can be anywhere, opening it skips the steps between so the rail shows root then the folder
        if (_search.Length > 0)
            _chain.RemoveRange(1, _chain.Count - 1);
        InventoryPlace place;
        if (folder.IsLibrary)
            NoteLibrary(folder);
        if (folder.IsLink)
        {
            place = new InventoryPlace(folder.Link!.OwnerId, folder.Link.TargetId, folder.Name, folder.Link.OwnerName);
            _access = folder.LinkAccess;
        }
        else
        {
            string ownerName = folder.OwnerId == Here.OwnerId ? Here.OwnerName : _chain[0].OwnerName;
            place = new InventoryPlace(folder.OwnerId, folder.Id, folder.Name, ownerName);
        }
        _chain.Add(place);
        AfterNavigate();
    }

    // chain index, 0 = root
    private void NavigateBackTo(int index)
    {
        if (_carried.HasValue)
            CancelCarry();
        if (index < 0 || index >= _chain.Count)
            return;
        _chain.RemoveRange(index + 1, _chain.Count - index - 1);
        AfterNavigate();
    }

    private void GoUp()
    {
        if (_chain.Count <= 1)
            return;
        if (_carried.HasValue)
            CancelCarry();
        _chain.RemoveAt(_chain.Count - 1);
        AfterNavigate();
    }

    private void AfterNavigate()
    {
        _selectedId = null;
        _mergeOffer = null;
        _pickForMove = false;
        _search = string.Empty;
        _focus = Field.None;
        _page = 0;
        _access = ProvisionalAccess();
        _canShare = _access == InventoryAccess.Owner || (Here.IsGroup && RankIn(Here.OwnerId) <= 1);
        _canDelete = null;
        CloseShare();
        RebuildTree();
        TellOpenFolder();
        FetchGroupQuota();
        Reload();
    }

    private InventoryAccess ProvisionalAccess()
    {
        if (Here.IsOwn)
            return InventoryAccess.Owner;
        if (Here.IsLibrary)
            return RankIn(Here.OwnerId) <= 3 ? InventoryAccess.Write : InventoryAccess.Read;
        if (Here.IsGroup && GroupOf(Here.OwnerId) is { } group)
            return RoleRank(group.MyRole) <= 3 ? InventoryAccess.Write : InventoryAccess.Read;
        return _access == InventoryAccess.Owner ? InventoryAccess.Read : _access;
    }

    private GroupInfo? GroupOf(string? id)
    {
        foreach (var group in _groups)
        {
            if (group.Id == id)
                return group;
        }
        return null;
    }

    private void Listed(InventoryListing listing)
    {
        if (Here.IsOwn && Here.IsRoot)
        {
            foreach (var entry in listing.Entries)
            {
                if (entry.IsLibrary)
                    NoteLibrary(entry);
            }
        }
        if (listing.Problem != null && listing.Entries.Count == 0 && !Here.IsOwn)
            return;
        bool changed = listing.Access != _access || listing.CanShare != _canShare || listing.CanDelete != _canDelete;
        _access = listing.Access;
        _canShare = listing.CanShare;
        _canDelete = listing.CanDelete;
        TellOpenFolder();
        if (changed)
            RebuildTree();
    }

    private void NoteLibrary(in InventoryEntry row)
    {
        string? role = row.Link?.Role;
        _libraryName = row.Name;
        if (role == _libraryRole)
            return;
        _libraryRole = role;
        if (RoleRank(role) <= 2)
            RefreshGroupStates();
    }

    // tells saves to land in this folder, with the refusal reason when they can't
    private void TellOpenFolder()
    {
        Inventory.ShowingFolder(Here, SaveRefusal());
    }

    private string? SaveRefusal()
    {
        if (Here.IsOwn)
            return null;
        if (Here.IsLibrary && !_access.CanChange())
            return InventoryLibraryLocale.ViewOnly.Resolve();
        if (!_access.CanChange())
            return InventoryScreenLocale.FolderViewOnly(FolderName).Resolve();
        var root = ActiveRoot;
        if (root.IsGroup && Here.OwnerId == root.Place.OwnerId && !root.CanSave)
            return root.Refusal;
        return null;
    }

    private InventoryPlace SaveHere(out string? notice)
    {
        return Inventory.SavePlace(out notice);
    }

    private void FetchGroupQuota()
    {
        _groupQuota = Here.IsGroup && _quotas.TryGetValue(Here.OwnerId!, out var known) ? known : null;
        if (!Here.IsGroup || _source is not CloudInventorySource || Inventory.Client is not { IsAuthenticated: true } client)
            return;
        if (Here.IsLibrary && !_access.CanChange())
            return;
        string group = Here.OwnerId!;
        Await(client.GetGroupInventoryQuota(group), answer =>
        {
            if (answer.Success && answer.Data != null && Here.OwnerId == group)
            {
                bool lockedBefore = LockedHere;
                bool storageBefore = NoStorageHere;
                _groupQuota = answer.Data;
                _quotas[group] = answer.Data;
                if (lockedBefore != LockedHere || storageBefore != NoStorageHere)
                {
                    RebuildRoots();
                    return;
                }
                TellOpenFolder();
                ShowHead();
            }
        });
    }

    // HOW HERE LOOKS

    private void AddPlaceChip(Slot nav)
    {
        if (Here.IsOwn)
            return;
        var root = ActiveRoot;
        bool library = Here.IsLibrary;
        bool group = !library && root.IsGroup && Here.OwnerId == root.Place.OwnerId;
        bool warn = LockedHere || NoStorageHere;
        string text = library ? (_access.CanChange() ? InventoryLibraryLocale.ChipStaff : InventoryLibraryLocale.ChipLook).Resolve()
            : (group
            ? (LockedHere ? InventoryScreenLocale.ChipGroupLocked : NoStorageHere ? InventoryScreenLocale.ChipGroupNoStorage
                : _access.CanChange() ? InventoryScreenLocale.ChipGroup : InventoryScreenLocale.ChipGroupViewOnly)
            : _access.CanChange() ? InventoryScreenLocale.ChipOwnerCanSave(Here.OwnerName) : InventoryScreenLocale.ChipOwnerViewOnly(Here.OwnerName)).Resolve();
        var tint = library ? InventoryCard.LibraryInk : group ? (warn ? DashTheme.Warning : root.Tint) : InventoryCard.ShareInk;
        var slot = nav.AddSlot("Place");
        slot.AttachComponent<RectTransform>();
        float width = 22f + text.Length * 7.2f;
        var element = BrowserParts.Size(slot, width, BarHeight);
        element.MinWidth.Value = width;
        var chip = slot.AddSlot("Chip");
        var rect = chip.AttachComponent<RectTransform>();
        rect.AnchorMin.Value = new float2(0f, 0.5f);
        rect.AnchorMax.Value = new float2(1f, 0.5f);
        rect.OffsetMin.Value = new float2(0f, -DashTheme.ChipHeight * 0.5f - 1f);
        rect.OffsetMax.Value = new float2(0f, DashTheme.ChipHeight * 0.5f + 1f);
        BrowserParts.Panel(chip, tint.WithAlpha(0.18f), DashTheme.RadiusChip, tint.WithAlpha(0.6f), 1f);
        _parts.Label(chip, text, DashTheme.FontLabel, library ? InventoryCard.LibraryInk : group ? (warn ? DashTheme.Warning : root.Ink) : InventoryCard.ShareInk,
            BrowserParts.Weight.Semibold, TextHorizontalAlignment.Center);
    }

    // status line after the counts = folder owner, group room left
    private string PlaceLine()
    {
        if (Here.IsOwn)
            return string.Empty;
        if (Here.IsLibrary)
        {
            if (!_access.CanChange())
                return " · " + InventoryLibraryLocale.LineLook.Resolve();
            return " · " + (_groupQuota is { } room
                ? InventoryLibraryLocale.LineStaff(Inventory.FormatBytes(room.RoomUsed), Inventory.FormatBytes(room.MyLimitBytes)).Resolve()
                : InventoryLibraryLocale.LineStaffSaves.Resolve());
        }
        var root = ActiveRoot;
        if (root.IsGroup && Here.OwnerId == root.Place.OwnerId)
        {
            var quota = _groupQuota;
            if (quota is { IsLocked: true })
                return " · " + InventoryScreenLocale.PlaceLocked.Resolve();
            string grace = quota is { InGrace: true }
                ? " · " + (quota.LockAt is { } at ? InventoryScreenLocale.PlaceGraceOn(at.ToLocalTime().ToString("d MMM", PlayerCulture.Current)) : InventoryScreenLocale.PlaceGraceSoon).Resolve()
                : string.Empty;
            if (!_access.CanChange())
                return " · " + InventoryScreenLocale.PlaceViewOnly.Resolve() + grace;
            if (NoStorageHere)
                return " · " + InventoryScreenLocale.PlaceNoStorage.Resolve() + grace;
            if (quota != null)
                return " · " + (quota.FromPool
                    ? InventoryScreenLocale.PlacePool(Inventory.FormatBytes(quota.PoolUsedBytes), Inventory.FormatBytes(quota.PoolBytes))
                    : InventoryScreenLocale.PlaceShare(Inventory.FormatBytes(quota.MyUsedBytes), Inventory.FormatBytes(quota.MyLimitBytes))).Resolve() + grace;
            return " · " + (root.CanSave ? InventoryScreenLocale.PlaceSavesHere : InventoryScreenLocale.PlaceNoStorageOfYours).Resolve();
        }
        return " · " + (_access.CanChange()
            ? InventoryScreenLocale.PlaceSharedCanSave(Here.OwnerName)
            : InventoryScreenLocale.PlaceSharedLook(Here.OwnerName)).Resolve();
    }

    // amber status line in a locked or grace-period group, or one with no storage for this account
    private bool PlaceWarns() => Here.IsGroup && (_groupQuota is { } quota && (quota.IsLocked || quota.InGrace) || NoStorageHere);

    // the card already checked this account can reach it
    private void OnOpenRequested(InventoryOpenRequest request) => OnUi(() => ShowShared(request));

    private void ShowShared(InventoryOpenRequest request)
    {
        var dash = Dashboard.Of(Slot);
        var local = UserspaceDashboard.LocalInstance;
        if (local != null && ReferenceEquals(local.Dashboard, dash) && !local.IsOpen.Value)
            local.Open();
        dash?.SwitchTo(this);
        if (request.Item is { } item)
        {
            if (RefuseLocked(item))
                return;
            if (item.Kind == InventoryEntryKind.World)
                OpenWorld(item);
            else
                SpawnItem(item);
            return;
        }
        if (_carried.HasValue)
            CancelCarry();
        bool mine = request.OwnerId == InventorySync.Account;
        _rootIndex = 0;
        _chain.Clear();
        _chain.Add(InventoryPlace.OwnRoot);
        _chain.Add(new InventoryPlace(mine ? null : request.OwnerId, request.TargetId, request.Name, mine ? string.Empty : request.OwnerName));
        _access = mine ? InventoryAccess.Owner : InventoryAccess.Read;
        AfterNavigate();
    }

    private void CopyLink(InventoryEntry entry)
    {
        var text = Inventory.LinkText(entry);
        var clipboard = Engine.Current?.InputInterface?.ClipboardText;
        if (text == null || clipboard == null)
        {
            SetStatus(InventoryScreenLocale.CopyFailed.Resolve(), DashTheme.Warning);
            return;
        }
        clipboard.SetText(text);
        SetStatus(InventoryScreenLocale.LinkCopied.Resolve(), DashTheme.TextDim);
    }

    private void CopyWorldUrl(string url)
    {
        bool copied = Lumora.Core.ServerWorldUrl.Copy(url);
        SetStatus((copied ? Lumora.Core.ServerWorldUrl.Copied : Lumora.Core.ServerWorldUrl.Failed).Resolve(), copied ? DashTheme.TextDim : DashTheme.Warning);
    }
}
