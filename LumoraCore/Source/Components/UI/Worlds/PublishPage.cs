// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.WorldBrowsing;
using Lumora.Nexus.Cloud;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI.Worlds;

internal sealed class PublishPage : WorldSheet
{
    private const float RulesRetrySeconds = 30f;

    public static readonly LocaleText Title = "Worlds.Publish.Title".AsLocale("Publish");
    public static readonly LocaleText LabelName = "Worlds.Create.Name".AsLocale("Name");
    public static readonly LocaleText LabelDescription = "Worlds.Publish.Description".AsLocale("Description");
    public static readonly LocaleText DescriptionHint = "Worlds.Publish.Description.Hint".AsLocale("What is this place? What do people do here?");
    public static readonly LocaleText LabelTags = "Worlds.Publish.Tags".AsLocale("Tags");
    public static readonly LocaleText MoreTagsHint = "Worlds.Publish.Tags.Hint".AsLocale("Another tag");
    public static readonly LocaleText AddTag = "Worlds.Publish.Tags.Add".AsLocale("Add");
    public static readonly LocaleText BadTag = "Worlds.Publish.Tags.Bad".AsLocale("A tag is letters, digits, dashes, dots, plusses or underscores, up to 32 of them.");
    public static readonly LocaleText TooManyTags = "Worlds.Publish.Tags.TooMany".AsLocale("A world has at most {0} tags.");
    public static readonly LocaleText LabelMode = "Worlds.Publish.Mode".AsLocale("Mode lock");
    private static readonly LocaleText LabelContent = "Worlds.Publish.Content".AsLocale("Good to know before visiting");
    private static readonly LocaleText ContentHint = "Worlds.Publish.Content.Hint".AsLocale("Pick any that fit. They show as chips on the world and people can leave them out of searches");
    private static readonly LocaleText LabelPlatform = "Worlds.Publish.Platform".AsLocale("Runs on");
    private static readonly LocaleText PlatformUnknown = "Worlds.Publish.Platform.Unknown".AsLocale("Not tested");
    private static readonly LocaleText PlatformStandalone = "Worlds.Device.Standalone".AsLocale("Works on standalone");
    private static readonly LocaleText PlatformPc = "Worlds.Device.Pc".AsLocale("PC only");
    public static readonly LocaleText ModeNone = "Worlds.Publish.Mode.None".AsLocale("None");
    public static readonly LocaleText LabelVisibility = "Worlds.Publish.Visibility".AsLocale("Who can find it");
    public static readonly LocaleText Private = "Worlds.Publish.Visibility.Private".AsLocale("Private");
    public static readonly LocaleText Unlisted = "Worlds.Publish.Visibility.Unlisted".AsLocale("Unlisted");
    public static readonly LocaleText Listed = "Worlds.Publish.Visibility.Listed".AsLocale("Listed");
    public static readonly LocaleText PrivateHint = "Worlds.Publish.Visibility.Private.Hint".AsLocale("Only you can see it or open it");
    public static readonly LocaleText UnlistedHint = "Worlds.Publish.Visibility.Unlisted.Hint".AsLocale("Anyone holding an orb of it can open it. It isn't on any list");
    public static readonly LocaleText ListedHint = "Worlds.Publish.Visibility.Listed.Hint".AsLocale("Anyone can find it in the world lists");
    public static readonly LocaleText Mature = "Worlds.Publish.Mature".AsLocale("Mature");
    public static readonly LocaleText MatureHint = "Worlds.Publish.Mature.Hint".AsLocale("Kept off the lists, and only for accounts with a verified age");
    public static readonly LocaleText MatureForced = "Worlds.Publish.Mature.Forced".AsLocale("One of its tags marks it as mature, so this stays on");
    public static readonly LocaleText Copies = "Worlds.Publish.Copies".AsLocale("Allow copies");
    public static readonly LocaleText CopiesHint = "Worlds.Publish.Copies.Hint".AsLocale("Off: nobody but your side can save a copy of it while they are in it");
    public static readonly LocaleText ChoosePicture = "Worlds.Publish.Picture.Choose".AsLocale("Choose picture");
    public static readonly LocaleText UseView = "Worlds.Publish.Picture.View".AsLocale("Use my view");
    public static readonly LocaleText PickerEmpty = "Worlds.Publish.Picture.Empty".AsLocale("Nothing with a picture here.");
    public static readonly LocaleText PictureUploading = "Worlds.Publish.Picture.Uploading".AsLocale("Sending your picture…");
    public static readonly LocaleText PictureFailed = "Worlds.Publish.Picture.Failed".AsLocale("That picture couldn't be sent. Try again in a moment.");
    public static readonly LocaleText NoView = "Worlds.Publish.Picture.NoView".AsLocale("There is no clean view of this world yet. Close the dash for a moment and try again.");
    public static readonly LocaleText Publish = "Worlds.Publish.Button".AsLocale("Publish");
    public static readonly LocaleText SaveDetails = "Worlds.Publish.SaveDetails".AsLocale("Save details");
    public static readonly LocaleText Update = "Worlds.Publish.Update".AsLocale("Update");
    public static readonly LocaleText Unlist = "Worlds.Publish.Unlist".AsLocale("Unlist");
    public static readonly LocaleText Delete = "Worlds.Publish.Delete".AsLocale("Delete");
    public static readonly LocaleText DeleteTitle = "Worlds.Publish.Delete.Title".AsLocale("Delete this published world?");
    public static readonly LocaleText DeleteMessage = "Worlds.Publish.Delete.Message".AsLocale("\"{0}\" comes off every list and orbs of it will say it was removed. People in a session of it stay until they leave. Your save stays in your inventory.");
    public static readonly LocaleText Looking = "Worlds.Publish.Looking".AsLocale("Looking for this save's world…");
    public static readonly LocaleText Working = "Worlds.Publish.Working".AsLocale("Working…");
    public static readonly LocaleText Published = "Worlds.Publish.Done".AsLocale("Published as version {0}.");
    public static readonly LocaleText Saved = "Worlds.Publish.Saved".AsLocale("Details saved.");
    public static readonly LocaleText Updated = "Worlds.Publish.Updated".AsLocale("Updated to version {0}.");
    public static readonly LocaleText Unchanged = "Worlds.Publish.Unchanged".AsLocale("Your save hasn't changed since version {0}, so there is nothing to update.");
    public static readonly LocaleText DidUnlist = "Worlds.Publish.Unlisted".AsLocale("Unlisted. Orbs of it still work, and it is off the lists.");
    public static readonly LocaleText Deleted = "Worlds.Publish.Deleted".AsLocale("Deleted \"{0}\".");
    public static readonly LocaleText UnsavedNote = "Worlds.Publish.Unsaved".AsLocale("This world has changes you haven't saved. Publishing takes your last save, so save first to include them.");
    public static readonly LocaleText NewNote = "Worlds.Publish.New".AsLocale("Fill in what people should see, then publish. You can change all of it later.");
    public static readonly LocaleText NeedsSave = "Worlds.Publish.NeedsSave".AsLocale("Save this world first. Publishing works from a save.");
    public static readonly LocaleText NotOwner = "Worlds.Publish.NotOwner".AsLocale("This world isn't yours to publish.");
    public static readonly LocaleText StillSaving = "Worlds.Publish.StillSaving".AsLocale("Your save is still uploading. Try again when it has finished.");
    public static readonly LocaleText Facts = "Worlds.Publish.Facts".AsLocale("Version {0} · {1} · published {2}");
    public static readonly LocaleText FactsHidden = "Worlds.Publish.Facts.Hidden".AsLocale("Hidden by staff: {0}");
    public static readonly LocaleText FactsTakenDown = "Worlds.Publish.Facts.TakenDown".AsLocale("Taken down, so it can't be changed.");

