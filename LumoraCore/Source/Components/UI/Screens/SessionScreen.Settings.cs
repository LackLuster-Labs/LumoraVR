// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Components.Chat;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Networking.Session;
using Lumora.Core.WorldBrowsing;
using WorldTags = Lumora.Nexus.Cloud.WorldTags;

namespace Lumora.Core.Components.UI;

// two pages out of one list. who may change a row is decided where its made, the host gets the control and
// everyone else the value - xlinka
public sealed partial class SessionScreen
{
    private const string SavingPath = "saving";
    internal const float InsideIndent = 18f;

    private readonly ListingItemSource _settingsItems = new();
    private readonly SettingsRowFit _settingsFit = new();
    private ListingView? _settingsView;
    private DashScrollbar? _settingsBar;
    private WorldSettings? _settingsConfig;
    private bool _settingsHostedForGroup;
    private bool _settingsListed;
    private bool _settingsSignedIn;
    private bool _settingsAuthority;
    private bool _laterOpen;
    private ListingDropdown? _accessRow;
    private Func<LocaleText>? _accessHint;

    // groups this account may host for, read once each time the screen opens
    private readonly List<HostGroupOption> _hostGroups = new();
    private bool _hostGroupsFetching;
    private bool _hostGroupsLoaded;

    // what this screen asked the session's listing for, shown until the world's own update has taken it so a picked
    // one doesn't flick back for a frame
    private string? _askedDescription;
    private string? _askedLanguage;
    private string? _askedCategory;
    private List<string>? _askedMoods;

    private void BuildSettingsPage(Slot page)
    {
        _settingsFit.IndentOf = static item => item.Key is "session.mobile" or "session.kickidle" or "session.idlelimit" or "session.cleanup" or "session.cleanupevery" ? InsideIndent : 0f;
        var labels = new SettingsLabelTemplate(_fonts) { Fit = _settingsFit };
        var templates = new ListingTemplateMapper { DefaultHeight = SettingsMetrics.RowHeight };
        templates.Map<ListingHeader>(new SettingsSectionTemplate(_fonts));
        templates.Map<ListingToggle>(new SettingsToggleTemplate(_fonts) { Fit = _settingsFit });
        templates.Map<ListingSlider>(new SettingsSliderTemplate(_fonts) { Fit = _settingsFit });
        templates.Map<ListingAction>(new SettingsActionTemplate(_fonts) { Fit = _settingsFit });
        templates.Map<ListingLabel>(labels);
        templates.Fallback(labels);
        templates.MapKind(KindNote, new PermNoteTemplate(_fonts) { Fit = _settingsFit });
        templates.MapKind(KindProse, new SettingsProseTemplate(_fonts) { Fit = _settingsFit });
        templates.Map<ListingTextField>(new SettingsTextFieldTemplate(_fonts) { Fit = _settingsFit });
        templates.Map<ListingDropdown>(new SettingsDropdownTemplate(_fonts) { Fit = _settingsFit });
        templates.Map<SessionManyItem>(new SessionManyTemplate(_fonts) { Fit = _settingsFit });
        templates.Map<SettingsOpener>(new SettingsOpenerTemplate(_fonts, ToggleLater, icon => _dashboard?.IconProvider(icon)) { Fit = _settingsFit });
        _settingsView = AttachListing(page, templates, _settingsItems, out var bar);
        _settingsBar = bar;
    }

    private void ShowSettingsPath()
    {
        bool saving = _page == Page.Saving;
        if (_settingsView == null || saving == (_settingsView.Path.Count > 0))
            return;
        if (saving)
            _settingsView.SetPath(SavingPath);
        else
            _settingsView.SetPath();
    }

    private void FitRows()
    {
        if (_settingsView != null && _settingsPage != null && _settingsPage.ActiveSelf.Value
            && _settingsFit.Update(SettingsUI.Rect(_settingsView.Slot).ArrangedRect.width))
            _settingsView.Refresh();
        if (_usersView != null && _usersPage != null && _usersPage.ActiveSelf.Value
            && _usersFit.Update(SettingsUI.Rect(_usersView.Slot).ArrangedRect.width))
            _usersView.Refresh();
    }

    private void RefreshSettings()
    {
        FollowAccess();
        _settingsView?.RefreshValues();
    }

    // the hint under the access row changes with the level and can need more lines
    private void FollowAccess()
    {
        if (_accessRow == null || _accessHint == null)
            return;
        var hint = _accessHint();
        if (hint == _accessRow.DetailText)
            return;
        _accessRow.DetailText = hint;
        _settingsFit.MarkStale();
    }

    // item set changes shape when the config reaches a guest, authority changes, or group hosting changes
    private Lumora.Core.PublishedWorldCopies.State _settingsCopyState;

