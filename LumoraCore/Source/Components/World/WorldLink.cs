// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using Lumora.Core.Components.Network;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Nexus.Cloud.Cdn;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components;

// Fields replicate, but Open acts only locally. Saved-file links record the spawning machine and refuse elsewhere to avoid resolving another peer path.
public abstract class WorldLink : Component
{
    public readonly Sync<WorldLinkKind> Kind;

    public readonly Sync<string> DisplayName;

    public readonly Sync<Uri> JoinUrl;
    public readonly Sync<string> SessionId;

    // SavedWorld
    public readonly Sync<string> SavedWorldPath;
    public readonly Sync<string> HostMachine;

    // PublishedWorld
    public readonly Sync<string> PublishedWorldId;

    // SavedItem = item id, owning inventory, folder and name to find it
    public readonly Sync<string> ItemId;
    public readonly Sync<string> ItemOwner;
    public readonly Sync<string> ItemFolder;

    public readonly Sync<WorldMode> Mode;

    public readonly Sync<int> ActiveUsers;
    public readonly Sync<int> MaxUsers;

    // 18+ flag from the session or published world at link time, then updated from the host's list
    public readonly Sync<bool> Mature;

    // local:// asset url, saved from the announcement's picture
    public readonly Sync<Uri> ThumbnailUrl;

    // why the last Open() refused, for the visual. never replicated, its about THIS machine like a saved file on the
    // wrong
    // machine or a join already in flight, and would be wrong on every other peer
    public string? LastRefusal
    {
        get => _lastRefusal;
        protected set
        {
            _lastRefusal = value;
            _refusedAt = World?.Time.TotalTime ?? 0d;
        }
    }
    private string? _lastRefusal;
    private double _refusedAt;

    private const float RefusalShown = 6f;
    private const float UserPollInterval = 2f;
    private float _userPollCountdown;
    private bool _thumbnailPending;
    private string? _thumbnailSource;
    private bool _going;

    protected WorldLink()
    {
        Kind = new Sync<WorldLinkKind>(this, WorldLinkKind.Session);
        DisplayName = new Sync<string>(this, string.Empty);
        JoinUrl = new Sync<Uri>(this, null!);
        SessionId = new Sync<string>(this, string.Empty);
        SavedWorldPath = new Sync<string>(this, string.Empty);
        HostMachine = new Sync<string>(this, string.Empty);
        PublishedWorldId = new Sync<string>(this, string.Empty);
        ItemId = new Sync<string>(this, string.Empty);
        ItemOwner = new Sync<string>(this, string.Empty);
        ItemFolder = new Sync<string>(this, string.Empty);
        Mode = new Sync<WorldMode>(this, WorldMode.Builder);
        ActiveUsers = new Sync<int>(this, 0);
        MaxUsers = new Sync<int>(this, 0);
        Mature = new Sync<bool>(this, false);
        ThumbnailUrl = new Sync<Uri>(this, null!);
        // the host keeps these on its own and the worlds links, held by anyone. a guests link counts on their machine
        ActiveUsers.MarkHostKept();
        MaxUsers.MarkHostKept();
        Mature.MarkHostKept();
    }

    // GATES

    // mode ceiling first, then role cap, same as GrabSpawnerBase.DescribeBlock. both apply, mode still applies with
    // the gate off
    public static bool CanSpawnIn(World? into, out string? reason)
    {
        if (into == null || into.IsDestroyed)
        {
            reason = WorldLinkLocale.NoWorld.Resolve();
            return false;
        }
        if (!into.AllowsItemSpawning)
        {
            reason = WorldLinkLocale.SpawningOff.Resolve();
            return false;
        }
        if (into.DataModelPermissions?.AllowsDomain(into.LocalUser, DataModelPermissionDomain.Spawn) == false)
        {
            reason = WorldLinkLocale.MayNotSpawn.Resolve();
            return false;
        }
        reason = null;
        return true;
    }

    public static bool CanShareSession(World? target, out string? reason)
    {
        if (target == null || target.IsDestroyed)
        {
            reason = WorldLinkLocale.NoWorld.Resolve();
            return false;
        }
        if (target.Configuration?.AccessLevel.Value == World.WorldAccessLevel.Private)
        {
            reason = WorldLinkLocale.PrivateSession.Resolve();
            return false;
        }
        if (target.SessionURLs.Count == 0)
        {
            reason = WorldLinkLocale.NoAddressYet.Resolve();
            return false;
        }
        reason = null;
        return true;
    }