    private static readonly LocaleText SectionWorld = "Worlds.Sheet.Section.World".AsLocale("The world");
    private static readonly LocaleText SectionFind = "Worlds.Publish.Section.Find".AsLocale("Finding it");
    private static readonly LocaleText SectionVisit = "Worlds.Publish.Section.Visit".AsLocale("Visiting it");
    private static readonly LocaleText TagField = "Worlds.Publish.Tags.Own".AsLocale("Your own tag");
    private static readonly LocaleText TagFieldHint = "Worlds.Publish.Tags.Own.Hint".AsLocale("Enter puts it with the others, a press on a tag takes it off again");
    private static readonly LocaleText ModeLockHint = "Worlds.Publish.Mode.Hint".AsLocale("Holds every session of it to that mode, whoever hosts it");

    private static readonly string?[] Locks = { null, WorldMode.Builder.ToString(), WorldMode.Social.ToString(), WorldMode.Event.ToString() };
    private static readonly string[] Visibilities = { WorldVisibility.Listed, WorldVisibility.Unlisted, WorldVisibility.Private };
    private static readonly string[] Platforms = { WorldPlatforms.Unknown, WorldPlatforms.Standalone, WorldPlatforms.PcOnly };

    public Action? Changed;
    public Action<string>? Closed;