    private static bool HasListing(World world)
        => !Management.WorldManager.IsLocalHome(world) && world.Session?.Metadata != null;

    private bool SettingsShapeChanged()
    {
        var world = _world;
        if (world == null || world.IsDestroyed)
            return _settingsConfig != null;
        var config = world.Configuration;
        if (config == null)
            return _settingsConfig != null;
        return !ReferenceEquals(config, _settingsConfig)
            || world.IsAuthority != _settingsAuthority
            || HasListing(world) != _settingsListed
            || HostForGroups.SignedIn != _settingsSignedIn
            || (config.HostGroupId.Value.Length > 0) != _settingsHostedForGroup
            || Lumora.Core.PublishedWorldCopies.StateOf(world) != _settingsCopyState;
    }

    private void RebuildSettings()
    {
        if (_settingsView == null)
            return;
        _settingsItems.ClearAll();
        _settingsConfig = null;
        _accessRow = null;

        var world = _world;
        if (world == null || world.IsDestroyed)
            return;
        _settingsAuthority = world.IsAuthority;
        _settingsListed = HasListing(world);
        _settingsSignedIn = HostForGroups.SignedIn;
        if (!_settingsSignedIn)
        {
            _hostGroups.Clear();
            _hostGroupsLoaded = false;
        }

        var config = world.Configuration;
        if (config == null)
        {
            AddSettingsNote("syncing", SessionLocale.Syncing);
            AddSaving(new ListingCustom("syncing", KindNote, SessionLocale.Syncing));
            return;
        }
        _settingsConfig = config;
        _settingsHostedForGroup = config.HostGroupId.Value.Length > 0;

        bool host = world.IsAuthority;
        if (!host)
            AddSettingsNote("intro", SessionLocale.IntroGuest);

        _settingsItems.AddRoot(new ListingHeader("h.world", SessionLocale.SectionWorld));
        // home is looked up by name everywhere, so it keeps its name
        if (host && world.Name != "LocalHome")
        {
            _settingsItems.AddRoot(new ListingTextField("world.name", SessionLocale.Name)
            {
                DetailText = SessionLocale.NameHint,
                Read = () => WorldDisplayName(world),
                Write = value => RenameSession(world, config, value),
                Placeholder = SessionLocale.NamePlaceholder.Resolve(),
                MaxLength = DashTextField.WorldNameLength,
            });
        }
        else
        {
            _settingsItems.AddRoot(new ListingLabel("world.name", SessionLocale.Name, () => WorldDisplayName(world)));
        }
        // the local world and worlds without a session never get listed
        bool listed = _settingsListed;
        if (host && listed)
        {
            _settingsItems.AddRoot(new ListingTextField("world.description", SessionLocale.Description)
            {
                DetailText = SessionLocale.DescriptionHint,
                Read = () => Asked(ref _askedDescription, config.Description.Value ?? string.Empty),
                Write = value => AskListing(world, new SessionListing { Description = _askedDescription = value.Trim() }),
                Placeholder = SessionLocale.DescriptionPlaceholder.Resolve(),
                MaxLength = SessionListing.DescriptionLimit,
            });
        }
        else
        {
            _settingsItems.AddRoot(new ListingLabel("world.description", SessionLocale.Description,
                () => string.IsNullOrWhiteSpace(config.Description.Value)
                    ? SessionLocale.NoDescription.Resolve()
                    : config.Description.Value)
            {
                Kind = KindProse,
            });
        }
        if (!Management.WorldManager.IsLocalHome(world))
            AddWorldTags(world, config);
        AddSlider(world, "world.maxusers", SessionLocale.MaxUsers, default, 1f, 64f, 1f,
            () => config.MaxUsers.Value, v => config.MaxUsers.Value = (int)MathF.Round(v),
            v => ((int)MathF.Round(v)).ToString());
        AddToggle(world, "world.allowjoin", SessionLocale.AllowJoining, SessionLocale.AllowJoiningHint,
            () => config.AllowJoin.Value, v => config.AllowJoin.Value = v);

        _settingsItems.AddRoot(new ListingHeader("h.access", SessionLocale.SectionAccess));
        if (listed)
            AddHostFor(world, config);
        AddAccess(world, config);
        AddToggle(world, "access.hide", SessionLocale.HideFromLists, SessionLocale.HideFromListsHint,
            () => config.HideFromSessionLists.Value, v => config.HideFromSessionLists.Value = v);
        AddMature(world, config);

        if (listed)
        {
            _settingsItems.AddRoot(new ListingHeader("h.listing", SessionLocale.SectionListing));
            AddListing(world);
        }

        _settingsItems.AddRoot(new ListingHeader("h.session", SessionLocale.SectionSession));
        // tick rate is the SESSION's not the machines, a guest turning it down only starves its own loop
        // host only at the authority, read only everywhere else
        AddSlider(world, "session.tickrate", SessionLocale.TickRate, SessionLocale.TickRateHint,
            WorldSettings.MinTickRate, WorldSettings.MaxTickRate, 5f,
            () => config.NetworkTickRate.Value <= 0 ? WorldSettings.DefaultTickRate : config.NetworkTickRate.Value,
            v => config.NetworkTickRate.Value = System.Math.Clamp((int)MathF.Round(v),
                WorldSettings.MinTickRate, WorldSettings.MaxTickRate),
            v => SessionLocale.Hertz((int)MathF.Round(v)).Resolve());
        AddToggle(world, "session.strictwrites", SessionLocale.StrictWrites, SessionLocale.StrictWritesHint,
            () => config.StrictWorldWrites.Value, v => config.StrictWorldWrites.Value = v);
        AddToggle(world, "session.thirdperson", SessionCameraLocale.ThirdPerson, SessionCameraLocale.ThirdPersonHint,
            () => config.AllowThirdPersonCamera.Value, v => config.AllowThirdPersonCamera.Value = v);
        AddToggle(world, "session.freecamera", SessionCameraLocale.FreeCamera, SessionCameraLocale.FreeCameraHint,
            () => config.AllowFreeCamera.Value, v => config.AllowFreeCamera.Value = v);
        // these are saved with the world and do nothing yet, so theyre tucked away behind a row
        _settingsItems.AddRoot(Later());
        if (_laterOpen)
        {
            AddToggle(world, "session.mobile", SessionLocale.MobileFriendly, default,
                () => config.MobileFriendly.Value, v => config.MobileFriendly.Value = v);
            AddToggle(world, "session.kickidle", SessionLocale.KickIdle, default,
                () => config.AutoKickAFK.Value, v => config.AutoKickAFK.Value = v);
            AddSlider(world, "session.idlelimit", SessionLocale.IdleLimit, default, 1f, 120f, 1f,
                () => config.MaxAFKMinutes.Value, v => config.MaxAFKMinutes.Value = (int)MathF.Round(v),
                v => SessionLocale.Minutes((int)MathF.Round(v)).Resolve());
            AddToggle(world, "session.cleanup", SessionLocale.CleanupAssets, default,
                () => config.CleanupUnusedAssets.Value, v => config.CleanupUnusedAssets.Value = v);
            AddSlider(world, "session.cleanupevery", SessionLocale.CleanupEvery, default, 30f, 1800f, 30f,
                () => config.AssetCleanupInterval.Value, v => config.AssetCleanupInterval.Value = v, Duration);
        }

        BuildSaving(world, config, host);
        ShowSettingsPath();
    }