    public static bool CanShareSession(SessionListEntry? entry, out string? reason)
    {
        if (entry?.JoinUrl == null)
        {
            reason = WorldLinkLocale.NoAddressYet.Resolve();
            return false;
        }
        reason = null;
        return true;
    }

    // FILL

    public void FillFrom(World target)
    {
        if (target == null || target.IsDestroyed)
            return;

        Kind.Value = WorldLinkKind.Session;
        DisplayName.Value = string.IsNullOrEmpty(target.WorldName?.Value) ? target.Name : target.WorldName!.Value;
        SessionId.Value = target.SessionID?.Value ?? string.Empty;
        JoinUrl.Value = target.SessionURLs.Count > 0 ? target.SessionURLs[0] : null!;
        Mode.Value = target.Mode;
        ActiveUsers.Value = target.UserCount;
        MaxUsers.Value = target.Configuration?.MaxUsers.Value ?? 0;
        Mature.Value = MatureOf(target);
        OfferThumbnail(target.PreviewThumbnailBase64, null);
    }

    public void FillFrom(SessionListEntry entry)
    {
        if (entry == null)
            return;

        Kind.Value = WorldLinkKind.Session;
        DisplayName.Value = string.IsNullOrEmpty(entry.Name) ? (entry.JoinUrl?.Host ?? "Session") : entry.Name;
        SessionId.Value = entry.SessionId ?? string.Empty;
        JoinUrl.Value = entry.JoinUrl!;
        ActiveUsers.Value = entry.ActiveUsers;
        MaxUsers.Value = entry.MaxUsers;
        Mature.Value = entry.Mature;
        if (UI.Worlds.WorldGroup.TryReadMode(entry.Tags, out var mode))
            Mode.Value = mode;
        OfferThumbnail(entry.ThumbnailBase64, entry.ThumbnailUrl);
    }

    public void CopyFrom(WorldLink other)
    {
        if (other == null || other.IsDestroyed)
            return;

        Kind.Value = other.Kind.Value;
        DisplayName.Value = other.DisplayName.Value;
        JoinUrl.Value = other.JoinUrl.Value;
        SessionId.Value = other.SessionId.Value;
        SavedWorldPath.Value = other.SavedWorldPath.Value;
        HostMachine.Value = other.HostMachine.Value;
        PublishedWorldId.Value = other.PublishedWorldId.Value;
        ItemId.Value = other.ItemId.Value;
        ItemOwner.Value = other.ItemOwner.Value;
        ItemFolder.Value = other.ItemFolder.Value;
        Mode.Value = other.Mode.Value;
        ActiveUsers.Value = other.ActiveUsers.Value;
        MaxUsers.Value = other.MaxUsers.Value;
        Mature.Value = other.Mature.Value;
        ThumbnailUrl.Value = other.ThumbnailUrl.Value;
    }

    public void FillPublished(PublishedWorldInfo world)
    {
        if (world == null)
            return;
        Kind.Value = WorldLinkKind.PublishedWorld;
        PublishedWorldId.Value = world.Id;
        DisplayName.Value = world.Name;
        Mature.Value = world.Mature;
        if (Enum.TryParse<WorldMode>(world.ModeLock ?? world.Version?.Mode, ignoreCase: true, out var mode))
            Mode.Value = mode;
        FillPicture(world.ThumbnailHash);
    }

    // names the item, never a file. ownerId is the inventory owner
    public void FillSavedItem(InventoryEntry entry, string ownerId)
    {
        Kind.Value = WorldLinkKind.SavedItem;
        ItemId.Value = entry.Id;
        ItemOwner.Value = ownerId ?? string.Empty;
        ItemFolder.Value = entry.FolderId;
        DisplayName.Value = entry.Name;
        if (Enum.TryParse<WorldMode>(entry.ItemKind, ignoreCase: true, out var mode))
            Mode.Value = mode;
        FillPicture(entry.ThumbnailHash);
    }

    // host reads its own session flag, a guest reads it from the host's settings and the published world
    private static bool MatureOf(World world)
    {
        if (world.SessionMature || world.Session?.Metadata?.Mature == true)
            return true;
        string id = world.RootSlot?.GetComponent<WorldSettings>()?.PublishedFrom.Value ?? string.Empty;
        return id.Length > 0 && PublishedWorldLookup.Read(id)?.World?.Mature == true;
    }

    private void FillPicture(string? hash)
    {
        if (!string.IsNullOrEmpty(hash))
            ThumbnailUrl.Value = new Uri("lumora:///" + hash);
    }

