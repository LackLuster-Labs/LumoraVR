// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Components.Network;
using Lumora.Core.Components.UI.Worlds;
using Lumora.Core.Localization;
using Lumora.Core.Management;
using Lumora.Core.Math;
using Lumora.Core.WorldBrowsing;

namespace Lumora.Core.Components.UI;

// the Worlds window. its sheets come up in the simple menu too, without the lists
// data comes from WorldDirectory, nothing here keeps its own - xlinka
[ComponentCategory("Hidden")]
public sealed partial class WorldsScreen : WidgetScreen, IDashboardKeyInput
{
    private const double SaidSeconds = 6.0;
    private const float SaidHeight = 34f;

    private static readonly LocaleText JoinFailedWord = "Worlds.Join.Failed".AsLocale("Couldn't join '{0}': {1}");
    private static readonly LocaleText RecentGone = "Worlds.Recent.Gone".AsLocale("That session has ended. Here is its world.");
    private static readonly LocaleText RecentNoWorld = "Worlds.Recent.NoWorld".AsLocale("That session has ended and its world isn't published.");
    private static readonly LocaleText HostedWord = "Worlds.Published.Hosted".AsLocale("Now hosting '{0}'.");
    private static LocaleText Switching(string name) => "Worlds.Switching".AsLocale("Switching to '{0}'…", name);
    private static LocaleText JoinBusy(string name) => "Worlds.Join.Busy".AsLocale("Already joining '{0}' - one at a time.", name);
    private static LocaleText LinkPlaced(string what, in LocaleText label)
        => "Worlds.Link.Placed".AsLocale("{0, select, orb {Orb} other {Portal}} for '{1}' is in front of you.", what, label);
    private static LocaleText LinkFailed(string what, in LocaleText reason)
        => "Worlds.Link.Failed".AsLocale("Couldn't place that {0, select, orb {orb} other {portal}}: {1}.", what, reason);
    private static readonly LocaleText LinkRefused = "Worlds.Link.Refused".AsLocale("refused");
    private static readonly LocaleText ThatWorld = "Worlds.Link.ThatWorld".AsLocale("that world");

    private BigWorldsPage? _page;

    private Slot? _saidSlot;
    private RoundedPanel? _saidPlate;
    private Text? _saidText;
    private double _saidUntil = -1;
    private float _saidFoot;

    private Management.WorldManager? _hookedManager;

    // a name per open world that lasts as long as it is open, a world has no id of its own
    private readonly List<World> _openWorlds = new();
    private readonly Dictionary<World, string> _keys = new();
    private int _nextKey;
    private bool _openDirty = true;

    private bool _groupsReading;

    private static Management.WorldManager? Manager => Lumora.Core.Engine.Current?.WorldManager;

    protected internal override bool ToEdges => true;

    internal BigWorldsPage? Page => _page;
    internal string SaidShown => _saidSlot?.ActiveSelf.Value == true ? _saidText!.Content.Value : string.Empty;

    // BUILD

    protected override void BuildContent(UIBuilder builder)
    {
        ResolveDashboard();
        var root = builder.Current;
        BuildSheets(root);

        _saidSlot = SettingsUI.Child(root, "Said", new float2(0.5f, 0f), new float2(0.5f, 0f), float2.Zero, float2.Zero);
        _saidSlot.OrderOffset.Value = 50;
        _saidSlot.AttachComponent<DrawBatchRoot>();
        _saidPlate = SettingsUI.Panel(_saidSlot, DashTheme.SurfaceHover, BigPaint.CardRim, DashTheme.RadiusControl);
        _saidText = SettingsUI.FillLabel(_saidSlot, "Words", SemiboldFont, DashTheme.FontSmall, DashTheme.Text).Shrinks();
        _saidText.HitTarget.Value = false;
        _saidSlot.ActiveSelf.Value = false;
    }

