// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.WorldBrowsing;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI.Worlds;

// starts a session from a published world or a saved one, the mode is held to the owner's lock
internal sealed class HostAsPage : WorldSheet
{
    public static readonly LocaleText Title = "Worlds.HostAs.Title".AsLocale("Host as");
    public static readonly LocaleText MenuLabel = "Worlds.Orb.Menu.HostAs".AsLocale("Host as...");
    private static readonly LocaleText LabelName = "Worlds.HostAs.Name".AsLocale("Session name");
    private static readonly LocaleText LabelMode = "Worlds.HostAs.Mode".AsLocale("Mode");
    private static readonly LocaleText HostLabel = "Worlds.Sheet.Start".AsLocale("Start session");
    private static readonly LocaleText SectionWorld = "Worlds.Sheet.Section.World".AsLocale("The world");
    private static readonly LocaleText YourSave = "Worlds.HostAs.YourSave".AsLocale("Your save");
    private static readonly LocaleText FromSave = "Worlds.HostAs.FromSave".AsLocale("A saved world");
    private static readonly LocaleText Looking = "Worlds.Published.Detail.Loading".AsLocale("Loading this world…");
    private static LocaleText Locked(string mode) => "Worlds.HostAs.Locked".AsLocale("Its owner locked this world to {0}.", mode);
    private static LocaleText Opening(string name) => "Worlds.Published.Hosting".AsLocale("Opening '{0}'…", name);

    private static readonly WorldMode[] Modes = Enum.GetValues<WorldMode>();

    public Action<string>? Hosted;
    public readonly SessionOptionsForm Options;

    private readonly BigAction _host;
    private WorldHostTarget? _target;
    private PublishedWorldInfo? _info;
    private WorldMode _mode = WorldMode.Builder;
    private WorldMode? _lockedTo;
    private string _name = string.Empty;
    private string _facts = string.Empty;
    private bool _ready;
    private bool _busy;
    private int _ticket;

    public HostAsPage(WorldsScreen screen, Dashboard dash, Slot host) : base(screen, dash, host, "HostAs")
    {
        Options = new SessionOptionsForm(Reread);
        _host = AddButton("plus", HostLabel, ActionColour.Of(ActionColour.Host), BigAction.Look.Main, HostPressed);
    }

    public bool CanHost => _host.Available;
    public WorldMode Mode => _mode;

    public void Open(WorldHostTarget target)
    {
        _ticket++;
        _target = target;
        _info = null;
        _busy = false;
        _lockedTo = null;
        _mode = target.Mode;
        _name = target.Name;
        Options.Open();
        _facts = target.WorldId != null ? string.Empty : (target.ItemOwner == InventorySync.Account ? YourSave : FromSave).Resolve();
        _ready = target.Refusal == null && target.WorldId == null;
        Show();
        Arm();
        Say(target.Refusal ?? string.Empty, DashTheme.Warning);
        if (target.WorldId != null)
            AskWorld(target.WorldId);
    }

    private void Arm() => _host.SetAvailable(_ready && !_busy);

    public override void Tick()
    {
        base.Tick();
        Options.Tick();
    }

    private QuickWorldEntry Picture() => _info != null ? QuickWorldEntry.FromWorld(_info) : new QuickWorldEntry
    {
        Key = "hostas",
        Name = _target?.Name ?? string.Empty,
        PictureHash = _target?.PictureHash ?? PublishedWorldLookup.Read(_target?.WorldId ?? string.Empty)?.World?.ThumbnailHash,
    };

    protected override void Compose()
    {
        Section("world", SectionWorld);
        Rows.AddRoot(new SheetPicture("picture", LocaleText.Empty) { Read = Picture, Detail = _facts });
        Rows.AddRoot(new ListingTextField("name", LabelName)
        {
            Read = () => _name,
            Write = text => _name = text ?? string.Empty,
            Placeholder = _target?.Name ?? string.Empty,
            MaxLength = DashTextField.WorldNameLength,
        });
        Rows.AddRoot(new ListingChoice("mode", LabelMode)
        {
            Options = Array.ConvertAll(Modes, m => WorldsLocale.Mode(m).Resolve()),
            Read = () => Array.IndexOf(Modes, _mode),
            Write = index => PickMode(Modes[index]),
            Interactable = _lockedTo == null,
            DetailText = _lockedTo is { } locked ? Locked(WorldsLocale.Mode(locked).Resolve()) : WorldsLocale.ModeHint(_mode),
        });
        Options.AddRows(Rows, access: true);
    }