    private SettingsOpener Later() => new("session.later", SessionLocale.Later)
    {
        Inside = "session.later",
        DetailText = SessionLocale.NotActive,
        Open = _laterOpen,
    };

    private void ToggleLater(SettingsOpener opener)
    {
        _laterOpen = !_laterOpen;
        RebuildSettings();
        _settingsView?.Refresh();
        MarkDirty();
    }

    private void BuildSaving(World world, WorldSettings config, bool host)
    {
        // only the host saves over, the host and co-hosts can take a copy of the scene as it replicated
        // not-allowed shows before any press, from the lookup. SettingsShapeChanged rebuilds this when it changes
        _settingsCopyState = Lumora.Core.PublishedWorldCopies.StateOf(world);
        bool mayCopy = _settingsCopyState == Lumora.Core.PublishedWorldCopies.State.Allowed;
        var blocked = _settingsCopyState == Lumora.Core.PublishedWorldCopies.State.Refused
            ? Lumora.Core.PublishedWorldCopies.RefusedShort : Lumora.Core.PublishedWorldCopies.CheckingShort;
        if (host)
        {
            ListingAction? save = null;
            save = new ListingAction("save.changes", SessionLocale.SaveChanges)
            {
                DetailText = Management.WorldManager.IsLocalHome(world) ? SessionLocale.SaveHomeHint : SessionLocale.SaveChangesHint,
                ButtonLabel = mayCopy ? SessionLocale.SaveChangesButton : blocked,
                Interactable = mayCopy,
                Invoke = () => SaveFocusedWorld(world, save!),
            };
            AddSaving(save);
        }
        else
        {
            AddSaving(new ListingLabel("save.changes", SessionLocale.SaveChanges,
                () => SessionLocale.HostOnly.Resolve()));
        }
        // only the host and co-hosts may copy the whole world, every role below sees why - xlinka
        if (Lumora.Core.WorldSaveRights.MayCopy(world))
        {
            ListingAction? copy = null;
            copy = new ListingAction("save.copy", SessionLocale.SaveCopy)
            {
                DetailText = SessionLocale.SaveCopyHint,
                ButtonLabel = mayCopy ? SessionLocale.SaveCopyButton : blocked,
                Interactable = mayCopy,
                Invoke = () => SaveWorldCopy(world, copy!),
            };
            AddSaving(copy);
        }
        else
        {
            AddSaving(new ListingLabel("save.copy", SessionLocale.SaveCopy,
                () => SessionLocale.CoHostOnly.Resolve()));
        }
        if (_settingsCopyState == Lumora.Core.PublishedWorldCopies.State.Refused)
            AddSaving(new ListingCustom("save.nocopy", KindNote, Lumora.Core.PublishedWorldCopies.Refused));
        if (host && !Management.WorldManager.IsLocalHome(world)
            && (string.IsNullOrEmpty(world.PublishedWorldId) || Lumora.Core.PublishedWorldLookup.Read(world.PublishedWorldId!)?.World?.CanEdit == true))
        {
            ListingAction? publish = null;
            publish = new ListingAction("save.publish", SessionLocale.Publish)
            {
                DetailText = SessionLocale.PublishHint,
                ButtonLabel = SessionLocale.PublishButton,
                Invoke = () => PublishWorld(world),
            };
            AddSaving(publish);
        }
        if (Lumora.Core.ServerWorldUrl.For(world) is { } url)
        {
            ListingAction? copyUrl = null;
            copyUrl = new ListingAction("save.worldurl", SessionLocale.WorldUrl)
            {
                DetailText = SessionLocale.WorldUrlHint(url),
                ButtonLabel = Lumora.Core.ServerWorldUrl.Label,
                Invoke = () => ShowActionResult(copyUrl!, Lumora.Core.ServerWorldUrl.Label,
                    Lumora.Core.ServerWorldUrl.Copy(url) ? Lumora.Core.ServerWorldUrl.CopiedShort : Lumora.Core.ServerWorldUrl.FailedShort),
            };
            AddSaving(copyUrl);
        }
        AddSaving(Slider(world, "save.autosave", SessionLocale.Autosave, SessionLocale.NotActive, 0f, 600f, 30f,
            () => config.AutoSaveInterval.Value, v => config.AutoSaveInterval.Value = v,
            v => v <= 0f ? SessionLocale.Off.Resolve() : Duration(v)));
    }