    private readonly PeoplePictureCache _pictures;
    private readonly InventoryPicker _picker;
    private readonly BigAction _primary;
    private readonly BigAction _update;
    private readonly BigAction _unlist;
    private readonly BigAction _delete;

    private PublishedWorldInfo? _info;
    private string? _itemId;
    private World? _world;
    private string _saveName = string.Empty;
    private string? _savePicture;
    private string _name = string.Empty;
    private string _description = string.Empty;
    private string _freeTag = string.Empty;
    private string? _draftPicture;
    private string? _draftMode;
    private string _draftVisibility = WorldVisibility.Listed;
    private bool _draftMature;
    private bool _draftCopies;
    private readonly List<string> _draftLabels = new();
    private string _draftPlatform = string.Empty;
    private readonly List<string> _draftTags = new();
    private bool _busy;
    private bool _picking;
    private int _ticket;
    private WorldTagRules? _rules;
    private bool _rulesAsked;
    private double _rulesAgain;

    public BigAction PrimaryButton => _primary;
    public BigAction UpdateButton => _update;
    public BigAction UnlistButton => _unlist;
    public BigAction DeleteButton => _delete;
    public bool Picking => _picking;
    public IReadOnlyList<string> DraftTags => _draftTags;
    public string DraftVisibility => _draftVisibility;

    public PublishPage(WorldsScreen screen, Dashboard dash, Slot host) : base(screen, dash, host, "Publish")
    {
        var pictures = screen.Slot.AddSlot("PickerPictures");
        pictures.ActiveSelf.Value = false;
        _pictures = new PeoplePictureCache(pictures);
        _picker = new InventoryPicker(() => new CloudInventorySource(), () => screen.World, () => _picking, () =>
        {
            if (_picking)
                Rebuild();
        });
        View.Templates.MapKind(PeopleScreen.KindTiles, new PeopleTileRowTemplate(Fonts, TilePress, _pictures, dash.IconProvider("files"), dash.IconProvider("back"), dash.IconProvider));
        _primary = AddButton("broadcast", Publish, ActionColour.Of(ActionColour.Publish), BigAction.Look.Main, PrimaryPressed);
        _update = AddButton("refresh", Update, ActionColour.Of(ActionColour.Publish), BigAction.Look.Plain, UpdatePressed);
        _unlist = AddButton("eye", Unlist, ActionColour.Of(ActionColour.Publish), BigAction.Look.Plain, UnlistPressed);
        _delete = AddButton("trash", Delete, ActionColour.Destroy, BigAction.Look.Danger, DeletePressed);
    }

    private void TilePress(Button button, ListingRow row, int index) => button.Clicked += (_, _) =>
    {
        if (row.Item is PeopleTileRowItem tiles && index < tiles.Tiles.Count)
            PickTile(tiles.Tiles[index]);
    };

    // OPENING

    // a save that already has a published world opens it for editing, otherwise it's a new publish
    public void OpenForSave(string itemId, string saveName, string? savePicture, World? world)
    {
        Reset();
        _itemId = itemId;
        _world = world;
        _saveName = saveName;
        _savePicture = savePicture ?? InventorySync.Find(itemId)?.ToEntry().ThumbnailHash;
        _name = saveName;
        if (world != null)
        {
            _description = world.RootSlot?.GetComponent<WorldSettings>()?.Description.Value ?? string.Empty;
            _draftTags.AddRange(PublishedWorlds.TagsOf(world));
        }
        Apply();
        Say(Looking, DashTheme.TextMuted);
        int ticket = _ticket;
        var client = Engine.Current?.CDNClient;
        if (client == null)
            return;
        Screen.StartTask(async () =>
        {
            var found = await client.GetPublishedWorldsFromItem(itemId);
            await WorldContext.ToWorld();
            if (ticket != _ticket)
                return;
            if (found.Success && found.Data?.Items is { Count: > 0 } items)
            {
                Take(items[0]);
                Hush();
            }
            else if (found.Failed)
                Say(PublishedWorldWords.Problem(found.Error, found.Message), DashTheme.Warning);
            else
                Say(world != null && world.HasUnsavedChanges() ? UnsavedNote : NewNote, DashTheme.TextMuted);
        });
    }