    // STATE

    // sessions match on id. a saved world is a file, so always null
    public World? OpenWorld
    {
        get
        {
            if (Kind.Value == WorldLinkKind.PublishedWorld)
                return PublishedWorldDoor.OpenHere(PublishedWorldId.Value);
            if (Kind.Value != WorldLinkKind.Session)
                return null;
            string id = SessionId.Value;
            if (string.IsNullOrEmpty(id))
                return null;
            var worlds = Engine.Current?.WorldManager?.Worlds;
            if (worlds == null)
                return null;
            for (int i = 0; i < worlds.Count; i++)
            {
                var world = worlds[i];
                if (world != null && !world.IsDestroyed
                    && string.Equals(world.SessionID?.Value, id, StringComparison.Ordinal))
                    return world;
            }
            return null;
        }
    }

    public bool IsLocalWorld => OpenWorld != null;

    public bool IsFocused
    {
        get
        {
            var open = OpenWorld;
            return open != null && ReferenceEquals(open, Engine.Current?.WorldManager?.FocusedWorld);
        }
    }

    public bool IsRemoved
        => Kind.Value == WorldLinkKind.PublishedWorld && PublishedWorldLookup.Read(PublishedWorldId.Value)?.Gone == true;

    // true when this account can publish or manage the link's world, published = already published
    // nothing offered for a published world until the lookup returns
    public bool OffersPublish(out bool published)
    {
        published = false;
        switch (Kind.Value)
        {
            case WorldLinkKind.PublishedWorld:
                published = true;
                return PublishedWorldLookup.Read(PublishedWorldId.Value)?.World is { CanEdit: true };
            case WorldLinkKind.SavedItem:
                string? account = InventorySync.Account;
                if (string.IsNullOrEmpty(account) || !string.Equals(ItemOwner.Value, account, StringComparison.Ordinal))
                    return false;
                published = PublishedWorldLookup.TryReadItem(ItemId.Value, out var world) && world != null;
                return true;
            default:
                return false;
        }
    }

    public string? PictureHash
    {
        get
        {
            var url = ThumbnailUrl.Value;
            return url != null && url.Scheme == "lumora" ? url.AbsolutePath.TrimStart('/') : null;
        }
    }

    // target for the Host as page, a session link has none
    public WorldHostTarget? HostTarget()
    {
        string name = DisplayName.Value ?? string.Empty;
        switch (Kind.Value)
        {
            case WorldLinkKind.PublishedWorld:
                return new WorldHostTarget(name, Mode.Value) { WorldId = PublishedWorldId.Value, PictureHash = PictureHash };
            case WorldLinkKind.SavedItem:
                return new WorldHostTarget(name, Mode.Value)
                {
                    ItemId = ItemId.Value,
                    ItemOwner = ItemOwner.Value,
                    ItemFolder = ItemFolder.Value,
                    PictureHash = PictureHash,
                };
            case WorldLinkKind.SavedWorld:
                return new WorldHostTarget(name, Mode.Value)
                {
                    FilePath = SavedFileIsHere ? SavedWorldPath.Value : null,
                    Refusal = SavedFileIsHere ? null : DescribeState(),
                };
            default:
                return null;
        }
    }

    // opens in the dash on the dash's thread, gets called from a press in the session world
    public void OpenHostAs()
    {
        if (HostTarget() is { } target)
            UI.WorldsScreen.InDash(screen => screen.OpenHostAs(target));
    }

    public void OpenPublishPage()
    {
        if (Kind.Value == WorldLinkKind.PublishedWorld)
        {
            string id = PublishedWorldId.Value;
            UI.WorldsScreen.InDash(screen => screen.OpenManageForWorld(id));
        }
        else if (Kind.Value == WorldLinkKind.SavedItem)
        {
            string item = ItemId.Value;
            string name = DisplayName.Value ?? string.Empty;
            string? picture = PictureHash;
            UI.WorldsScreen.InDash(screen => screen.OpenPublishForItem(item, name, picture));
        }
    }

    // the saved file exists and this is its machine
    public bool SavedFileIsHere
    {
        get
        {
            if (Kind.Value != WorldLinkKind.SavedWorld)
                return false;
            if (!string.Equals(HostMachine.Value, Environment.MachineName, StringComparison.OrdinalIgnoreCase))
                return false;
            string path = SavedWorldPath.Value;
            if (string.IsNullOrEmpty(path))
                return false;
            try
            {
                return System.IO.File.Exists(path);
            }
            catch
            {
                return false;
            }
        }
    }