    private void AddSaving(ListingItem item) => _settingsItems.Add(SavingPath, item);

    private void AddSettingsNote(string key, LocaleText text)
        => _settingsItems.AddRoot(new ListingCustom(key, KindNote, text));

    private void AddWorldTags(World world, WorldSettings config)
    {
        string ReadTags() => string.Join(", ", WorldTags.Clean(config.Tags));
        if (!world.IsAuthority)
        {
            _settingsItems.AddRoot(new ListingLabel("world.tags", SessionLocale.Tags,
                () => ReadTags() is { Length: > 0 } tags ? tags : SessionLocale.NoDescription.Resolve()));
            return;
        }

        ListingTextField field = null!;
        field = new ListingTextField("world.tags", SessionLocale.Tags)
        {
            DetailText = SessionLocale.TagsHint,
            Read = ReadTags,
            Write = SaveTags,
            MaxLength = WorldTags.MaxTags * (WorldTags.MaxLength + 2),
        };
        _settingsItems.AddRoot(field);

        void SaveTags(string text)
        {
            var tags = new List<string>();
            foreach (string raw in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (WorldTags.Normalize(raw) is not { } tag || (tags.Count == WorldTags.MaxTags && !tags.Contains(tag)))
                {
                    field.DetailText = SessionLocale.TagsInvalid;
                    _settingsView?.RefreshValues();
                    return;
                }
                if (!tags.Contains(tag))
                    tags.Add(tag);
            }
            field.DetailText = SessionLocale.TagsHint;
            if (string.Join(", ", tags) == ReadTags())
                return;
            world.RunSynchronously(() => EditConfig(world, () =>
            {
                if (world.Configuration != config || config.IsDestroyed)
                    return;
                config.Tags.Clear();
                config.Tags.AddRange(tags);
            }));
        }
    }