    private void AskWorld(string worldId)
    {
        Say(Looking, DashTheme.TextMuted);
        int ticket = _ticket;
        Screen.StartTask(async () =>
        {
            var read = await WorldDirectory.GetWorldAsync(worldId);
            await WorldContext.ToWorld();
            if (ticket != _ticket)
                return;
            if (!read.Ok || read.World == null)
            {
                if (read.Error is "not-found" or "removed")
                    PublishedWorldLookup.RememberGone(worldId, read.Error);
                Say(PublishedWorldWords.Problem(read.Error, null), DashTheme.Warning);
                return;
            }
            Take(read.World);
        });
    }

    private void Take(PublishedWorldInfo info)
    {
        PublishedWorldLookup.Remember(info);
        _info = info;
        if (Enum.TryParse<WorldMode>(info.ModeLock, ignoreCase: true, out var locked))
            _lockedTo = locked;
        if (_lockedTo is { } mode)
            _mode = mode;
        else if (Enum.TryParse<WorldMode>(info.Version?.Mode, ignoreCase: true, out var saved))
            _mode = saved;
        _facts = string.IsNullOrEmpty(info.OwnerName) ? string.Empty : QuickWorldLocale.By(info.OwnerName!).Resolve();
        if (info.Mature)
            Options.LockMature();
        _ready = true;
        Arm();
        Hush();
        Rebuild();
    }

    public void PickMode(WorldMode mode)
    {
        if (_lockedTo != null)
            return;
        _mode = mode;
        Rebuild();
    }

    // empty or the local home name keeps the world's own name
    private string? SessionName()
    {
        string typed = _name.Trim();
        return typed.Length == 0 || Management.WorldManager.IsLocalHomeName(typed) ? null : typed;
    }

    private void HostPressed()
    {
        var target = _target;
        if (target == null || _busy)
            return;
        string? name = SessionName();
        // a mature published world is 18+ through its record, nothing for the file to keep
        var choices = new WorldHostChoices(name, Options.Access, Options.MaxUsers, _lockedTo ?? _mode, Options.Mature);
        var listing = Options.Listing(name);
        string shown = name ?? target.Name;
        _busy = true;
        Arm();
        Say(Opening(shown), DashTheme.TextDim);
        Options.Remember();
        // the region is for sessions started from now on, so it goes before the world
        WorldDirectory.SetHostRegion(Options.Region);
        int ticket = _ticket;
        Screen.StartTask(async () =>
        {
            string? refused;
            World? world = null;
            try
            {
                if (target.Refusal != null)
                    refused = target.Refusal;
                else if (target.WorldId != null)
                {
                    var opened = await PublishedWorlds.OpenAsync(target.WorldId, choices: choices);
                    world = opened.World;
                    refused = world != null ? null : PublishedWorldWords.Problem(opened.Code, opened.Message);
                }
                else if (target.ItemId != null)
                {
                    var opened = await SavedWorldLink.OpenWorldAsync(target.ItemId, target.ItemOwner ?? string.Empty, target.ItemFolder ?? string.Empty,
                        target.Name, choices);
                    world = opened.World;
                    refused = opened.Refusal;
                }
                else
                    refused = await target.HostAsync(choices);
            }
            catch (Exception ex)
            {
                refused = PublishedWorldWords.Problem(null, ex.Message);
            }
            await WorldContext.ToWorld();
            if (world != null && refused == null)
                WorldDirectory.SetListing(world, listing);
            if (ticket != _ticket)
                return;
            _busy = false;
            Arm();
            if (refused != null)
                Say(refused, DashTheme.Warning);
            else
                Hosted?.Invoke(shown);
        });
    }
}