    // OPEN

    public bool Open()
    {
        LastRefusal = null;
        switch (Kind.Value)
        {
            case WorldLinkKind.Session: return OpenSession();
            case WorldLinkKind.SavedWorld: return OpenSaved();
            case WorldLinkKind.PublishedWorld: return OpenPublished();
            case WorldLinkKind.SavedItem: return OpenSavedItem();
            default: return false;
        }
    }

    private bool OpenSession()
    {
        var manager = Engine.Current?.WorldManager;
        if (manager == null)
        {
            LastRefusal = WorldLinkLocale.NotReady.Resolve();
            return false;
        }

        // already open here = focus change, not a join. rejoining would build a second world for the same session
        var open = OpenWorld;
        if (open != null)
        {
            manager.FocusWorld(open);
            return true;
        }

        var url = JoinUrl.Value;
        if (url == null)
        {
            LastRefusal = WorldLinkLocale.NoAddress.Resolve();
            return false;
        }

        // one join at a time, same guard as the dash browser. the loading service keeps the user in place until a
        // join is ready, a second join on top has nowhere to put them
        var loader = Engine.Current?.WorldLoadingService;
        if (loader != null && loader.IsLoading)
        {
            LastRefusal = WorldLinkLocale.AlreadyJoining.Resolve();
            return false;
        }

        string name = string.IsNullOrEmpty(DisplayName.Value) ? url.Host : DisplayName.Value;
        if (loader != null)
        {
            loader.JoinSessionAsync(name, JoinAddresses(url), focusWhenReady: true);
            return true;
        }

        ushort port = url.Port > 0 ? (ushort)url.Port : (ushort)0;
        var world = manager.JoinSession(name, url.Host, port);
        if (world == null)
        {
            LastRefusal = WorldLinkLocale.JoinFailed.Resolve();
            return false;
        }
        manager.SwitchToWorld(world);
        return true;
    }

    private bool OpenSaved()
    {
        if (!string.Equals(HostMachine.Value, Environment.MachineName, StringComparison.OrdinalIgnoreCase))
        {
            LastRefusal = (string.IsNullOrEmpty(HostMachine.Value) ? WorldLinkLocale.SavedElsewhere : WorldLinkLocale.SavedOn(HostMachine.Value)).Resolve();
            return false;
        }
        if (!SavedFileIsHere)
        {
            LastRefusal = WorldLinkLocale.FileGone.Resolve();
            return false;
        }

        var manager = Engine.Current?.WorldManager;
        var opened = manager?.OpenSavedWorld(SavedWorldPath.Value, DisplayName.Value);
        if (opened == null)
        {
            LastRefusal = WorldLinkLocale.CouldNotOpen.Resolve();
            return false;
        }
        return true;
    }

    private bool OpenPublished()
    {
        if (_going)
        {
            LastRefusal = OnItsWay.Resolve();
            return false;
        }
        _going = true;
        string id = PublishedWorldId.Value;
        StartTask(async () =>
        {
            PublishedWorldDoor.Outcome outcome;
            try
            {
                outcome = await PublishedWorldDoor.GoAsync(id);
            }
            catch (Exception ex)
            {
                LumoraLogger.Warn($"WorldLink: couldn't open a published world: {ex.Message}");
                outcome = new PublishedWorldDoor.Outcome(PublishedWorldDoor.Way.Refused);
            }
            await WorldContext.ToWorld();
            _going = false;
            if (IsDestroyed)
                return;
            if (outcome.Way == PublishedWorldDoor.Way.Refused)
                LastRefusal = PublishedWorldWords.Problem(outcome.Code, outcome.Message);
            else
                LastRefusal = null;
        });
        return true;
    }

    private bool OpenSavedItem()
    {
        if (_going)
        {
            LastRefusal = OnItsWay.Resolve();
            return false;
        }
        _going = true;
        string item = ItemId.Value;
        string owner = ItemOwner.Value;
        string folder = ItemFolder.Value;
        string name = DisplayName.Value;
        StartTask(async () =>
        {
            string? refused;
            try
            {
                refused = await SavedWorldLink.OpenAsync(item, owner, folder, name);
            }
            catch (Exception ex)
            {
                refused = ex.Message;
            }
            await WorldContext.ToWorld();
            _going = false;
            if (!IsDestroyed)
                LastRefusal = refused;
        });
        return true;
    }