    private void AddAccess(World world, WorldSettings config)
    {
        bool forGroup = config.HostGroupId.Value.Length > 0;
        var levels = new List<World.WorldAccessLevel>(AccessLabels.Offered(forGroup));
        if (!levels.Contains(config.AccessLevel.Value))
            levels.Add(config.AccessLevel.Value);

        if (Management.WorldManager.IsLocalHome(world))
        {
            _settingsItems.AddRoot(new ListingLabel("access.level", SessionLocale.WhoCanJoin,
                () => AccessLabels.Private.Resolve())
            { DetailText = SessionLocale.LocalStaysPrivate });
            return;
        }

        if (!world.IsAuthority)
        {
            _settingsItems.AddRoot(new ListingLabel("access.level", SessionLocale.WhoCanJoin,
                () => AccessLabels.Label(config.AccessLevel.Value).Resolve()));
            return;
        }

        var options = new List<string>(levels.Count);
        for (int i = 0; i < levels.Count; i++)
            options.Add(AccessLabels.Label(levels[i]).Resolve());

        _accessHint = () => AccessLabels.Hint(config.AccessLevel.Value, config.HostGroupId.Value.Length > 0);
        _accessRow = new ListingDropdown("access.level", SessionLocale.WhoCanJoin)
        {
            DetailText = _accessHint(),
            Options = options,
            Read = () => levels.IndexOf(config.AccessLevel.Value),
            // changing access re-advertises the session and starts/stops the LAN beacon live
            // WorldSettings.AccessLevel handler
            Write = index =>
            {
                if (index >= 0 && index < levels.Count)
                    EditConfig(world, () => config.AccessLevel.Value = levels[index]);
                FollowAccess();
            },
        };
        _settingsItems.AddRoot(_accessRow);
    }

    // host only, from the groups this account may host for. a guest just sees the group when there is one
    private void AddHostFor(World world, WorldSettings config)
    {
        string current = config.HostGroupId.Value ?? string.Empty;
        if (!world.IsAuthority)
        {
            // the group's tag rides on the host's listing, a guest's own session never has it
            if (current.Length > 0)
                _settingsItems.AddRoot(new ListingLabel("access.hostfor.current", HostForGroups.Label,
                    () => GuestListing(world) is { GroupTag.Length: > 0 } listed ? listed.GroupTag : GroupSessionTags.WorldShortTag(world)));
            return;
        }
        EnsureHostGroups();
        var groups = new List<HostGroupOption>(_hostGroups);
        // a group this account can't host for any more still shows, picked, so the row never reads as Nobody
        if (current.Length > 0 && groups.FindIndex(g => g.Id == current) < 0)
        {
            string tag = GroupSessionTags.WorldShortTag(world);
            groups.Add(new HostGroupOption(current, tag, tag, config.AccessLevel.Value == World.WorldAccessLevel.GroupMembers));
        }
        if (groups.Count == 0)
        {
            if (!_settingsSignedIn || _hostGroupsFetching)
                _settingsItems.AddRoot(new ListingLabel("access.hostfor.pending", HostForGroups.Label,
                    () => (_settingsSignedIn ? SessionLocale.LoadingGroups : SessionLocale.SignInFirst).Resolve()));
            else
                _settingsItems.AddRoot(new ListingAction("access.hostfor.retry", HostForGroups.Label)
                {
                    DetailText = SessionLocale.NoGroups,
                    ButtonLabel = SessionLocale.RefreshGroups,
                    Invoke = () =>
                    {
                        _hostGroupsLoaded = false;
                        RebuildSettings();
                    },
                });
            return;
        }
        var options = new List<string>(groups.Count + 1) { HostForGroups.Nobody.Resolve() };
        var details = new List<string>(groups.Count + 1) { string.Empty };
        foreach (var group in groups)
        {
            options.Add(group.Name.Length > 0 ? group.Name : group.Label);
            details.Add(group.Tag);
        }
        _settingsItems.AddRoot(new ListingDropdown("access.hostfor", HostForGroups.Label)
        {
            DetailText = SessionLocale.HostForHint,
            Options = options,
            OptionDetails = details,
            Read = () =>
            {
                string id = config.HostGroupId.Value ?? string.Empty;
                if (id.Length == 0)
                    return 0;
                int at = groups.FindIndex(g => g.Id == id);
                return at < 0 ? -1 : at + 1;
            },
            Write = index =>
            {
                if (index == 0)
                    SwitchGroup(world, null);
                else if (index > 0 && index <= groups.Count)
                    SwitchGroup(world, groups[index - 1]);
            },
        });
    }

    // each group starts on its own tier like a fresh start for it. Nobody goes back to Private, never the account's
    // default, so taking a running session off a group never opens it wider than you asked -xlinka
    private void SwitchGroup(World world, HostGroupOption? group)
    {
        var hosting = group is { } picked ? new GroupHosting(picked.Id, picked.Tag, picked.MembersOnly) : null;
        world.RunSynchronously(() => GroupHostingSwitch.Apply(world, hosting, World.WorldAccessLevel.Private));
        _accum = RefreshInterval;
        MarkDirty();
    }