    public void OpenForWorld(PublishedWorldInfo info, World? world)
    {
        Reset();
        _world = world;
        _saveName = info.Name;
        Take(info);
    }

    private void Reset()
    {
        _ticket++;
        _info = null;
        _itemId = null;
        _world = null;
        _saveName = _name = _description = _freeTag = string.Empty;
        _savePicture = null;
        _draftPicture = null;
        _draftMode = null;
        _draftVisibility = WorldVisibility.Listed;
        _draftMature = false;
        _draftCopies = false;
        _draftTags.Clear();
        _draftLabels.Clear();
        _draftPlatform = string.Empty;
        _busy = false;
        _picking = false;
        Hush();
        if (!Root.ActiveSelf.Value)
            Show();
    }

    private void Take(PublishedWorldInfo info)
    {
        _info = info;
        _saveName = _name = info.Name;
        _description = info.Description;
        _draftTags.Clear();
        _draftTags.AddRange(info.Tags);
        _draftMode = string.IsNullOrEmpty(info.ModeLock) ? null : info.ModeLock;
        _draftVisibility = info.Visibility;
        _draftMature = info.Mature;
        _draftCopies = info.AllowCopies;
        _draftLabels.Clear();
        _draftLabels.AddRange(info.Labels);
        _draftPlatform = info.Platform ?? string.Empty;
        _draftPicture = null;
        Apply();
    }

    private void Apply()
    {
        bool have = _info != null;
        bool mine = have && _info!.CanEdit;
        _primary.Set(have ? SaveDetails : Publish, have ? "save" : "broadcast");
        _primary.SetAvailable(!have || mine);
        Offer(_update, mine);
        Offer(_unlist, mine && _info!.Visibility == WorldVisibility.Listed);
        Offer(_delete, mine);
        RelayFoot();
        Rebuild();
    }

    private static string FactsLine(PublishedWorldInfo info)
    {
        var parts = new List<string>(2);
        if (info.Version != null)
        {
            var when = info.FirstPublishedAt ?? info.CreatedAt;
            parts.Add(F(Facts, info.Version.Number, Inventory.FormatBytes(info.Version.TotalBytes), PlayerCulture.Day(when)));
        }
        if (info.Moderation == "TakenDown")
            parts.Add(FactsTakenDown.Resolve());
        else if (info.Moderation == "Hidden")
            parts.Add(F(FactsHidden, info.HiddenReason ?? string.Empty));
        return string.Join("\n", parts);
    }

    public override void Tick()
    {
        base.Tick();
        if (_pictures.Settle())
            View.RefreshValues();
        ReadRules();
    }

    // the categories come from the service. retrying right away hammers a down service from every open screen as fast as it
    // answers, so wait -xlinka
    private void ReadRules()
    {
        double now = Screen.World?.Time.TotalTime ?? 0;
        if (_rulesAsked || now < _rulesAgain || Engine.Current?.CDNClient is not { } client)
            return;
        _rulesAsked = true;
        Screen.StartTask(async () =>
        {
            var read = await client.GetWorldTagRules();
            await WorldContext.ToWorld();
            if (read.Success)
            {
                _rules = read.Data;
                if (Root.ActiveSelf.Value)
                    Rebuild();
                return;
            }
            _rulesAsked = false;
            _rulesAgain = now + RulesRetrySeconds;
        });
    }

    private QuickWorldEntry Picture() => new()
    {
        Key = "publish",
        Name = string.IsNullOrWhiteSpace(_name) ? _saveName : _name,
        PictureHash = _draftPicture ?? _info?.ThumbnailHash ?? _savePicture,
    };

    private bool CanTakeView => _world != null && ReferenceEquals(_world, Engine.Current?.WorldManager?.FocusedWorld);