    private BigWorldsPage ThePage()
    {
        var root = ContentSlot!;
        if (_page == null)
        {
            _page = SettingsUI.Fill(root, "Page").AttachComponent<BigWorldsPage>();
            _page.Bind(this);
            _page.Slot.ActiveSelf.Value = false;
        }
        if (!_page.Built)
            _page.Show();
        return _page;
    }

    protected override void OnFrame(bool inMenu)
    {
        base.OnFrame(inMenu);
        if (inMenu)
            _page?.Hide();
        PlaceSheets();
    }

    // SHOW / LIVE UPDATES

    protected override void OnShow()
    {
        base.OnShow();
        Subscribe();
        WorldDirectory.Wake();
        ReadMyGroups();
        _ = AccountEmail.RecheckAsync();
        _openDirty = true;
        if (InMenu)
            return;
        var page = ThePage();
        page.Show();
        // a sheet can already be up from the simple menu, before there was a page to stand in
        PlaceSheets();
        if (SheetUp)
            page.CoverWith(sheet: true);
    }

    protected override void OnHide()
    {
        base.OnHide();
        _page?.Hide();
    }

    public override void OnDestroy()
    {
        Unsubscribe();
        base.OnDestroy();
    }

    private void Subscribe()
    {
        var manager = Manager;
        if (manager == null || ReferenceEquals(manager, _hookedManager))
            return;
        Unsubscribe();
        manager.WorldAdded += OnWorldsChanged;
        manager.WorldRemoved += OnWorldsChanged;
        _hookedManager = manager;
    }

    private void Unsubscribe()
    {
        if (_hookedManager == null)
            return;
        _hookedManager.WorldAdded -= OnWorldsChanged;
        _hookedManager.WorldRemoved -= OnWorldsChanged;
        _hookedManager = null;
    }