    private void EnsureHostGroups()
    {
        if (_hostGroupsFetching || _hostGroupsLoaded || !HostForGroups.SignedIn)
            return;
        _hostGroupsFetching = true;
        StartTask(async () =>
        {
            var options = await HostForGroups.FetchAsync();
            await WorldContext.ToWorld();
            _hostGroupsFetching = false;
            if (IsDestroyed)
                return;
            _hostGroupsLoaded = HostForGroups.SignedIn;
            _hostGroups.Clear();
            if (_hostGroupsLoaded)
                _hostGroups.AddRange(options);
            RebuildSettings();
            MarkDirty();
        });
    }

    // the host's live listing is the truth, a guest reads what the directory lists. the session's own tags stay with
    // the host - xlinka
    private void AddListing(World world)
    {
        if (!world.IsAuthority)
        {
            _settingsItems.AddRoot(new ListingLabel("listing.language", SessionLocale.Language,
                () => GuestListing(world) is { Language.Length: > 0 } listed ? WorldBrowsingWords.Language(listed.Language) : SessionLocale.NotSet.Resolve()));
            _settingsItems.AddRoot(new ListingLabel("listing.category", SessionLocale.Category,
                () => GuestListing(world) is { Category.Length: > 0 } listed ? WorldBrowsingWords.Category(listed.Category) : SessionLocale.NotSet.Resolve()));
            _settingsItems.AddRoot(new ListingLabel("listing.moods", SessionLocale.Moods,
                () => GuestListing(world) is { Moods.Count: > 0 } listed ? MoodWords(listed.Moods) : SessionLocale.NotSet.Resolve()));
            return;
        }

        var languages = new List<string> { string.Empty };
        languages.AddRange(SessionLanguages.All);
        var languageNames = new List<string>(languages.Count);
        foreach (var code in languages)
            languageNames.Add(code.Length == 0 ? SessionLocale.NotSet.Resolve() : WorldBrowsingWords.Language(code));
        _settingsItems.AddRoot(new ListingDropdown("listing.language", SessionLocale.Language)
        {
            DetailText = SessionLocale.LanguageHint,
            Options = languageNames,
            Read = () => languages.IndexOf(Asked(ref _askedLanguage, WorldDirectory.ReadListing(world).Language ?? string.Empty)),
            Write = index =>
            {
                if (index >= 0 && index < languages.Count)
                    AskListing(world, new SessionListing { Language = _askedLanguage = languages[index] });
            },
        });

        var categories = new List<string> { string.Empty };
        categories.AddRange(SessionCategories.All);
        var categoryNames = new List<string>(categories.Count);
        foreach (var id in categories)
            categoryNames.Add(id.Length == 0 ? SessionLocale.NotSet.Resolve() : WorldBrowsingWords.Category(id));
        _settingsItems.AddRoot(new ListingDropdown("listing.category", SessionLocale.Category)
        {
            DetailText = SessionLocale.CategoryHint,
            Options = categoryNames,
            Read = () => categories.IndexOf(Asked(ref _askedCategory, WorldDirectory.ReadListing(world).Category ?? string.Empty)),
            Write = index =>
            {
                if (index >= 0 && index < categories.Count)
                    AskListing(world, new SessionListing { Category = _askedCategory = categories[index] });
            },
        });

        var moodNames = new List<string>(SessionMoods.All.Count);
        foreach (var id in SessionMoods.All)
            moodNames.Add(WorldBrowsingWords.Mood(id));
        _settingsItems.AddRoot(new SessionManyItem("listing.moods", SessionLocale.Moods)
        {
            DetailText = SessionLocale.MoodsHint,
            Options = moodNames,
            IsPicked = index => CurrentMoods(world).Contains(SessionMoods.All[index]),
            Toggle = index =>
            {
                var moods = new List<string>(CurrentMoods(world));
                string id = SessionMoods.All[index];
                if (!moods.Remove(id))
                {
                    if (moods.Count >= SessionMoods.Max)
                        moods.RemoveAt(0);
                    moods.Add(id);
                }
                _askedMoods = moods;
                AskListing(world, new SessionListing { Moods = moods });
            },
        });
    }

    private List<string> CurrentMoods(World world)
    {
        var live = WorldDirectory.ReadListing(world).Moods ?? Array.Empty<string>();
        if (_askedMoods != null && SameMoods(_askedMoods, live))
            _askedMoods = null;
        return _askedMoods ?? new List<string>(live);
    }