    protected override void Compose()
    {
        Section("world", SectionWorld);
        var picture = new SheetPicture("picture", LocaleText.Empty) { Read = Picture, Detail = _info != null ? FactsLine(_info) : string.Empty };
        picture.Buttons.Add((ChoosePicture, "image", TogglePicker));
        if (CanTakeView)
            picture.Buttons.Add((UseView, "camera", TakeView));
        Rows.AddRoot(picture);
        if (_picking)
            ComposePicker();
        Rows.AddRoot(new ListingTextField("name", LabelName) { Read = () => _name, Write = text => { _name = text ?? string.Empty; Reread(); }, MaxLength = DashTextField.WorldNameLength });
        Rows.AddRoot(new SheetArea("description", LabelDescription)
        {
            Read = () => _description,
            Write = text => _description = text ?? string.Empty,
            Placeholder = DescriptionHint,
            MaxLength = 2048,
            Tall = 92f,
        });

        // publishing is public by default, so the visibility row comes first
        Section("find", SectionFind);
        Rows.AddRoot(new ListingChoice("visibility", LabelVisibility)
        {
            Options = new[] { Listed.Resolve(), Unlisted.Resolve(), Private.Resolve() },
            Read = () => Array.IndexOf(Visibilities, _draftVisibility),
            Write = index => Pick(() => _draftVisibility = Visibilities[index]),
            DetailText = _draftVisibility == WorldVisibility.Listed ? ListedHint : _draftVisibility == WorldVisibility.Unlisted ? UnlistedHint : PrivateHint,
        });
        var tags = new List<(string, string, string)>();
        foreach (var category in _rules?.Categories ?? new List<string>())
            tags.Add((category, WorldTagWords.Label(category), string.Empty));
        foreach (var tag in _draftTags)
        {
            if (!IsCategory(tag))
                tags.Add((tag, "#" + tag, string.Empty));
        }
        if (tags.Count > 0)
            Rows.AddRoot(new SheetPicks("tags", LabelTags) { Options = tags, Picked = _draftTags.Contains, Press = tag => Pick(() => ToggleTag(tag)) });
        Rows.AddRoot(new ListingTextField("owntag", TagField)
        {
            Read = () => _freeTag,
            Write = AddFreeTag,
            Placeholder = MoreTagsHint.Resolve(),
            MaxLength = WorldTags.MaxLength,
            DetailText = TagFieldHint,
        });

        Section("visit", SectionVisit);
        Rows.AddRoot(new ListingChoice("mode", LabelMode)
        {
            Options = Array.ConvertAll(Locks, mode => mode == null ? ModeNone.Resolve() : WorldsLocale.Mode(Enum.Parse<WorldMode>(mode)).Resolve()),
            Read = () => Array.FindIndex(Locks, mode => string.Equals(mode, _draftMode, StringComparison.OrdinalIgnoreCase)),
            Write = index => _draftMode = Locks[index],
            DetailText = ModeLockHint,
        });
        Rows.AddRoot(new ListingChoice("platform", LabelPlatform)
        {
            Options = new[] { PlatformUnknown.Resolve(), PlatformStandalone.Resolve(), PlatformPc.Resolve() },
            Read = () => Array.IndexOf(Platforms, _draftPlatform),
            Write = index => _draftPlatform = Platforms[index],
        });
        var labels = new List<(string, string, string)>();
        foreach (var id in WorldLabels.All)
            labels.Add((id, WorldBrowsingWords.Label(id), WorldBrowsingWords.LabelHint(id)));
        Rows.AddRoot(new SheetPicks("labels", LabelContent)
        {
            Options = labels,
            Picked = _draftLabels.Contains,
            Press = id => Pick(() => ToggleLabel(id)),
            Detail = _draftLabels.Count == 0 ? ContentHint.Resolve() : string.Join(", ", _draftLabels.Select(WorldBrowsingWords.LabelHint)),
        });
        bool forced = MarkedMature;
        Rows.AddRoot(new ListingToggle("mature", Mature)
        {
            Read = () => _draftMature || MarkedMature,
            Write = value => _draftMature = value,
            Interactable = !forced,
            DetailText = forced ? MatureForced : MatureHint,
        });
        Rows.AddRoot(new ListingToggle("copies", Copies) { Read = () => _draftCopies, Write = value => _draftCopies = value, DetailText = CopiesHint });
    }