    private void OnWorldsChanged(World world) => _openDirty = true;

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        if (Slot?.IsActive != true)
            return;
        TickSheets();
        // also goes when the foot grows, a join strip is there then
        if (_saidUntil >= 0 && ((World?.Time.TotalTime ?? 0) > _saidUntil || (_page?.Foot ?? 0f) > _saidFoot))
            Unsay();
    }

    // ids for the My groups filter. read on every show so a sign in or a newly joined group counts, and cleared when
    // signed out so no stale list stays - xlinka
    private void ReadMyGroups()
    {
        var groups = Feed.Filter!.Groups;
        if (!HostForGroups.SignedIn)
        {
            groups.Clear();
            return;
        }
        if (_groupsReading)
            return;
        _groupsReading = true;
        StartTask(async () =>
        {
            var ids = await HostForGroups.FetchMyGroupIdsAsync();
            await WorldContext.ToWorld();
            _groupsReading = false;
            if (IsDestroyed)
                return;
            groups.Clear();
            foreach (var id in ids)
                groups.Add(id);
            Feed.Touch();
        });
    }

    internal IReadOnlyList<World> OpenWorlds
    {
        get
        {
            if (!_openDirty && !_openWorlds.Exists(static w => w.IsDestroyed))
                return _openWorlds;
            _openDirty = false;
            _openWorlds.Clear();
            var manager = Manager;
            if (manager != null)
            {
                foreach (var world in manager.Worlds)
                {
                    if (world == null || world.IsDestroyed || ReferenceEquals(world, manager.UserspaceWorld)
                        || world.Focus is World.WorldFocus.Overlay or World.WorldFocus.PrivateOverlay)
                        continue;
                    _openWorlds.Add(world);
                }
            }
            foreach (var gone in new List<World>(_keys.Keys))
            {
                if (!_openWorlds.Contains(gone))
                    _keys.Remove(gone);
            }
            return _openWorlds;
        }
    }

    internal string KeyOf(World world)
    {
        if (!_keys.TryGetValue(world, out var key))
            _keys[world] = key = "open:" + ++_nextKey;
        return key;
    }

    private QuickWorldEntry EntryOf(World world) => new()
    {
        Key = KeyOf(world),
        Name = Management.WorldManager.DisplayName(world),
        Open = world,
        PictureInline = world.PreviewThumbnailBase64,
        Mature = IsMature(world),
    };

    private List<QuickWorldEntry> OpenEntries()
    {
        var entries = new List<QuickWorldEntry>();
        foreach (var world in OpenWorlds)
            entries.Add(EntryOf(world));
        return entries;
    }

    // guests have no session listing of their own, so read the world's session metadata
    private static bool IsMature(World world)
    {
        if (world.Session?.Metadata?.Mature == true)
            return true;
        var settings = world.RootSlot?.GetComponent<WorldSettings>();
        if (settings?.Mature.Value == true)
            return true;
        var id = settings?.PublishedFrom.Value;
        return !string.IsNullOrEmpty(id) && PublishedWorldLookup.Read(id)?.World?.Mature == true;
    }

    internal bool CanClose(World world)
        => !world.IsDestroyed && !Management.WorldManager.IsLocalHome(world) && FindFallbackWorld(world) != null;

    internal bool CanPublish(World world)
        => world.IsAuthority && !Management.WorldManager.IsLocalHome(world)
            && (string.IsNullOrEmpty(world.PublishedWorldId) ? !string.IsNullOrEmpty(world.SavedItemId)
                : PublishedWorldLookup.Read(world.PublishedWorldId!)?.World?.CanEdit == true);

    internal void OpenHere(World world)
    {
        if (!world.IsDestroyed)
            ThePage().OpenWorld(EntryOf(world));
    }

    internal void FocusWorld(World world)
    {
        var manager = Manager;
        if (manager == null || world.IsDestroyed)
            return;
        manager.SwitchToWorld(world);
        Say(Switching(Management.WorldManager.DisplayName(world)).Resolve());
    }

    // re-read world state after the confirm, both can move while the dialog is up
    // closing nulls focus with no re-home, focus the fallback BEFORE the bloody destroy -xlinka
    public void CloseWorld(World world)
    {
        if (world == null || world.IsDestroyed || Management.WorldManager.IsLocalHome(world))
            return;

        var fallback = FindFallbackWorld(world);
        string fallbackName = fallback != null ? Management.WorldManager.DisplayName(fallback) : string.Empty;
        ModalHost.Confirm(Slot,
            "Worlds.Close.Title".AsLocale("Close this world?"),
            "Worlds.Close.Message".AsLocale(
                "\"{0}\" closes and anything unsaved in it is gone. You will be moved to \"{1}\".",
                Management.WorldManager.DisplayName(world), fallbackName),
            "Worlds.Close.Confirm".AsLocale("Close World"),
            () => CommitCloseWorld(world));
    }

    private void CommitCloseWorld(World world)
    {
        var manager = Manager;
        if (world == null || world.IsDestroyed || Management.WorldManager.IsLocalHome(world))
            return;

        // re-read, worlds can close while the dialog is up and the last one must never be closable
        var fallback = FindFallbackWorld(world);
        if (manager == null || fallback == null)
        {
            Say("Worlds.Close.NoFallback".AsLocale("That's your only open world - nowhere to go if it closes.").Resolve(), warn: true);
            return;
        }

        string name = Management.WorldManager.DisplayName(world);
        if (ReferenceEquals(world, manager.FocusedWorld))
            manager.SwitchToWorld(fallback);
        manager.DestroyWorld(world);
        _openDirty = true;
        Say("Worlds.Close.Closed".AsLocale("Closed '{0}'.", name).Resolve());
    }

    // local home first, else any other running world
    private World? FindFallbackWorld(World closing)
    {
        World? any = null;
        foreach (var world in OpenWorlds)
        {
            if (ReferenceEquals(world, closing) || world.IsDestroyed || world.State != World.WorldState.Running)
                continue;
            if (world.Name == "LocalHome")
                return world;
            any ??= world;
        }
        return any;
    }

    public void JoinListedSession(SessionListEntry entry)
    {
        if (entry?.JoinUrl == null)
            return;
        // builds the screen first, Say needs its fields and the screen may never have been shown
        _ = ContentSlot;
        var loader = Lumora.Core.Engine.Current?.WorldLoadingService;
        if (loader != null && loader.IsLoading)
        {
            Say(JoinBusy(loader.CurrentOperation?.WorldName ?? string.Empty).Resolve(), warn: true);
            return;
        }
        JoinFlow.Join(entry);
    }

    internal void Rejoin(RecentVisit visit)
    {
        StartTask(async () =>
        {
            var target = await WorldDirectory.RejoinTargetAsync(visit);
            await WorldContext.ToWorld();
            if (IsDestroyed)
                return;
            if (target != null)
            {
                if (QuickWorldJoin.Join(target) is { } why)
                    Say(why, warn: true);
                return;
            }
            // that session is over, fall back to its world
            if (string.IsNullOrEmpty(visit.WorldId))
            {
                Say(RecentNoWorld.Resolve(), warn: true);
                return;
            }
            OpenWorld(QuickWorldEntry.FromRecent(visit));
            Say(RecentGone.Resolve());
        });
    }

    internal void StartOwnAfterFailure()
    {
        var target = JoinFlow.FailedTarget;
        if (target?.ListedWorldId is not { } id || !id.StartsWith("W-", StringComparison.Ordinal))
            return;
        JoinFlow.Dismiss();
        var info = WorldDirectory.Cached(id);
        var mode = Enum.TryParse<WorldMode>(info?.ModeLock ?? info?.Version?.Mode, ignoreCase: true, out var known) ? known : WorldMode.Social;
        OpenHostAs(new WorldHostTarget(info?.Name ?? target.Name, mode) { WorldId = id, PictureHash = info?.ThumbnailHash });
    }

    // uses what the last sheet ended on, a world's page only asks for the access
    internal async System.Threading.Tasks.Task<string?> StartAsync(QuickWorldEntry entry, World.WorldAccessLevel access)
    {
        if (!entry.Published)
        {
            string? refused = await QuickWorldJoin.Open(entry, access);
            if (refused == null)
                SayLater(HostedWord.WithArgs(entry.Name).Resolve());
            return refused;
        }
        if (_hostAsPage == null)
            TheHostAs().Options.Open();
        var options = _hostAsPage!.Options;
        var choices = new WorldHostChoices(null, access, options.MaxUsers, null, false);
        var listing = options.Listing(null);
        WorldDirectory.SetHostRegion(options.Region);
        var opened = await PublishedWorlds.OpenAsync(entry.WorldId!, choices: choices);
        if (opened.World == null)
            return PublishedWorldWords.Problem(opened.Code, opened.Message);
        WorldDirectory.SetListing(opened.World, listing);
        SayLater(HostedWord.WithArgs(entry.Name).Resolve());
        return null;
    }

    private static readonly LocaleText RenameTitle = "Worlds.Saved.Rename.Title".AsLocale("Rename this list");
    private static readonly LocaleText RenameLabel = "Worlds.Saved.Rename".AsLocale("Rename");
    private static readonly LocaleText CancelLabel = "Modal.Cancel".AsLocale("Cancel");
    private static readonly LocaleText DeleteListLabel = "Worlds.Saved.Delete".AsLocale("Delete list");
    private static readonly LocaleText DeleteListTitle = "Worlds.Saved.Delete.Title".AsLocale("Delete this list?");
    private static readonly LocaleText ClearHistoryLabel = "Worlds.Recent.Clear".AsLocale("Clear history");
    private static readonly LocaleText ClearHistoryTitle = "Worlds.Recent.Clear.Title".AsLocale("Clear where you've been?");
    private static readonly LocaleText ClearHistoryText = "Worlds.Recent.Clear.Message".AsLocale("Your list of recent worlds and sessions is emptied on every device.");
    private static LocaleText DeleteListText(string name) => "Worlds.Saved.Delete.Message".AsLocale("'{0}' goes away. The worlds in it stay as they are.", name);

    private static SavedWorldList? ListOf(string? id)
    {
        foreach (var list in WorldDirectory.Lists)
        {
            if (list.Id == id)
                return list;
        }
        return null;
    }

    internal void RenameList(string? id)
    {
        if (ListOf(id) is not { } list)
            return;
        var request = new ModalRequest
        {
            Title = RenameTitle,
            Invoker = Slot,
            Prompt = true,
            PromptInitial = list.Name,
            CancelIndex = 0,
            DefaultIndex = 1,
            Completed = result =>
            {
                string name = result.Text?.Trim() ?? string.Empty;
                if (result.Index == 1 && name.Length > 0 && name != list.Name)
                    Ask(WorldDirectory.RenameListAsync(list.Id, name));
            },
        };
        request.AddOption(CancelLabel);
        request.AddOption(RenameLabel, ModalOptionStyle.Accent);
        ModalHost.For(Slot)?.Open(request);
    }

    internal void DeleteList(string? id)
    {
        if (ListOf(id) is not { } list)
            return;
        ModalHost.Confirm(Slot, DeleteListTitle, DeleteListText(list.Name), DeleteListLabel, () => Ask(WorldDirectory.DeleteListAsync(list.Id)));
    }

    private void Ask(System.Threading.Tasks.Task<ListAnswer> call)
    {
        StartTask(async () =>
        {
            var answer = await call;
            await WorldContext.ToWorld();
            if (!answer.Ok)
                Say(SaveToListPanel.ProblemWords(answer.Error), warn: true);
            Feed.Touch();
        });
    }

    internal void ClearHistory()
        => ModalHost.Confirm(Slot, ClearHistoryTitle, ClearHistoryText, ClearHistoryLabel, () => StartTask(async () =>
        {
            await WorldDirectory.ClearRecentsAsync();
            await WorldContext.ToWorld();
            Feed.Touch();
        }));

    internal void SayLinked(bool placed, string what, string? name, string? reason)
    {
        var label = string.IsNullOrEmpty(name) ? ThatWorld : LocaleText.Plain(name);
        Say((placed ? LinkPlaced(what, label) : LinkFailed(what, reason != null ? LocaleText.Plain(reason) : LinkRefused)).Resolve(), warn: !placed);
    }

    private void SayLater(string words) => World?.RunSynchronously(() =>
    {
        if (!IsDestroyed)
            Say(words);
    });

    internal void Say(string words, bool warn = false)
    {
        if (_saidSlot == null || _saidText == null || _saidPlate == null || words.Length == 0)
            return;
        ListingStyle.SetText(_saidText, words);
        ListingStyle.SetTextColor(_saidText, warn ? DashTheme.Warning : DashTheme.Text);
        SettingsUI.SetPaint(_saidPlate, DashTheme.SurfaceHover, warn ? BigPaint.SoftRim(DashTheme.Warning) : BigPaint.CardRim);
        float room = RectTransform?.ArrangedRect.width ?? 0f;
        float width = MathF.Min(room > 200f ? room - 40f : 600f, BigAction.Letters(words) * 1.06f + 36f);
        _saidFoot = _page?.Foot ?? 0f;
        float foot = 16f + _saidFoot;
        SettingsUI.SetOffsets(SettingsUI.Rect(_saidSlot), new float2(-width * 0.5f, foot), new float2(width * 0.5f, foot + SaidHeight));
        ListingStyle.SetActive(_saidSlot, true);
        _saidUntil = (World?.Time.TotalTime ?? 0) + SaidSeconds;
        MarkDirty();
    }

    private void Unsay()
    {
        _saidUntil = -1;
        if (_saidSlot != null)
            ListingStyle.SetActive(_saidSlot, false);
        MarkDirty();
    }

    // text fields take keys by themselves, Escape steps back before it closes the dash

    public bool HasFieldFocus => false;

    public bool ConsumeChar(char c) => false;

    public bool ConsumeBackspace() => false;

    public bool ConsumeEnter() => false;

    public bool ConsumeEscape()
    {
        if (InMenu)
            return CloseSheet();
        return _page?.Back() == true;
    }
}