    private static bool SameMoods(IReadOnlyList<string> a, IReadOnlyList<string> b)
    {
        if (a.Count != b.Count)
            return false;
        for (int i = 0; i < a.Count; i++)
        {
            if (!string.Equals(a[i], b[i], StringComparison.Ordinal))
                return false;
        }
        return true;
    }

    // keeps showing the asked value until the live one matches
    private static string Asked(ref string? asked, string live)
    {
        if (asked != null && string.Equals(asked, live, StringComparison.Ordinal))
            asked = null;
        return asked ?? live;
    }

    private void AskListing(World world, SessionListing listing)
    {
        if (world == null || world.IsDestroyed || !world.IsAuthority)
            return;
        WorldDirectory.SetListing(world, listing);
        _settingsView?.RefreshValues();
        MarkDirty();
    }

    private static LiveSession? GuestListing(World world)
    {
        string id = world.SessionID.Value ?? string.Empty;
        if (id.Length == 0)
            return null;
        foreach (var session in WorldDirectory.Sessions(new SessionFilter { IncludeOpenHere = true }))
        {
            if (string.Equals(session.SessionId, id, StringComparison.Ordinal))
                return session;
        }
        return null;
    }

    private static string MoodWords(IReadOnlyList<string> moods)
    {
        var words = new List<string>(moods.Count);
        foreach (var id in moods)
            words.Add(WorldBrowsingWords.Mood(id));
        return string.Join(", ", words);
    }

    // local home stays private, nothing to mark. a published world's 18+ comes from its record
    private void AddMature(World world, WorldSettings config)
    {
        if (Management.WorldManager.IsLocalHome(world))
            return;
        if (world.IsAuthority && world.PublishedWorldMature)
        {
            _settingsItems.AddRoot(new ListingToggle("access.mature", SessionLocale.Mature)
            {
                DetailText = SessionLocale.MatureForced,
                Interactable = false,
                Read = () => true,
                Write = _ => { },
            });
            return;
        }
        AddToggle(world, "access.mature", SessionLocale.Mature, SessionLocale.MatureHint,
            () => config.Mature.Value || (!world.IsAuthority && PublishedMature(config)),
            v => config.Mature.Value = v);
    }

    // a guest has no record of its own to read, only the world the session shows
    private static bool PublishedMature(WorldSettings config)
    {
        string id = config.PublishedFrom.Value ?? string.Empty;
        return id.Length > 0 && Lumora.Core.PublishedWorldLookup.Read(id)?.World?.Mature == true;
    }

    private void AddToggle(World world, string key, LocaleText label, LocaleText hint, Func<bool> read, Action<bool> write)
    {
        if (world.IsAuthority)
        {
            _settingsItems.AddRoot(new ListingToggle(key, label)
            {
                DetailText = hint,
                Read = read,
                Write = value => EditConfig(world, () => write(value)),
            });
            return;
        }
        _settingsItems.AddRoot(new ListingLabel(key, label,
            () => (read() ? SessionLocale.On : SessionLocale.Off).Resolve()));
    }

    private void AddSlider(World world, string key, LocaleText label, LocaleText hint, float min, float max, float step,
        Func<float> read, Action<float> write, Func<float, string> format)
        => _settingsItems.AddRoot(Slider(world, key, label, hint, min, max, step, read, write, format));

    private ListingItem Slider(World world, string key, LocaleText label, LocaleText hint, float min, float max, float step,
        Func<float> read, Action<float> write, Func<float, string> format)
    {
        if (world.IsAuthority)
        {
            return new ListingSlider(key, label)
            {
                DetailText = hint,
                Min = min,
                Max = max,
                Step = step,
                Read = read,
                Write = value => EditConfig(world, () => write(value)),
                Format = format,
            };
        }
        return new ListingLabel(key, label, () => format(read()));
    }

    private static string Duration(float seconds)
    {
        int total = (int)MathF.Round(seconds);
        if (total < 60)
            return SessionLocale.Seconds(total).Resolve();
        if (total % 60 == 0)
            return SessionLocale.Minutes(total / 60).Resolve();
        return $"{SessionLocale.Minutes(total / 60).Resolve()} {SessionLocale.Seconds(total % 60).Resolve()}";
    }

    // THE SANCTIONED WRITER
    // every WorldSettings member is config locked, a write outside the worlds edit scope gets refused -xlinka
    private static void EditConfig(World world, Action apply)
    {
        if (world == null || world.IsDestroyed || !world.IsAuthority)
            return;
        // the session's own thread may be halfway through a batch, a write without waiting for it is refused
        var hooks = world.HookManager;
        hooks?.DataModelLock(System.Threading.Thread.CurrentThread);
        try
        {
            using var configEdit = world.EnterConfigEdit();
            apply();
        }
        finally
        {
            hooks?.DataModelUnlock();
        }
    }