    private void ComposePicker()
    {
        var tiles = _picker.Tiles(out int choosable);
        bool loading = _picker.Load == InventoryPicker.LoadState.Loading;
        string said = loading ? PeopleLocale.Loading.Resolve() : _picker.Problem ?? (choosable == 0 ? PickerEmpty.Resolve() : string.Empty);
        Rows.AddRoot(new ListingLabel("path", LocaleText.Plain(_picker.Path(ChoosePicture.Resolve())), () => said));
        if (!loading)
            _picker.AddRows(Rows, tiles, Fit.Measured ? Fit.Width : 800f);
    }

    private void Pick(Action write)
    {
        write();
        Rebuild();
    }

    private bool IsCategory(string tag) => _rules?.Categories.Contains(tag) == true;

    private bool MarkedMature => _rules?.MatureWords is { } words && _draftTags.Any(words.Contains);

    private void ToggleTag(string tag)
    {
        if (_draftTags.Remove(tag))
            return;
        int most = _rules?.MaxTags ?? WorldTags.MaxTags;
        if (_draftTags.Count >= most)
            Say(F(TooManyTags, most), DashTheme.Warning);
        else
            _draftTags.Add(tag);
    }

    private void AddFreeTag(string typed)
    {
        _freeTag = string.Empty;
        if (string.IsNullOrWhiteSpace(typed))
            return;
        var tag = WorldTags.Normalize(typed);
        if (tag == null || WorldTags.IsSystem(typed))
        {
            _freeTag = typed;
            Say(BadTag, DashTheme.Warning);
            return;
        }
        Hush();
        // the row is still writing its own text here, so removing it has to wait an update
        Screen.World?.RunInUpdates(1, () =>
        {
            if (!_draftTags.Contains(tag))
                Pick(() => ToggleTag(tag));
        });
    }

    private void ToggleLabel(string id)
    {
        if (!_draftLabels.Remove(id))
            _draftLabels.Add(id);
    }

    // PICTURE

    private void TogglePicker()
    {
        _picking = !_picking;
        if (_picking)
            _picker.Open(items: false);
        Rebuild();
    }

    private void PickTile(PeopleTile tile)
    {
        if (_picker.Step(tile))
            return;
        _picker.PictureOf(tile, hash =>
        {
            _draftPicture = hash;
            _picking = false;
            Rebuild();
        });
    }

    private void TakeView()
    {
        var client = Engine.Current?.CDNClient;
        var bytes = ViewOfWorld();
        if (client == null || bytes == null || bytes.Length == 0)
        {
            Say(NoView, DashTheme.Warning);
            return;
        }
        Say(PictureUploading, DashTheme.TextDim);
        int ticket = _ticket;
        Screen.StartTask(async () =>
        {
            string hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
            var sent = await client.UploadContent(bytes, hash, ".jpg", "image/jpeg");
            await WorldContext.ToWorld();
            if (ticket != _ticket)
                return;
            if (sent.Failed)
            {
                Say(PictureFailed, DashTheme.Warning);
                return;
            }
            _draftPicture = hash;
            Hush();
            Rebuild();
        });
    }

    private byte[]? ViewOfWorld()
    {
        var input = Engine.Current?.InputInterface;
        if (input != null && input.TryCaptureWorldView(512, 288, out var jpeg) && jpeg != null && jpeg.Length > 0)
            return jpeg;
        return _world?.PreviewThumbnailBase64 is { Length: > 0 } kept ? Convert.FromBase64String(kept) : null;
    }

    // ACTIONS

    private PublishedWorldDraft Draft() => new()
    {
        Name = string.IsNullOrWhiteSpace(_name) ? _saveName : _name.Trim(),
        Description = _description.Trim(),
        Tags = _draftTags.ToList(),
        ThumbnailHash = _draftPicture,
        Mature = _draftMature || MarkedMature,
        AllowCopies = _draftCopies,
        // empty clears the lock on an edit, a publish has none
        ModeLock = _draftMode ?? (_info != null ? string.Empty : null),
        Labels = _draftLabels.ToList(),
        Platform = _draftPlatform,
    };