    private static readonly LocaleText OnItsWay = "Worlds.Orb.OnItsWay".AsLocale("on its way");
    private static readonly LocaleText RemovedWord = "Worlds.Orb.Removed".AsLocale("removed");
    private static readonly LocaleText NobodyHere = "Worlds.Orb.NobodyHere".AsLocale("nobody there, opening hosts it");
    private static readonly LocaleText InInventory = "Worlds.Orb.InInventory".AsLocale("saved world");

    // THUMBNAIL

    protected void OfferThumbnail(string? base64, string? url)
    {
        string? source = string.IsNullOrEmpty(base64) ? url : base64;
        if (string.IsNullOrEmpty(source) || _thumbnailPending
            || (ThumbnailUrl.Value != null && string.Equals(source, _thumbnailSource, StringComparison.Ordinal)))
            return;

        if (string.IsNullOrEmpty(base64))
        {
            if (!string.IsNullOrEmpty(url) && Uri.TryCreate(url, UriKind.Absolute, out var direct))
            {
                ThumbnailUrl.Value = direct;
                _thumbnailSource = source;
            }
            return;
        }

        _thumbnailPending = true;
        string encoded = base64!;
        var kind = Kind.Value;
        string session = SessionId.Value;
        var destination = JoinUrl.Value;
        var previous = ThumbnailUrl.Value;
        // decode and disk write on a background task, the ThumbnailUrl write goes back to the world thread since it's
        // a datamodel field
        StartTask(async () =>
        {
            string? saved = null;
            try
            {
                await WorldContext.ToBackground();
                var bytes = Convert.FromBase64String(encoded);
                var db = Engine.Current?.LocalDB;
                if (bytes.Length > 0 && db != null)
                    saved = await db.SaveAssetAsync(bytes, ".jpg").ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                LumoraLogger.Warn($"WorldLink: couldn't prepare a thumbnail: {ex.Message}");
            }

            await WorldContext.ToWorld();
            _thumbnailPending = false;
            if (IsDestroyed || Kind.Value != kind || SessionId.Value != session
                || !Equals(JoinUrl.Value, destination) || !Equals(ThumbnailUrl.Value, previous))
                return;
            if (!string.IsNullOrEmpty(saved))
            {
                ThumbnailUrl.Value = new Uri(saved!);
                _thumbnailSource = source;
            }
            else if (!string.IsNullOrEmpty(url) && Uri.TryCreate(url, UriKind.Absolute, out var fallback))
            {
                ThumbnailUrl.Value = fallback;
                _thumbnailSource = url;
            }
        });
    }

    // LIVE COUNT

    // the machine that made the link counts for it, from its own open worlds and its own list. a guests orb asking
    // the host would hand them the hosts view of its other sessions -xlinka
    public override void OnCommonUpdate()
    {
        base.OnCommonUpdate();

        if (Kind.Value is not (WorldLinkKind.Session or WorldLinkKind.PublishedWorld) || !IsMintedHere)
            return;

        _userPollCountdown -= World.Time.Delta;
        if (_userPollCountdown > 0f)
            return;
        _userPollCountdown = UserPollInterval;

        if (Kind.Value == WorldLinkKind.PublishedWorld)
        {
            CountPublished();
            if (PublishedWorldLookup.Read(PublishedWorldId.Value)?.World is { } record)
                WriteMature(record.Mature);
            return;
        }

        string id = SessionId.Value;
        if (string.IsNullOrEmpty(id))
            return;

        var open = OpenWorld;
        if (open != null)
        {
            WriteCounts(open.UserCount, open.Configuration?.MaxUsers.Value ?? MaxUsers.Value);
            WriteMature(MatureOf(open));
            OfferThumbnail(open.PreviewThumbnailBase64, null);
            return;
        }

        var browser = FindBrowser();
        var sessions = browser?.GetSessions();
        if (sessions == null)
            return;
        for (int i = 0; i < sessions.Count; i++)
        {
            var entry = sessions[i];
            if (!string.Equals(entry.SessionId, id, StringComparison.Ordinal))
                continue;
            WriteCounts(entry.ActiveUsers, entry.MaxUsers);
            WriteMature(entry.Mature);
            OfferThumbnail(entry.ThumbnailBase64, entry.ThumbnailUrl);
            return;
        }
    }

    // only trust the list. accounts without the age flag never see 18+ sessions listed, so a missing entry changes nothing
    private void WriteMature(bool mature)
    {
        if (Mature.Value != mature)
            Mature.Value = mature;
    }