    private static void RenameSession(World world, WorldSettings config, string typed)
    {
        string name = typed.Trim();
        if (name.Length > 0)
            EditConfig(world, () => config.SessionName.Value = name);
    }

    // local home writes over its own file, the only save that stays on this machine. any other world goes to the
    // cloud inventory under its own name -xlinka
    private void SaveFocusedWorld(World world, ListingAction action)
    {
        if (world.Name == "LocalHome")
        {
            ShowActionResult(action, SessionLocale.SaveChangesButton,
                world.SaveToFile(Lumora.Core.Engine.LocalHomeSavePath) ? SessionLocale.Saved : SessionLocale.SaveFailed);
            return;
        }
        UploadWorld(world, world.OwnWorldName ?? WorldDisplayName(world), action, SessionLocale.SaveChangesButton, over: true);
    }

    private void SaveWorldCopy(World world, ListingAction action)
    {
        var stem = world.OwnWorldName ?? WorldDisplayName(world);
        UploadWorld(world, $"{stem} {DateTime.Now:yyyy-MM-dd HH.mm}", action, SessionLocale.SaveCopyButton);
    }

    private void PublishWorld(World world)
    {
        var dash = _dashboard;
        if (dash == null)
            return;
        foreach (var screen in dash.Screens)
        {
            if (screen is not WorldsScreen worlds)
                continue;
            dash.SwitchTo(worlds);
            worlds.OpenPublishForWorld(world);
            return;
        }
    }

    // overwrite only the signed-in owners source item
    // first saves and copies use the open inventory folder - xlinka
    private void UploadWorld(World world, string name, ListingAction action, LocaleText idle, bool over = false)
    {
        if (!Lumora.Core.Inventory.IsSignedIn)
        {
            ShowActionResult(action, idle, SessionLocale.SignInFirst);
            return;
        }
        SetActionLabel(action, SessionLocale.Uploading);
        var account = Lumora.Core.InventorySync.Account;
        string? itemId = null;
        string? notice = null;
        Lumora.Core.InventoryPlace place;
        if (over && world.SavedItemId != null && world.SavedItemAccount == account)
        {
            itemId = world.SavedItemId;
            name = world.SavedItemName ?? name;
            place = new Lumora.Core.InventoryPlace(world.SavedItemOwner, world.SavedItemFolder ?? Lumora.Core.Inventory.Root, string.Empty);
        }
        else
            place = Lumora.Core.Inventory.SavePlace(out notice);
        var task = Lumora.Core.Inventory.SaveWorldAsync(world, name, place, itemId);
        _ = task.ContinueWith(t =>
        {
            bool ok = t.Status == System.Threading.Tasks.TaskStatus.RanToCompletion && t.Result.Ok;
            var message = t.Status == System.Threading.Tasks.TaskStatus.RanToCompletion
                ? t.Result.Message
                : t.Exception?.GetBaseException().Message ?? "upload failed";
            Logging.Logger.Log($"Save world '{name}': {(notice != null ? notice + " " : string.Empty)}{message}");
            if (ok && over && itemId == null && t.Result.ItemId != null)
            {
                world.SavedItemId = t.Result.ItemId;
                world.SavedItemAccount = account;
                world.SavedItemName = name;
                world.SavedItemFolder = place.FolderId;
                world.SavedItemOwner = place.OwnerId;
            }
            bool email = t.Status == System.Threading.Tasks.TaskStatus.RanToCompletion && t.Result.Code == Lumora.Core.AccountEmail.NotVerifiedCode;
            bool refused = t.Status == System.Threading.Tasks.TaskStatus.RanToCompletion && t.Result.Code == Lumora.Core.PublishedWorldCopies.RefusedCode;
            var shown = refused ? Lumora.Core.PublishedWorldCopies.RefusedShort : email ? Lumora.Core.AccountEmailLocale.VerifyFirst : !ok ? SessionLocale.SaveFailed : notice != null ? "Session.Save.ToInventory".AsLocale("Saved to Inventory") : SessionLocale.Saved;
            World?.RunSynchronously(() => ShowActionResult(action, idle, shown));
        });
    }

    private void ShowActionResult(ListingAction action, LocaleText idle, LocaleText result)
    {
        if (IsDestroyed)
            return;
        SetActionLabel(action, result);
        World?.RunInSeconds(FeedbackSeconds, () =>
        {
            if (!IsDestroyed)
                SetActionLabel(action, idle);
        });
    }

    private void SetActionLabel(ListingAction action, LocaleText label)
    {
        action.ButtonLabel = label;
        _settingsView?.RefreshValues();
        MarkDirty();
    }
}