    private void Run(Func<LumoraClient, System.Threading.Tasks.Task<ApiResponse<PublishedWorldInfo>>> call, Func<PublishedWorldInfo, string> said)
    {
        var client = Engine.Current?.CDNClient;
        if (_busy || client == null)
            return;
        _busy = true;
        Say(Working, DashTheme.TextDim);
        int ticket = _ticket;
        Screen.StartTask(async () =>
        {
            ApiResponse<PublishedWorldInfo> answer;
            try
            {
                answer = await call(client);
            }
            catch (Exception ex)
            {
                answer = ApiResponse<PublishedWorldInfo>.Fail(System.Net.HttpStatusCode.ServiceUnavailable, ex.Message);
            }
            await WorldContext.ToWorld();
            if (ticket != _ticket)
                return;
            _busy = false;
            if (answer.Failed || answer.Data == null)
            {
                Say(PublishedWorldWords.Problem(answer.Error, answer.Message), DashTheme.Warning);
                return;
            }
            Take(answer.Data);
            PublishedWorlds.Follow(FollowsHere(answer.Data), answer.Data);
            PublishedWorldLookup.ForgetItem(_itemId ?? answer.Data.Version?.SourceItemId);
            Say(said(answer.Data), DashTheme.Positive);
            Changed?.Invoke();
        });
    }

    // the authority session running from this save, null if none
    private World? FollowsHere(PublishedWorldInfo info)
        => _world != null && !_world.IsDestroyed && _world.IsAuthority && (_world.SavedItemId == (_itemId ?? info.Version?.SourceItemId) || _world.PublishedWorldId == info.Id) ? _world : null;

    private void PrimaryPressed()
    {
        var draft = Draft();
        if (_info == null)
        {
            if (_itemId == null)
                return;
            if (InventorySync.Find(_itemId) is { } row && row.State != InventoryRowState.Synced)
            {
                Say(StillSaving, DashTheme.Warning);
                return;
            }
            var world = _world;
            string item = _itemId;
            string visibility = _draftVisibility;
            Run(_ => PublishedWorlds.PublishSaveAsync(world, item, draft with { Visibility = visibility }), done => F(Published, done.Version?.Number ?? 1));
            return;
        }
        string id = _info.Id;
        bool moved = _draftVisibility != _info.Visibility;
        string wanted = _draftVisibility;
        Run(async client =>
        {
            var edited = await client.EditPublishedWorld(id, draft);
            return edited.Success && moved ? await client.SetPublishedWorldVisibility(id, wanted) : edited;
        }, _ => Saved.Resolve());
    }

    private void UpdatePressed()
    {
        if (_info == null)
            return;
        string id = _info.Id;
        string? item = _itemId;
        Run(client => client.UpdatePublishedWorld(id, item), done => done.Unchanged
            ? F(Unchanged, done.Version?.Number ?? 1)
            : F(Updated, done.Version?.Number ?? 1));
    }

    private void UnlistPressed()
    {
        if (_info == null)
            return;
        string id = _info.Id;
        Run(client => client.UnlistPublishedWorld(id), _ => DidUnlist.Resolve());
    }

    private void DeletePressed()
    {
        if (_info == null)
            return;
        var id = _info.Id;
        var name = _info.Name;
        ModalHost.Confirm(Root, DeleteTitle, DeleteMessage.WithArgs(name), Delete, () => CommitDelete(id, name));
    }

    private void CommitDelete(string id, string name)
    {
        var client = Engine.Current?.CDNClient;
        if (_busy || client == null)
            return;
        _busy = true;
        Say(Working, DashTheme.TextDim);
        int ticket = _ticket;
        Screen.StartTask(async () =>
        {
            var gone = await client.DeletePublishedWorld(id);
            await WorldContext.ToWorld();
            if (ticket != _ticket)
                return;
            _busy = false;
            if (gone.Failed)
            {
                Say(PublishedWorldWords.Problem(gone.Error, gone.Message), DashTheme.Warning);
                return;
            }
            PublishedWorldLookup.RememberGone(id, "removed");
            PublishedWorldLookup.ForgetItem(_itemId ?? _info?.Version?.SourceItemId);
            if (_world != null && string.IsNullOrEmpty(_world.PublishedWorldId))
                PublishedWorlds.Unfollow(_world);
            Changed?.Invoke();
            Closed?.Invoke(F(Deleted, name));
        });
    }

    private static string F(LocaleText text, params object[] args) => text.WithArgs(args).Resolve();
}