    private void CountPublished()
    {
        var sessions = FindBrowser()?.GetSessions();
        if (sessions == null)
            return;
        int total = 0;
        foreach (var entry in sessions)
        {
            if (string.Equals(entry.WorldId, PublishedWorldId.Value, StringComparison.Ordinal))
                total += entry.ActiveUsers;
        }
        WriteCounts(total, 0);
    }

    private void WriteCounts(int active, int max)
    {
        if (ActiveUsers.Value != active)
            ActiveUsers.Value = active;
        if (max > 0 && MaxUsers.Value != max)
            MaxUsers.Value = max;
    }

    // stored link has one address, the live listing has all the hosts including Steam for outside joiners
    internal IReadOnlyList<Uri> JoinAddresses(Uri stored)
    {
        var id = SessionId.Value;
        if (!string.IsNullOrEmpty(id))
        {
            var listed = FindBrowser()?.GetSessions()
                .FirstOrDefault(e => string.Equals(e.SessionId, id, StringComparison.OrdinalIgnoreCase));
            if (listed != null && listed.AllJoinUrls.Count > 0)
            {
                var all = new List<Uri>(listed.AllJoinUrls);
                if (!all.Contains(stored))
                    all.Add(stored);
                return all;
            }
        }
        return new[] { stored };
    }

    // read only, this runs inside a session world's update so it can't attach anything to another world
    // the Worlds screen creates and starts the browser, counts don't move until then
    private static SessionBrowser? FindBrowser()
    {
        var root = Engine.Current?.WorldManager?.UserspaceWorld?.RootSlot;
        if (root == null || root.IsDestroyed)
            return null;
        return root.GetComponent<SessionBrowser>();
    }

    // DESCRIPTION

    public string DescribeState()
    {
        if (_lastRefusal != null && (World?.Time.TotalTime ?? 0d) - _refusedAt < RefusalShown)
            return _lastRefusal;
        string state = DescribeKind();
        return Mature.Value ? UI.Worlds.WorldCard.MatureWord.Resolve() + " · " + state : state;
    }

    private string DescribeKind()
    {
        switch (Kind.Value)
        {
            case WorldLinkKind.PublishedWorld:
                if (IsRemoved)
                    return RemovedWord.Resolve();
                return ActiveUsers.Value switch
                {
                    0 => NobodyHere.Resolve(),
                    var inIt => WorldLinkLocale.Users(inIt).Resolve(),
                };
            case WorldLinkKind.SavedItem:
                return InInventory.Resolve();
            case WorldLinkKind.SavedWorld:
                return (SavedFileIsHere ? WorldLinkLocale.SavedWorld
                    : string.IsNullOrEmpty(HostMachine.Value) ? WorldLinkLocale.OnOther : WorldLinkLocale.On(HostMachine.Value)).Resolve();
            default:
                return WorldLinkLocale.Users(ActiveUsers.Value).Resolve();
        }
    }

    public colorHDR StateColor()
    {
        if (Kind.Value == WorldLinkKind.SavedWorld)
            return SavedFileIsHere ? Clear : Red;
        if (Kind.Value == WorldLinkKind.SavedItem)
            return Clear;
        if (IsRemoved)
            return Red;
        if (IsFocused)
            return Cyan;
        if (IsLocalWorld)
            return Orange;
        if (Kind.Value == WorldLinkKind.PublishedWorld)
            return ActiveUsers.Value > 0 ? Pink : Purple;
        if (JoinUrl.Value == null)
            return Clear;
        return ActiveUsers.Value > 0 ? Pink : Purple;
    }

    public colorHDR ModeColor()
    {
        var tint = UI.DashTheme.ModeTint(Mode.Value);
        return new colorHDR(tint.r, tint.g, tint.b, 1f);
    }

    protected static readonly colorHDR Clear = new colorHDR(0f, 0f, 0f, 0f);
    protected static readonly colorHDR Cyan = new colorHDR(0f, 0.85f, 1f, 1f);
    protected static readonly colorHDR Orange = new colorHDR(1f, 0.55f, 0.1f, 1f);
    protected static readonly colorHDR Pink = new colorHDR(1f, 0f, 0.5f, 1f);
    protected static readonly colorHDR Purple = new colorHDR(0.5f, 0f, 1f, 1f);
    protected static readonly colorHDR Red = new colorHDR(1f, 0.15f, 0.15f, 1f);
    protected static readonly colorHDR Yellow = new colorHDR(1f, 0.9f, 0.2f, 1f);
}
