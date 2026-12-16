// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Layout;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Networking.Session;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Components.UI;

public static class PermissionLocale
{
    public static readonly LocaleText NoWorld = "Session.Perm.NoWorld".AsLocale("No world open.");
    public static readonly LocaleText Syncing =
        "Session.Perm.Syncing".AsLocale("Still receiving the host's settings.");
    public static readonly LocaleText IntroGuest =
        "Session.Perm.Intro.Guest".AsLocale("Only the host changes these. You are seeing the host's settings.");
    public static readonly LocaleText IntroModerator = "Session.Perm.Intro.Moderator".AsLocale(
        "Only the host changes the settings. Your role lets you act on people at your role or below it.");

    public static readonly LocaleText Roles = "Session.Perm.RoleList".AsLocale("Roles");
    public static readonly LocaleText RolesNote = "Session.Perm.RoleList.Note".AsLocale(
        "Highest first. Anyone allowed to moderate can act on their own role and the ones below it, never above.");
    public static readonly LocaleText AddRole = "Session.Perm.RoleList.Add".AsLocale("Add a role");
    public static readonly LocaleText AddRoleHint = "Session.Perm.RoleList.AddHint".AsLocale("Name it, then pick what it acts like");
    public static readonly LocaleText RoleName = "Session.Perm.RoleList.Name".AsLocale("Name");
    public static readonly LocaleText ActsLike = "Session.Perm.RoleList.ActsLike".AsLocale("Acts like");
    public static readonly LocaleText ActsLikeHint = "Session.Perm.RoleList.ActsLikeHint".AsLocale(
        "What it may do to other people's things, who it counts as on arrival and which world modes offer it");
    public static LocaleText ActsLikeNow(string role) => "Session.Perm.RoleList.ActsLikeNow".AsLocale("acts like {0}", role);
    public static LocaleText ClassNow(string role) => "Session.Perm.Class.Now".AsLocale("{0} in this kind of world", role);
    public static readonly LocaleText ThingCaps = "Session.Perm.Caps.Things".AsLocale("Things and tools");
    public static readonly LocaleText MoveUp = "Session.Perm.RoleList.Up".AsLocale("Move up");
    public static readonly LocaleText MoveDown = "Session.Perm.RoleList.Down".AsLocale("Move down");
    public static readonly LocaleText Up = "Session.Perm.RoleList.UpButton".AsLocale("Up");
    public static readonly LocaleText Down = "Session.Perm.RoleList.DownButton".AsLocale("Down");
    public static readonly LocaleText RemoveRole = "Session.Perm.RoleList.Remove".AsLocale("Remove this role");
    public static readonly LocaleText Remove = "Session.Perm.RoleList.RemoveButton".AsLocale("Remove");
    public static readonly LocaleText RemoveRoleHint = "Session.Perm.RoleList.RemoveHint".AsLocale(
        "People holding it go back to the role they arrive with");

    public static readonly LocaleText PeopleCaps = "Session.Perm.Caps.People".AsLocale("Moderation and voice");
    public static readonly LocaleText MovingCaps = "Session.Perm.Caps.Moving".AsLocale("Getting around");
    public static readonly LocaleText CameraCaps = "Session.Perm.Caps.Camera".AsLocale("Camera");

    public static readonly LocaleText FeatureKick = "Session.Perm.Feature.Kick".AsLocale("Kick people");
    public static readonly LocaleText FeatureBan = "Session.Perm.Feature.Ban".AsLocale("Ban people");
    public static readonly LocaleText FeatureSilence = "Session.Perm.Feature.Silence".AsLocale("Silence and mute");
    public static readonly LocaleText FeatureRespawn = "Session.Perm.Feature.Respawn".AsLocale("Respawn people");
    public static readonly LocaleText FeatureAssignRoles = "Session.Perm.Feature.AssignRoles".AsLocale("Give roles");
    public static readonly LocaleText FeatureSeeRoles = "Session.Perm.Feature.SeeRoles".AsLocale("See roles");
    public static readonly LocaleText FeatureJump = "Session.Perm.Feature.JumpToUser".AsLocale("Jump to people");
    public static readonly LocaleText FeatureSwapAvatar = "Session.Perm.Feature.SwapAvatar".AsLocale("Wear own avatars");
    public static readonly LocaleText FeatureGrab = "Session.Perm.Feature.Grab".AsLocale("Pick things up");
    public static readonly LocaleText FeatureWalk = "Session.Perm.Feature.Walk".AsLocale("Walk");
    public static readonly LocaleText FeatureFly = "Session.Perm.Feature.Fly".AsLocale("Fly");
    public static readonly LocaleText FeatureTeleport = "Session.Perm.Feature.Teleport".AsLocale("Teleport");
    public static readonly LocaleText FeatureNoclip = "Session.Perm.Feature.Noclip".AsLocale("Noclip");
    public static readonly LocaleText FeatureGrabWorld = "Session.Perm.Feature.GrabWorld".AsLocale("Pull the world");
    public static readonly LocaleText FeatureFirstPerson = "Session.Perm.Feature.CameraFirstPerson".AsLocale("First person");
    public static readonly LocaleText FeatureThirdPerson = "Session.Perm.Feature.CameraThirdPerson".AsLocale("Third person");
    public static readonly LocaleText FeatureGroup = "Session.Perm.Feature.CameraGroup".AsLocale("Group shot");
    public static readonly LocaleText FeatureStationary = "Session.Perm.Feature.CameraStationary".AsLocale("Fixed spot");
    public static readonly LocaleText FeatureManual = "Session.Perm.Feature.CameraManual".AsLocale("Handheld");
    public static readonly LocaleText FeatureFrameOthers = "Session.Perm.Feature.FrameOthers".AsLocale("Film other people");
    public static readonly LocaleText FeatureShareScreen = "Session.Perm.Feature.ShareScreen".AsLocale("Share screen");

    public static readonly LocaleText Voice = "Session.Perm.Voice".AsLocale("Loudest voice");
    public static readonly LocaleText VoiceAny = "Session.Perm.Voice.Any".AsLocale("any");
    public static readonly LocaleText VoiceMute = "Session.Perm.Voice.Mute".AsLocale("Muted");
    public static readonly LocaleText VoiceWhisper = "Session.Perm.Voice.Whisper".AsLocale("Whisper");
    public static readonly LocaleText VoiceNormal = "Session.Perm.Voice.Normal".AsLocale("Normal");
    public static readonly LocaleText VoiceShout = "Session.Perm.Voice.Shout".AsLocale("Shout");
    public static readonly LocaleText VoiceBroadcast = "Session.Perm.Voice.Broadcast".AsLocale("Broadcast");

    public static readonly LocaleText Tools = "Session.Perm.Tools".AsLocale("Which tools");
    public static readonly LocaleText ToolsAny = "Session.Perm.Tools.Any".AsLocale("all");
    public static readonly LocaleText ToolsReset = "Session.Perm.Tools.Reset".AsLocale("Allow every tool");
    public static readonly LocaleText ToolsResetButton = "Session.Perm.Tools.ResetButton".AsLocale("All");

    public static LocaleText ToolsSome(int count) => "Session.Perm.Tools.Some".AsLocale("{0} tools", count);
    public static LocaleText VoiceFor(string roleName) => "Session.Perm.Voice.For".AsLocale("Loudest voice for {0}", roleName);
    public static LocaleText ToolsFor(string roleName) => "Session.Perm.Tools.For".AsLocale("Tools for {0}", roleName);

    public static readonly LocaleText People = "Session.Perm.People".AsLocale("People here");
    public static readonly LocaleText PeopleEmpty = "Session.Perm.People.Empty".AsLocale("Just you so far.");
    public static readonly LocaleText You = "Session.Perm.You".AsLocale("You");
    public static readonly LocaleText RoleHost = "Session.Perm.RoleHost".AsLocale("Host");

    public static readonly LocaleText Kick = "Session.Perm.Kick".AsLocale("Kick");
    public static readonly LocaleText TempBan = "Session.Perm.TempBan".AsLocale("Temp ban");
    public static readonly LocaleText KickTitle = "Session.Perm.Kick.Title".AsLocale("Kick this user?");
    public static readonly LocaleText KickConfirm = "Session.Perm.Kick.Confirm".AsLocale("Kick");
    public static readonly LocaleText TempBanTitle =
        "Session.Perm.TempBan.Title".AsLocale("Temporarily ban this user?");
    public static readonly LocaleText TempBanConfirm = "Session.Perm.TempBan.Confirm".AsLocale("Temp ban");

    public static readonly LocaleText RoleClasses = "Session.Perm.Roles".AsLocale("Who gets which role");
    public static readonly LocaleText RoleClassesNote = "Session.Perm.Roles.Note".AsLocale(
        "Friends count as signed in until friends lists exist. Group members only apply in a world hosted for a group.");
    public static readonly LocaleText ClassAnonymous = "Session.Perm.Roles.Anonymous".AsLocale("Not signed in");
    public static readonly LocaleText ClassVisitor = "Session.Perm.Roles.Visitor".AsLocale("Signed in");
    public static readonly LocaleText ClassContact = "Session.Perm.Roles.Contact".AsLocale("Friends");
    public static readonly LocaleText ClassGroup = "Session.Perm.Roles.Group".AsLocale("Group members");
    public static readonly LocaleText GroupMark = "Session.Perm.GroupMark".AsLocale("group");
    public static readonly LocaleText ModeDefault = "Session.Perm.Policy.ModeDefault".AsLocale("By world mode");

    public static readonly LocaleText Caps = "Session.Perm.Caps".AsLocale("What each role can do");
    public static readonly LocaleText CapSpawn = "Session.Perm.Cap.Spawn".AsLocale("Spawn items");
    public static readonly LocaleText CapSaveCopy = "Session.Perm.Cap.SaveCopy".AsLocale("Save a copy");
    public static readonly LocaleText CapExport = "Session.Perm.Cap.Export".AsLocale("Export");
    public static readonly LocaleText CapToolUse = "Session.Perm.Cap.ToolUse".AsLocale("Use tools");
    public static readonly LocaleText CapTouch = "Session.Perm.Cap.Touch".AsLocale("Touch things");
    public static readonly LocaleText CapScript = "Session.Perm.Cap.Script".AsLocale("Run their scripts");

    public static readonly LocaleText CapsLegend = "Session.Perm.Caps.Legend".AsLocale(
        "Green is allowed, red is not. A faded switch follows the world mode; flip it to set your own answer.");
    public static readonly LocaleText CapsReset =
        "Session.Perm.Caps.Reset".AsLocale("Reset to mode defaults");
    public static readonly LocaleText RoleGuide =
        "Session.Perm.Caps.RoleGuide".AsLocale("Co-host does anything · Creator builds and changes the world · Moderator manages people · Member brings and uses their own things · Viewer only looks");
    public static readonly LocaleText ToggleAllow = "Session.Perm.Toggle.Allow".AsLocale("Yes");
    public static readonly LocaleText ToggleDeny = "Session.Perm.Toggle.Deny".AsLocale("No");

    public static readonly LocaleText ForcedOffByMode = "Session.Perm.Cap.ForcedOff".AsLocale("by mode");

    public static readonly LocaleText MinScale = "Session.Perm.Scale.Min".AsLocale("Min scale");
    public static readonly LocaleText MaxScale = "Session.Perm.Scale.Max".AsLocale("Max scale");
    public static readonly LocaleText ScaleAny = "Session.Perm.Scale.Any".AsLocale("any");
    public static readonly LocaleText ScaleHint =
        "Session.Perm.Scale.Hint".AsLocale("Press the same cell again to close this.");

    public static LocaleText RoleClassesNoteGroup(string tag)
        => "Session.Perm.Roles.NoteGroup".AsLocale("Members of {0} on arrival", tag);

    public static LocaleText IntroHost(string worldName)
        => "Session.Perm.Intro.Host".AsLocale("Who can do what in {0}. Only the host changes these.", worldName);

    public static LocaleText MinScaleFor(string roleName)
        => "Session.Perm.Scale.MinFor".AsLocale("Min scale for {0}", roleName);

    public static LocaleText MaxScaleFor(string roleName)
        => "Session.Perm.Scale.MaxFor".AsLocale("Max scale for {0}", roleName);

    public static LocaleText KickMessage(string userName)
        => "Session.Perm.Kick.Message".AsLocale("\"{0}\" is disconnected from this session and can't rejoin for 5 minutes. Their invite stops working.", userName);

    public static LocaleText TempBanMessage(string userName)
        => "Session.Perm.TempBan.Message".AsLocale(
            "\"{0}\" is disconnected and blocked from rejoining until this session ends.", userName);
}

public sealed class SessionPermissionsPanel
{
    public const string KindNote = "permnote";
    public const string KindUser = "permuser";
    public const string KindMatrix = "permmatrix";

    // rebind is cheap since template writes are equality gated, and catches changes with no event
    // a per entry Role the host rewrote, a denial score decaying, a late user name
    private const float RefreshInterval = 0.25f;

    public enum Part
    {
        People,
        Roles,
        Abilities,
    }

    private static readonly DataModelPermissionDomain[] Domains =
    {
        DataModelPermissionDomain.Spawn,
        DataModelPermissionDomain.SaveCopy,
        DataModelPermissionDomain.Export,
        DataModelPermissionDomain.ToolUse,
        DataModelPermissionDomain.Touch,
        DataModelPermissionDomain.Script,
    };

    // rows of the first table after the domains, then one table each
    private static readonly DataModelPermissionFeature[] ThingFeatures =
    {
        DataModelPermissionFeature.Grab,
        DataModelPermissionFeature.SwapAvatar,
        DataModelPermissionFeature.ShareScreen,
    };

    private static readonly DataModelPermissionFeature[] PeopleFeatures =
    {
        DataModelPermissionFeature.Kick,
        DataModelPermissionFeature.Ban,
        DataModelPermissionFeature.Silence,
        DataModelPermissionFeature.Respawn,
        DataModelPermissionFeature.AssignRoles,
        DataModelPermissionFeature.SeeRoles,
    };

    private static readonly DataModelPermissionFeature[] MovingFeatures =
    {
        DataModelPermissionFeature.Walk,
        DataModelPermissionFeature.Fly,
        DataModelPermissionFeature.Teleport,
        DataModelPermissionFeature.Noclip,
        DataModelPermissionFeature.GrabWorld,
        DataModelPermissionFeature.JumpToUser,
    };

    private static readonly DataModelPermissionFeature[] CameraFeatures =
    {
        DataModelPermissionFeature.CameraFirstPerson,
        DataModelPermissionFeature.CameraThirdPerson,
        DataModelPermissionFeature.CameraGroup,
        DataModelPermissionFeature.CameraStationary,
        DataModelPermissionFeature.CameraManual,
        DataModelPermissionFeature.FrameOthers,
    };

    // the tools a role list can name, by type name since thats what the gate matches. labels in ToolLabel
    internal static readonly string[] ToolKinds =
    {
        "BrushTool", "ShapeTool", "LightTool", "MaterialTool", "TintTool", "GlueTool", "DuplicatorTool", "MeshColliderTool",
        "JointTool",
        "MeterTool", "MicTool", "CameraLeaveOutTool", "ScriptNodeTool", "ScriptedTool", "DevToolItem",
    };

    // the ceilings offered, index 0 = none
    private static readonly Lumora.Core.Audio.VoiceMode[] VoiceCeilings =
    {
        Lumora.Core.Audio.VoiceMode.Mute, Lumora.Core.Audio.VoiceMode.Whisper, Lumora.Core.Audio.VoiceMode.Normal, Lumora.Core.Audio.VoiceMode.Shout, Lumora.Core.Audio.VoiceMode.Broadcast,
    };

    private static readonly DataModelAccessClass[] JoinClasses =
    {
        DataModelAccessClass.Anonymous,
        DataModelAccessClass.Visitor,
        DataModelAccessClass.Contact,
        DataModelAccessClass.Group,
    };

    private readonly ListingItemSource _items = new();
    private readonly SettingsFonts _fonts = new();
    private ListingStyle _style = new ListingStyle();
    private ListingView? _view;
    private RectTransform? _viewport;
    private readonly SettingsRowFit _fit = new();
    private DashScrollbar? _scrollbar;
    private SessionPermissionRelay? _relay;
    private Slot? _host;
    private World? _world;
    private Action<IChangeable>? _configChanged;
    private WorldPermissionConfig? _watched;
    private string _userSignature = string.Empty;
    private string _roleSignature = string.Empty;
    // role whose scale slider is open, empty = none
    private string _scaleRole = string.Empty;
    private bool _scaleMinimum;
    // role whose voice, tools or role editor is open, empty = none
    private string _voiceRole = string.Empty;
    private string _toolsRole = string.Empty;
    private string _editRole = string.Empty;
    private float _accum;
    private bool _rebuildQueued;
    private Part _part = Part.People;
    private PermUserRowTemplate? _people;
    private LocaleText _intro = PermissionLocale.NoWorld;

    public bool IsDetached => _host == null || _host.IsDestroyed;
    public ListingView? View => _view;
    public IReadOnlyList<ListingItem> Items => _items.ItemsAt(string.Empty);
    public bool IsHost => _world != null && !_world.IsDestroyed && _world.IsAuthority;
    public Part Shown => _part;
    public LocaleText Intro => _intro;

    public void Show(Part part)
    {
        if (_part == part)
            return;
        _part = part;
        Rebuild();
        _view?.ResetToTop();
    }

    public void Attach(Slot page, ListingStyle style)
    {
        _style = style;
        _host = page;

        var dashboard = Dashboard.Of(page);
        _fonts.Regular = dashboard?.Font.Target;
        _fonts.Semibold = dashboard?.FontSemibold.Target;
        _fonts.Bold = dashboard?.FontBold.Target;
        // text with no font renders fuck all so the style always leaves here with one
        _style.Font ??= _fonts.Body;

        _relay = page.AttachComponent<SessionPermissionRelay>();
        _relay.Panel = this;
        var viewport = SettingsUI.Fill(page, "Viewport");

        _fit.IndentOf = static item => item.Key is "rolelist.name" or "rolelist.kind" or "rolelist.up" or "rolelist.down" or "rolelist.remove"
            || item.Key.StartsWith("tools.", StringComparison.Ordinal) || item.Key is "voice.edit" or "scale.edit" ? SessionScreen.InsideIndent : 0f;
        var labels = new SettingsLabelTemplate(_fonts) { Fit = _fit };
        var templates = new ListingTemplateMapper { DefaultHeight = SettingsMetrics.RowHeight };
        templates.Map<ListingHeader>(new SettingsSectionTemplate(_fonts));
        templates.Map<ListingSlider>(new SettingsSliderTemplate(_fonts) { Fit = _fit });
        templates.Map<ListingToggle>(new SettingsToggleTemplate(_fonts) { Fit = _fit });
        templates.Map<ListingAction>(new SettingsActionTemplate(_fonts) { Fit = _fit });
        templates.Map<ListingTextField>(new SettingsTextFieldTemplate(_fonts) { Fit = _fit });
        templates.Map<ListingChoice>(new SettingsChoiceTemplate(_fonts) { Fit = _fit });
        templates.Map<SettingsOpener>(new SettingsOpenerTemplate(_fonts, ToggleRole, icon => dashboard?.IconProvider(icon)) { Fit = _fit });
        templates.Map<ListingLabel>(labels);
        templates.Fallback(labels);
        templates.MapKind(KindNote, new PermNoteTemplate(_fonts) { Fit = _fit });
        _people = new PermUserRowTemplate(dashboard!, _fonts, this) { Fit = _fit };
        templates.MapKind(KindUser, _people);
        templates.MapKind(KindMatrix, new PermMatrixRowTemplate(_fonts, this, _relay) { Fit = _fit });
        _viewport = SettingsUI.Rect(viewport);
        _view = ListingView.Attach(viewport, _style, templates, _items);

        _scrollbar = BigPane.SlimBar(page);
        _scrollbar.Bind(_view.Scroll, SettingsUI.Rect(viewport),
            _view.ContentSlot == null ? null : SettingsUI.Rect(_view.ContentSlot), MarkDirty);
        page.World?.RunInUpdates(2, RefreshScrollbar);
    }

    // listing pins content height in its own update, so the bar lags a frame behind item set changes
    // called from the screen tick and after every rebuild
    public void RefreshScrollbar() => _scrollbar?.Refresh();

    public void Detach()
    {
        UnwatchConfig();
        _relay = null;
        _view = null;
        _scrollbar = null;
        _host = null;
        _world = null;
    }

    public void Bind(World? world)
    {
        if (IsDetached)
            return;
        if (!ReferenceEquals(world, _world))
        {
            UnwatchConfig();
            _world = world;
            _userSignature = string.Empty;
            _scaleRole = string.Empty;
            _voiceRole = string.Empty;
            _toolsRole = string.Empty;
            _editRole = string.Empty;
        }
        WatchConfig();
        Rebuild();
    }

    public void Tick(float delta)
    {
        if (IsDetached || _view == null)
            return;

        RefreshScrollbar();
        if (_people?.FacesMoved() == true)
            _view.RefreshValues();
        if (_viewport != null && _fit.Update(_viewport.ArrangedRect.width))
            _view.Refresh();

        if (_rebuildQueued)
        {
            _rebuildQueued = false;
            Rebuild();
            return;
        }

        _accum += delta;
        if (_accum < RefreshInterval)
            return;
        _accum = 0f;

        // config created on demand on the authority, reaches guests by state sync, maybe long after open. pick up once
        if (_watched == null && _world?.PermissionConfig != null)
        {
            WatchConfig();
            Rebuild();
            return;
        }

        // joins/leaves change the ROW SET and no config event covers that, roster isnt in the permission config
        // signature gated, nothing moved = one string build. the role order too, pills hold resolved names
        if (BuildUserSignature() != _userSignature || BuildRoleSignature() != _roleSignature)
        {
            Rebuild();
            return;
        }
        FollowClasses();
        _view.RefreshValues();
    }

    // pill strips hold resolved strings so a language switch has to rebuild items, a rebind wont do
    public void OnLocaleChanged()
    {
        _rebuildQueued = true;
        _view?.RefreshValues();
    }

    // CONFIG WATCH

    private void WatchConfig()
    {
        var config = _world?.PermissionConfig;
        if (config == null || config.IsDestroyed || ReferenceEquals(config, _watched))
            return;

        UnwatchConfig();
        _configChanged = _ => _view?.RefreshValues();
        for (int i = 0; i < config.SyncMemberCount; i++)
        {
            if (config.GetSyncMember(i) is IChangeable changeable)
                changeable.Changed += _configChanged;
        }
        config.Assignments.ElementsAdded += OnAssignmentsChanged;
        config.Assignments.ElementsRemoved += OnAssignmentsRemoved;
        _watched = config;
    }

    private void UnwatchConfig()
    {
        var config = _watched;
        _watched = null;
        if (config == null || config.IsDestroyed || _configChanged == null)
        {
            _configChanged = null;
            return;
        }
        for (int i = 0; i < config.SyncMemberCount; i++)
        {
            if (config.GetSyncMember(i) is IChangeable changeable)
                changeable.Changed -= _configChanged;
        }
        config.Assignments.ElementsAdded -= OnAssignmentsChanged;
        config.Assignments.ElementsRemoved -= OnAssignmentsRemoved;
        _configChanged = null;
    }

    private void OnAssignmentsChanged(Networking.Sync.SyncElementList<PermissionRoleAssignment> list, int index, int count)
        => _view?.RefreshValues();

    private void OnAssignmentsRemoved(Networking.Sync.SyncElementList<PermissionRoleAssignment> list, int index, int count)
        => _view?.RefreshValues();

    // BUILD

    private void Rebuild()
    {
        _items.ClearAll();
        _userSignature = BuildUserSignature();
        _roleSignature = BuildRoleSignature();

        var world = _world;
        if (world == null || world.IsDestroyed)
        {
            _intro = PermissionLocale.NoWorld;
            return;
        }

        var permissions = world.DataModelPermissions;
        if (permissions == null)
        {
            _intro = PermissionLocale.Syncing;
            return;
        }

        bool host = world.IsAuthority;
        var roles = permissions.AssignableRolesFor(world.Mode);
        ValidateScaleEditor(roles, host);
        ValidateEditors(roles, host);

        var me = world.LocalUser;
        bool delegated = !host && me != null && (permissions.AllowsFeature(me, DataModelPermissionFeature.AssignRoles)
            || permissions.AllowsFeature(me, DataModelPermissionFeature.Kick) || permissions.AllowsFeature(me, DataModelPermissionFeature.Ban));
        _intro = host
            ? PermissionLocale.IntroHost(WorldLabel(world))
            : world.PermissionConfig == null ? PermissionLocale.Syncing
            : delegated ? PermissionLocale.IntroModerator : PermissionLocale.IntroGuest;

        switch (_part)
        {
            case Part.Roles:
                if (host)
                    BuildRoleList(roles);
                BuildRoleClasses(roles, host);
                break;
            case Part.Abilities:
                BuildMatrix(host);
                break;
            default:
                BuildPeople(world, host);
                break;
        }
    }

    private void AddNote(string key, LocaleText text)
        => _items.AddRoot(new ListingCustom(key, KindNote, text));

    private void BuildPeople(World world, bool host)
    {
        int shown = 0;
        foreach (var user in world.GetAllUsers())
        {
            if (user == null || user.IsDestroyed)
                continue;
            // keyed on identity not name, a late name must not look like a new row to the reconcile
            string key = "user." + (string.IsNullOrEmpty(user.UserID.Value)
                ? user.ReferenceID.ToString()
                : user.UserID.Value);
            _items.AddRoot(PersonRow(key, user, host));
            shown++;
        }

        if (shown <= 1)
            AddNote("people.empty", PermissionLocale.PeopleEmpty);
    }

    private ListingChoice PersonRow(string key, User user, bool host)
    {
        var roles = GivableRoles();
        var options = new List<string>(roles.Count);
        for (int i = 0; i < roles.Count; i++)
            options.Add(RoleLabels.Of(roles[i]));
        return new ListingChoice(key, LocaleText.Plain(DisplayName(user)))
        {
            Kind = KindUser,
            Tag = user,
            Interactable = host || HasControls(user),
            Options = options,
            Read = () => user.IsDestroyed || RoleOf(user) is not { } role ? -1 : options.IndexOf(RoleLabels.Of(role)),
            Write = index => AssignRole(user, index),
        };
    }

    private void BuildRoleList(IReadOnlyList<DataModelPermissionRole> roles)
    {
        for (int i = 0; i < roles.Count; i++)
        {
            var role = roles[i];
            bool open = role.Name == _editRole;
            _items.AddRoot(new SettingsOpener("roleedit." + role.Name, LocaleText.Plain(RoleLabels.Of(role)))
            {
                Inside = role.Name,
                Open = open,
                Now = () => FindRole(role.Name) is { IsCustom: true, ActsLike: { } like } ? PermissionLocale.ActsLikeNow(RoleLabels.Of(like.Name)).Resolve() : string.Empty,
            });
            if (open)
                BuildRoleEditor(role);
        }
        _items.AddRoot(new ListingTextField("rolelist.add", PermissionLocale.AddRole)
        {
            Placeholder = PermissionLocale.AddRoleHint.Resolve(),
            MaxLength = WorldPermissionConfig.MaxRoleLabel,
            Read = () => string.Empty,
            Write = AddRole,
        });
    }

    private void ToggleRole(SettingsOpener opener)
    {
        _editRole = _editRole == opener.Inside ? string.Empty : opener.Inside;
        QueueRebuild();
    }

    private void BuildRoleEditor(DataModelPermissionRole editing)
    {
        string id = editing.Name;
        bool custom = editing.IsCustom;

        _items.AddRoot(new ListingTextField("rolelist.name", PermissionLocale.RoleName)
        {
            MaxLength = WorldPermissionConfig.MaxRoleLabel,
            Placeholder = RoleLabels.Of(id),
            Read = () => FindRole(id) is { } role ? RoleLabels.Of(role) : string.Empty,
            Write = text => EditConfig(config => config.RenameRole(id, text)),
        });

        if (custom)
        {
            var kinds = BuiltInKinds();
            var kindOptions = new List<string>(kinds.Count);
            foreach (var kind in kinds)
                kindOptions.Add(RoleLabels.Of(kind.Name));
            _items.AddRoot(new ListingChoice("rolelist.kind", PermissionLocale.ActsLike)
            {
                DetailText = PermissionLocale.ActsLikeHint,
                Options = kindOptions,
                Read = () => FindRole(id) is { } role ? IndexOf(kinds, role.ActsLike) : -1,
                Write = index =>
                {
                    if (index >= 0 && index < kinds.Count)
                        EditConfig(config => config.SetActsLike(id, kinds[index].Name));
                },
            });
        }

        _items.AddRoot(new ListingAction("rolelist.up", PermissionLocale.MoveUp)
        {
            ButtonLabel = PermissionLocale.Up,
            Invoke = () => MoveRole(id, 1),
        });
        _items.AddRoot(new ListingAction("rolelist.down", PermissionLocale.MoveDown)
        {
            ButtonLabel = PermissionLocale.Down,
            Invoke = () => MoveRole(id, -1),
        });
        if (custom)
        {
            _items.AddRoot(new ListingAction("rolelist.remove", PermissionLocale.RemoveRole)
            {
                ButtonLabel = PermissionLocale.Remove,
                DetailText = PermissionLocale.RemoveRoleHint,
                Destructive = true,
                Invoke = () =>
                {
                    bool gone = false;
                    EditConfig(config => gone = config.RemoveRole(id));
                    if (gone)
                    {
                        _editRole = string.Empty;
                        QueueRebuild();
                    }
                },
            });
        }
    }

    private void AddRole(string label)
    {
        string? id = null;
        // a new role starts as a Member, the pills under it change that
        EditConfig(config => id = config.AddRole(label, _world?.DataModelPermissions?.GuestRole.Name));
        if (id == null)
            return;
        _editRole = id;
        QueueRebuild();
    }

    private void MoveRole(string id, int step)
    {
        bool moved = false;
        EditConfig(config => moved = config.MoveRole(id, step));
        if (moved)
            QueueRebuild();
    }

    private List<DataModelPermissionRole> BuiltInKinds()
    {
        var kinds = new List<DataModelPermissionRole>();
        var permissions = _world?.DataModelPermissions;
        if (permissions == null)
            return kinds;
        foreach (var role in new[] { permissions.AdminRole, permissions.BuilderRole, permissions.ModeratorRole, permissions.GuestRole, permissions.SpectatorRole })
            kinds.Add(role);
        return kinds;
    }

    private static int IndexOf(List<DataModelPermissionRole> roles, DataModelPermissionRole role)
    {
        for (int i = 0; i < roles.Count; i++)
        {
            if (ReferenceEquals(roles[i], role))
                return i;
        }
        return -1;
    }

    public DataModelPermissionRole? FindRole(string? name)
        => string.IsNullOrEmpty(name) ? null : _world?.DataModelPermissions?.FindRole(name);

    // WHO GETS WHICH ROLE -xlinka
    private void BuildRoleClasses(IReadOnlyList<DataModelPermissionRole> roles, bool host)
    {
        _items.AddRoot(new ListingHeader("h.roles", PermissionLocale.RoleClasses));

        for (int c = 0; c < JoinClasses.Length; c++)
        {
            var accessClass = JoinClasses[c];
            string key = "role." + accessClass;

            if (!host)
            {
                _items.AddRoot(new ListingLabel(key, ClassLabel(accessClass),
                    () => RoleLabels.Of(ResolveClassRole(accessClass, out _))));
                continue;
            }

            var options = new List<string>(roles.Count + 1) { PermissionLocale.ModeDefault.Resolve() };
            var names = new List<string>(roles.Count);
            for (int i = 0; i < roles.Count; i++)
            {
                options.Add(RoleLabels.Of(roles[i]));
                names.Add(roles[i].Name);
            }

            _items.AddRoot(new ListingChoice(key, ClassLabel(accessClass))
            {
                DetailText = ClassHint(accessClass),
                Options = options,
                Read = () =>
                {
                    var role = ResolveClassRole(accessClass, out bool chosen);
                    return !chosen || role == null ? 0 : names.IndexOf(role.Name) + 1;
                },
                Write = index => WriteRoleClass(accessClass,
                    index <= 0 || index > names.Count ? string.Empty : names[index - 1]),
            });
        }
        string hostGroupTag = HostGroupLabel();
        AddNote("roles.note", hostGroupTag.Length > 0
            ? PermissionLocale.RoleClassesNoteGroup(hostGroupTag)
            : PermissionLocale.RoleClassesNote);
    }

    private LocaleText ClassHint(DataModelAccessClass accessClass)
        => ResolveClassRole(accessClass, out bool chosen) is { } role && !chosen ? PermissionLocale.ClassNow(RoleLabels.Of(role)) : default;

    // a change of world mode can change the role each class comes out as
    private void FollowClasses()
    {
        if (_part != Part.Roles || !IsHost)
            return;
        foreach (var item in _items.ItemsAt(string.Empty))
        {
            if (item is not ListingChoice || !item.Key.StartsWith("role.", StringComparison.Ordinal) || !Enum.TryParse(item.Key.AsSpan(5), out DataModelAccessClass accessClass))
                continue;
            var hint = ClassHint(accessClass);
            if (hint == item.DetailText)
                continue;
            item.DetailText = hint;
            _fit.MarkStale();
        }
    }

    private static LocaleText ClassLabel(DataModelAccessClass accessClass) => accessClass switch
    {
        DataModelAccessClass.Anonymous => PermissionLocale.ClassAnonymous,
        DataModelAccessClass.Contact => PermissionLocale.ClassContact,
        DataModelAccessClass.Group => PermissionLocale.ClassGroup,
        _ => PermissionLocale.ClassVisitor,
    };

    private static Sync<string>? RoleClassField(WorldPermissionConfig config, DataModelAccessClass accessClass)
        => accessClass switch
        {
            DataModelAccessClass.Anonymous => config.AnonymousRole,
            DataModelAccessClass.Visitor => config.VisitorRole,
            DataModelAccessClass.Contact => config.ContactRole,
            DataModelAccessClass.Group => config.GroupRole,
            _ => null,
        };

    // not read from the gates table, only the host runs the mode preset and a guests gate holds the wrong seeds
    // World.Mode is replicated so this resolves right on both sides -xlinka
    private DataModelPermissionRole? ResolveClassRole(DataModelAccessClass accessClass, out bool chosen)
    {
        chosen = false;
        var world = _world;
        var permissions = world?.DataModelPermissions;
        if (world == null || world.IsDestroyed || permissions == null)
            return null;

        var config = world.PermissionConfig;
        var field = config == null || config.IsDestroyed ? null : RoleClassField(config, accessClass);
        var named = field == null || field.Value.Length == 0 ? null : permissions.FindRole(field.Value);
        if (named != null && IsAssignableRole(named))
        {
            chosen = true;
            return named;
        }
        return permissions.SeedRoleFor(world.Mode, accessClass);
    }

    private bool IsAssignableRole(DataModelPermissionRole role)
    {
        var roles = AssignableRoles();
        for (int i = 0; i < roles.Count; i++)
        {
            if (ReferenceEquals(roles[i], role))
                return true;
        }
        return false;
    }

    private void WriteRoleClass(DataModelAccessClass accessClass, string roleName)
    {
        EditConfig(config =>
        {
            var field = RoleClassField(config, accessClass);
            if (field == null)
                return;
            if (field.Value != roleName)
                field.Value = roleName;

            // retired single default outranks per class values at the gate, clear it on first row edit or row edits
            // do fuck all -xlinka
            if (config.DefaultJoinerRole.Value.Length > 0)
                config.DefaultJoinerRole.Value = string.Empty;
        });
    }

    private void BuildMatrix(bool host)
    {
        _items.AddRoot(new ListingHeader("h.caps", PermissionLocale.ThingCaps));
        _items.AddRoot(new PermMatrixItem("caps.head", PermMatrixKind.Header, LocaleText.Empty) { Interactable = false });

        for (int i = 0; i < Domains.Length; i++)
        {
            var domain = Domains[i];
            _items.AddRoot(new PermMatrixItem("caps." + domain, PermMatrixKind.Capability, DomainLabel(domain))
            {
                Domain = domain,
                Interactable = host,
            });
            if (domain == DataModelPermissionDomain.ToolUse)
            {
                _items.AddRoot(new PermMatrixItem("caps.tools", PermMatrixKind.Tools, PermissionLocale.Tools)
                {
                    Interactable = host,
                });
                AddToolsEditor(host);
            }
        }
        AddFeatureRows(ThingFeatures, host);

        Section("people", PermissionLocale.PeopleCaps);
        AddFeatureRows(PeopleFeatures, host);
        _items.AddRoot(new PermMatrixItem("caps.voice", PermMatrixKind.Voice, PermissionLocale.Voice)
        {
            Interactable = host,
        });
        AddVoiceEditor(host);

        Section("moving", PermissionLocale.MovingCaps);
        AddFeatureRows(MovingFeatures, host);
        _items.AddRoot(new PermMatrixItem("scale.min", PermMatrixKind.MinScale, PermissionLocale.MinScale)
        {
            Interactable = host,
        });
        AddScaleEditor(host, minimum: true);

        _items.AddRoot(new PermMatrixItem("scale.max", PermMatrixKind.MaxScale, PermissionLocale.MaxScale)
        {
            Interactable = host,
        });
        AddScaleEditor(host, minimum: false);

        Section("camera", PermissionLocale.CameraCaps);
        AddFeatureRows(CameraFeatures, host);
        AddNote("caps.roles", PermissionLocale.RoleGuide);
    }

    // a heading and the role names again so a long scroll keeps its columns labelled
    private void Section(string key, LocaleText title)
    {
        _items.AddRoot(new ListingHeader("h." + key, title));
        _items.AddRoot(new PermMatrixItem(key + ".head", PermMatrixKind.Header, LocaleText.Empty)
        {
            Interactable = false,
        });
    }

    private void AddFeatureRows(DataModelPermissionFeature[] features, bool host)
    {
        foreach (var feature in features)
        {
            _items.AddRoot(new PermMatrixItem("feature." + feature, PermMatrixKind.Feature, FeatureLabel(feature))
            {
                Feature = feature,
                Interactable = host,
            });
        }
    }

    private void AddVoiceEditor(bool host)
    {
        if (!host || _voiceRole.Length == 0)
            return;
        string roleName = _voiceRole;
        var options = new List<string>(VoiceCeilings.Length + 1) { PermissionLocale.VoiceAny.Resolve() };
        foreach (var mode in VoiceCeilings)
            options.Add(VoiceLabel(mode).Resolve());
        _items.AddRoot(new ListingChoice("voice.edit", PermissionLocale.VoiceFor(RoleLabels.Of(FindRole(roleName))))
        {
            DetailText = PermissionLocale.ScaleHint,
            Options = options,
            Read = () =>
            {
                int ceiling = FindCap(roleName)?.VoiceCeiling.Value ?? 0;
                return ceiling <= 0 ? 0 : Array.IndexOf(VoiceCeilings, (Lumora.Core.Audio.VoiceMode)(ceiling - 1)) + 1;
            },
            Write = index => EditConfig(config =>
            {
                var entry = config.GetOrAddCap(roleName);
                int ceiling = index <= 0 || index > VoiceCeilings.Length ? 0 : (int)VoiceCeilings[index - 1] + 1;
                if (entry.VoiceCeiling.Value != ceiling)
                    entry.VoiceCeiling.Value = ceiling;
            }),
        });
    }

    private void AddToolsEditor(bool host)
    {
        if (!host || _toolsRole.Length == 0)
            return;
        string roleName = _toolsRole;
        _items.AddRoot(new ListingAction("tools.all", PermissionLocale.ToolsFor(RoleLabels.Of(FindRole(roleName))))
        {
            ButtonLabel = PermissionLocale.ToolsResetButton,
            DetailText = PermissionLocale.ToolsReset,
            Invoke = () => EditConfig(config => config.GetOrAddCap(roleName).SetToolList(null)),
        });
        foreach (var kind in ToolKinds)
        {
            string tool = kind;
            _items.AddRoot(new ListingToggle("tools." + tool, ToolLabel(tool))
            {
                Read = () => FindCap(roleName)?.ToolList() is not { } list || Array.IndexOf(list, tool) >= 0,
                Write = on => EditConfig(config =>
                {
                    var entry = config.GetOrAddCap(roleName);
                    var list = new List<string>(entry.ToolList() ?? ToolKinds);
                    list.Remove(tool);
                    if (on)
                        list.Add(tool);
                    entry.SetToolList(list);
                }),
            });
        }
    }

    private void AddScaleEditor(bool host, bool minimum)
    {
        if (!host || _scaleRole.Length == 0 || _scaleMinimum != minimum)
            return;

        string roleName = _scaleRole;
        _items.AddRoot(new ListingSlider("scale.edit", minimum
            ? PermissionLocale.MinScaleFor(RoleLabels.Of(FindRole(roleName)))
            : PermissionLocale.MaxScaleFor(RoleLabels.Of(FindRole(roleName))))
        {
            Min = 0f,
            Max = minimum ? 5f : 20f,
            Step = minimum ? 0.05f : 0.25f,
            DetailText = PermissionLocale.ScaleHint,
            Read = () => ReadScale(roleName, minimum),
            Write = value => EditConfig(config =>
            {
                var entry = config.GetOrAddCap(roleName);
                if (minimum)
                    entry.MinScale.Value = value;
                else
                    entry.MaxScale.Value = value;
            }),
            Format = DescribeScale,
        });
    }

    // HOST ACTIONS

    // index into GivableRoles. the host writes it, anyone else allowed asks the host who checks it again
    internal void AssignRole(User? user, int roleIndex)
    {
        var world = _world;
        if (user == null || world == null || world.IsDestroyed)
            return;
        var roles = GivableRoles();
        if (roleIndex < 0 || roleIndex >= roles.Count)
            return;
        var role = roles[roleIndex];

        if (!world.IsAuthority)
        {
            world.RunSynchronously(() =>
            {
                if (!user.IsDestroyed)
                    SessionModeration.Ask(world, user, ModerationAct.Role, role.Name);
            });
            return;
        }

        if (GetWritableConfig() == null)
            return;
        // config is the durable half, survives leaving and saves with the world, the gates session override applies
        // right now
        // write both so the role holds across a reconnect
        EditConfig(config => config.SetRole(user, role.Name));
        world.DataModelPermissions?.SetUserRole(user, role);
        _view?.RefreshValues();
        MarkDirty();
    }

    internal void SetFeature(string roleName, DataModelPermissionFeature feature, DataModelPermissionToggle value)
    {
        if (FeatureState(roleName, feature) == value)
            return;
        EditConfig(config => config.GetOrAddCap(roleName).SetFeature(feature, value));
        _view?.RefreshValues();
        MarkDirty();
    }

    internal void ToggleVoiceEditor(string roleName) => ToggleEditor(ref _voiceRole, roleName);

    internal void ToggleToolsEditor(string roleName) => ToggleEditor(ref _toolsRole, roleName);

    private void ToggleEditor(ref string open, string roleName)
    {
        if (!IsHost)
            return;
        open = open == roleName ? string.Empty : roleName;
        QueueRebuild();
    }

    internal void SetCap(string roleName, DataModelPermissionDomain domain, DataModelPermissionToggle value)
    {
        if (CapState(roleName, domain) == value)
            return;
        EditConfig(config => ToggleField(config.GetOrAddCap(roleName), domain).Value = value);
        _view?.RefreshValues();
        MarkDirty();
    }

    internal void ResetCapsToMode()
    {
        var config = GetWritableConfig();
        if (config == null)
            return;

        bool changed = false;
        EditConfig(_ =>
        {
            foreach (var entry in config.RoleCaps)
            {
                if (entry == null || entry.IsDestroyed)
                    continue;
                for (int i = 0; i < Domains.Length; i++)
                {
                    var field = ToggleField(entry, Domains[i]);
                    if (field.Value == DataModelPermissionToggle.Inherit)
                        continue;
                    field.Value = DataModelPermissionToggle.Inherit;
                    changed = true;
                }
                if (!string.IsNullOrEmpty(entry.Features.Value))
                {
                    entry.Features.Value = string.Empty;
                    changed = true;
                }
            }
        });

        if (!changed)
            return;
        _view?.RefreshValues();
        MarkDirty();
    }

    internal void ToggleScaleEditor(string roleName, bool minimum)
    {
        if (!IsHost)
            return;
        if (_scaleRole == roleName && _scaleMinimum == minimum)
        {
            _scaleRole = string.Empty;
        }
        else
        {
            _scaleRole = roleName;
            _scaleMinimum = minimum;
        }
        QueueRebuild();
    }

    internal void RequestKick(User? user)
    {
        var world = _world;
        if (user == null || world == null || !MayAct(user, ModerationAct.Kick))
            return;
        string name = DisplayName(user);
        ModalHost.Confirm(_host, PermissionLocale.KickTitle, PermissionLocale.KickMessage(name),
            PermissionLocale.KickConfirm, () => Moderate(world, user, ModerationAct.Kick));
    }

    internal void RequestTempBan(User? user)
    {
        var world = _world;
        if (user == null || world == null || !MayAct(user, ModerationAct.TempBan))
            return;
        string name = DisplayName(user);
        ModalHost.Confirm(_host, PermissionLocale.TempBanTitle, PermissionLocale.TempBanMessage(name),
            PermissionLocale.TempBanConfirm, () => Moderate(world, user, ModerationAct.TempBan));
    }

    private void Moderate(World world, User user, ModerationAct act)
    {
        world.RunSynchronously(() =>
        {
            if (!user.IsDestroyed)
                SessionModeration.Ask(world, user, act);
        });
        QueueRebuild();
    }

    private void QueueRebuild() => _rebuildQueued = true;

    // READS

    public DataModelPermissionRole? RoleOf(User? user)
        => user == null ? null : _world?.DataModelPermissions?.GetRole(user);

    // roster as fetched by the HOST. always false on a guest since guests hold no roster -xlinka
    public bool IsGroupActor(User? user)
    {
        var permissions = _world?.DataModelPermissions;
        if (permissions == null || user == null || user.IsDestroyed)
            return false;
        return permissions.IsGroupMember(user.AccountId.Value);
    }

    // empty when not hosted for a group. read through the root slot's settings, World.Configuration attaches on the
    // authority and a guest would create a second one
    public string HostGroupLabel()
    {
        var world = _world;
        if (world == null || world.IsDestroyed)
            return string.Empty;
        return GroupSessionTags.WorldShortTag(world);
    }

    public bool IsHostUser(User? user)
    {
        var permissions = _world?.DataModelPermissions;
        return permissions != null && user != null && ReferenceEquals(permissions.GetRole(user), permissions.HostRole);
    }

    public IReadOnlyList<DataModelPermissionRole> AssignableRoles()
    {
        var world = _world;
        if (world == null || world.IsDestroyed || world.DataModelPermissions == null)
            return Array.Empty<DataModelPermissionRole>();
        return world.DataModelPermissions.AssignableRolesFor(world.Mode);
    }

    // what this machines user may do to that person, the host decides again on its own view
    public bool MayAct(User? user, ModerationAct act)
        => _world != null && !_world.IsDestroyed && SessionModeration.May(_world, _world.LocalUser, user, act);

    public bool MayGiveRoles(User? user) => MayAct(user, ModerationAct.Role) && GivableRoles().Count > 0;

    public bool HasControls(User? user)
        => user != null && !user.IsDestroyed && !IsHostUser(user)
            && (MayGiveRoles(user) || MayAct(user, ModerationAct.Kick) || MayAct(user, ModerationAct.TempBan));

    // up to this machines own role, all of them for the host
    public IReadOnlyList<DataModelPermissionRole> GivableRoles()
    {
        var world = _world;
        if (world == null || world.IsDestroyed)
            return Array.Empty<DataModelPermissionRole>();
        return world.IsAuthority ? AssignableRoles() : SessionModeration.GivableBy(world, world.LocalUser);
    }

    public static string DisplayName(User user)
    {
        string? name = user.UserName?.Value;
        return string.IsNullOrEmpty(name) ? "Session.User.Unnamed".AsLocale("User {0}", user.ReferenceID.ToString()).Resolve() : name!;
    }

    private static string WorldLabel(World world) => Management.WorldManager.DisplayName(world);

    private string BuildUserSignature()
    {
        var world = _world;
        if (world == null || world.IsDestroyed)
            return string.Empty;
        var users = world.GetAllUsers();
        var builder = new System.Text.StringBuilder(users.Count * 12);
        for (int i = 0; i < users.Count; i++)
        {
            var user = users[i];
            if (user == null || user.IsDestroyed)
                continue;
            builder.Append(user.ReferenceID).Append(':');
        }
        return builder.ToString();
    }

    private string BuildRoleSignature()
    {
        var roles = AssignableRoles();
        var builder = new System.Text.StringBuilder(roles.Count * 16);
        for (int i = 0; i < roles.Count; i++)
            builder.Append(roles[i].Name).Append('=').Append(roles[i].Label).Append('>').Append(roles[i].ActsLike.Name).Append(';');
        return builder.ToString();
    }

    // CAPS

    private PermissionRoleCapEntry? FindCap(string roleName)
    {
        var config = _world?.PermissionConfig;
        if (config == null || config.IsDestroyed)
            return null;
        // read only on purpose, GetOrAddCap writes and a guest rendering this must not author a list entry
        foreach (var entry in config.RoleCaps)
        {
            if (entry != null && !entry.IsDestroyed && entry.Role.Value == roleName)
                return entry;
        }
        return null;
    }

    private WorldPermissionConfig? GetWritableConfig()
    {
        var world = _world;
        if (world == null || world.IsDestroyed || !world.IsAuthority)
            return null;
        var config = world.PermissionConfig;
        return config == null || config.IsDestroyed ? null : config;
    }

    // WorldPermissionConfig is config locked, a write outside the edit scope gets refused, host included
    // the scope also passes a Social or Event worlds freeze, see World.EnterConfigEdit -xlinka
    private void EditConfig(Action<WorldPermissionConfig> apply)
    {
        var config = GetWritableConfig();
        if (config == null)
            return;
        var hooks = config.World!.HookManager;
        hooks?.DataModelLock(System.Threading.Thread.CurrentThread);
        try
        {
            using var configEdit = config.World!.EnterConfigEdit();
            apply(config);
        }
        finally
        {
            hooks?.DataModelUnlock();
        }
    }

    public DataModelPermissionToggle CapState(string roleName, DataModelPermissionDomain domain)
    {
        var entry = FindCap(roleName);
        return entry == null ? DataModelPermissionToggle.Inherit : ToggleField(entry, domain).Value;
    }

    // gate result for an empty role too, AllowsDomainFor = compiled cap, host toggle, mode ceiling last and binding -xlinka
    public bool CapAllows(DataModelPermissionRole role, DataModelPermissionDomain domain)
    {
        var world = _world;
        var permissions = world?.DataModelPermissions;
        if (world == null || permissions == null)
            return false;

        // AllowsDomainFor uses the gates mode, stale on a guest since only the host runs the preset. World.Mode
        // replicates
        // so the ceiling on top stops a guest reading Yes. only narrows, the hosts cell is unchanged -xlinka
        return permissions.AllowsDomainFor(role, domain)
            && Lumora.Warden.WorldModePolicy.ModeAllows(world.Mode, domain);
    }

    public DataModelPermissionToggle FeatureState(string roleName, DataModelPermissionFeature feature)
        => FindCap(roleName)?.FeatureState(feature) ?? DataModelPermissionToggle.Inherit;

    // the roles switch, then the replicated mode ceiling on top so a guest never reads Yes the host would refuse
    public bool FeatureAllows(DataModelPermissionRole role, DataModelPermissionFeature feature)
    {
        var world = _world;
        var permissions = world?.DataModelPermissions;
        return world != null && permissions != null && permissions.RoleHasFeature(role, feature)
            && Lumora.Warden.WorldModePolicy.ModeAllowsFeature(world.Mode, feature);
    }

    public bool ModeForcesOff(DataModelPermissionFeature feature)
        => _world != null && !Lumora.Warden.WorldModePolicy.ModeAllowsFeature(_world.Mode, feature);

    public string VoiceText(DataModelPermissionRole role)
    {
        var ceiling = _world?.DataModelPermissions?.VoiceCeilingOf(role);
        return ceiling is { } mode ? VoiceLabel(mode).Resolve() : PermissionLocale.VoiceAny.Resolve();
    }

    public string ToolsText(DataModelPermissionRole role)
    {
        var tools = _world?.DataModelPermissions?.ToolsOf(role);
        return tools == null ? PermissionLocale.ToolsAny.Resolve() : PermissionLocale.ToolsSome(tools.Count).Resolve();
    }

    public bool IsVoiceOpen(string roleName) => _voiceRole == roleName;

    public bool IsToolsOpen(string roleName) => _toolsRole == roleName;

    public string ScaleText(string roleName, bool minimum) => DescribeScale(ReadScale(roleName, minimum));

    public bool IsScaleOpen(string roleName, bool minimum)
        => _scaleRole == roleName && _scaleMinimum == minimum;

    // never create the cap entry here, GetOrAddCap writes and the authority refuses a guests list element
    // unset reads as zero, an inactive bound to the gate
    private float ReadScale(string roleName, bool minimum)
    {
        var entry = FindCap(roleName);
        if (entry == null)
            return 0f;
        return minimum ? entry.MinScale.Value : entry.MaxScale.Value;
    }

    // a mode switch can drop the role whose slider is open, and guests never get one
    private void ValidateScaleEditor(IReadOnlyList<DataModelPermissionRole> roles, bool host)
    {
        if (_scaleRole.Length == 0)
            return;
        if (!host)
        {
            _scaleRole = string.Empty;
            return;
        }
        for (int i = 0; i < roles.Count; i++)
        {
            if (roles[i].Name == _scaleRole)
                return;
        }
        _scaleRole = string.Empty;
    }

    // same for the voice, tools and role editors, a removed role or a mode switch closes them
    private void ValidateEditors(IReadOnlyList<DataModelPermissionRole> roles, bool host)
    {
        _voiceRole = host && Offers(roles, _voiceRole) ? _voiceRole : string.Empty;
        _toolsRole = host && Offers(roles, _toolsRole) ? _toolsRole : string.Empty;
        _editRole = host && Offers(roles, _editRole) ? _editRole : string.Empty;
    }

    private static bool Offers(IReadOnlyList<DataModelPermissionRole> roles, string name)
    {
        if (name.Length == 0)
            return false;
        for (int i = 0; i < roles.Count; i++)
        {
            if (string.Equals(roles[i].Name, name, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static Sync<DataModelPermissionToggle> ToggleField(PermissionRoleCapEntry entry, DataModelPermissionDomain domain)
        => domain switch
        {
            DataModelPermissionDomain.Spawn => entry.Spawn,
            DataModelPermissionDomain.SaveCopy => entry.SaveCopy,
            DataModelPermissionDomain.Export => entry.Export,
            DataModelPermissionDomain.ToolUse => entry.ToolUse,
            DataModelPermissionDomain.Script => entry.Script,
            _ => entry.Touch,
        };

    public bool ModeForcesOff(DataModelPermissionDomain domain)
    {
        var world = _world;
        var permissions = world?.DataModelPermissions;
        if (world == null || permissions == null)
            return false;

        // mode ceiling first, its replicated so a guest gets it right too
        // the local gate alone shows a frozen world allowing tools
        if (!Lumora.Warden.WorldModePolicy.ModeAllows(world.Mode, domain))
            return true;

        // then the gate itself, via the host. host cap grants every domain, so a denied host means a ceiling
        // a hand-set SocialLock in a Builder world is the one ceiling the replicated mode can't see
        var hostUser = FirstHostUser();
        return hostUser != null && !permissions.AllowsDomain(hostUser, domain);
    }

    private User? FirstHostUser()
    {
        var world = _world;
        var permissions = world?.DataModelPermissions;
        if (world == null || permissions == null)
            return null;
        foreach (var user in world.GetAllUsers())
        {
            if (user != null && !user.IsDestroyed && ReferenceEquals(permissions.GetRole(user), permissions.HostRole))
                return user;
        }
        return null;
    }

    // FORMATTING

    private static LocaleText DomainLabel(DataModelPermissionDomain domain) => domain switch
    {
        DataModelPermissionDomain.Spawn => PermissionLocale.CapSpawn,
        DataModelPermissionDomain.SaveCopy => PermissionLocale.CapSaveCopy,
        DataModelPermissionDomain.Export => PermissionLocale.CapExport,
        DataModelPermissionDomain.ToolUse => PermissionLocale.CapToolUse,
        DataModelPermissionDomain.Script => PermissionLocale.CapScript,
        _ => PermissionLocale.CapTouch,
    };

    private static LocaleText FeatureLabel(DataModelPermissionFeature feature) => feature switch
    {
        DataModelPermissionFeature.Kick => PermissionLocale.FeatureKick,
        DataModelPermissionFeature.Ban => PermissionLocale.FeatureBan,
        DataModelPermissionFeature.Silence => PermissionLocale.FeatureSilence,
        DataModelPermissionFeature.Respawn => PermissionLocale.FeatureRespawn,
        DataModelPermissionFeature.AssignRoles => PermissionLocale.FeatureAssignRoles,
        DataModelPermissionFeature.SeeRoles => PermissionLocale.FeatureSeeRoles,
        DataModelPermissionFeature.JumpToUser => PermissionLocale.FeatureJump,
        DataModelPermissionFeature.SwapAvatar => PermissionLocale.FeatureSwapAvatar,
        DataModelPermissionFeature.Grab => PermissionLocale.FeatureGrab,
        DataModelPermissionFeature.Walk => PermissionLocale.FeatureWalk,
        DataModelPermissionFeature.Fly => PermissionLocale.FeatureFly,
        DataModelPermissionFeature.Teleport => PermissionLocale.FeatureTeleport,
        DataModelPermissionFeature.Noclip => PermissionLocale.FeatureNoclip,
        DataModelPermissionFeature.GrabWorld => PermissionLocale.FeatureGrabWorld,
        DataModelPermissionFeature.CameraFirstPerson => PermissionLocale.FeatureFirstPerson,
        DataModelPermissionFeature.CameraThirdPerson => PermissionLocale.FeatureThirdPerson,
        DataModelPermissionFeature.CameraGroup => PermissionLocale.FeatureGroup,
        DataModelPermissionFeature.CameraStationary => PermissionLocale.FeatureStationary,
        DataModelPermissionFeature.CameraManual => PermissionLocale.FeatureManual,
        DataModelPermissionFeature.ShareScreen => PermissionLocale.FeatureShareScreen,
        _ => PermissionLocale.FeatureFrameOthers,
    };

    private static LocaleText VoiceLabel(Lumora.Core.Audio.VoiceMode mode) => mode switch
    {
        Lumora.Core.Audio.VoiceMode.Mute => PermissionLocale.VoiceMute,
        Lumora.Core.Audio.VoiceMode.Whisper => PermissionLocale.VoiceWhisper,
        Lumora.Core.Audio.VoiceMode.Normal => PermissionLocale.VoiceNormal,
        Lumora.Core.Audio.VoiceMode.Shout => PermissionLocale.VoiceShout,
        _ => PermissionLocale.VoiceBroadcast,
    };

    internal static LocaleText ToolLabel(string kind) => kind switch
    {
        "BrushTool" => "Session.Perm.Tool.Brush".AsLocale("Brush"),
        "ShapeTool" => "Session.Perm.Tool.Shape".AsLocale("Shapes"),
        "LightTool" => "Session.Perm.Tool.Light".AsLocale("Lights"),
        "MaterialTool" => "Session.Perm.Tool.Material".AsLocale("Materials"),
        "TintTool" => CreateNewLocale.TintTool,
        "GlueTool" => "Session.Perm.Tool.Glue".AsLocale("Glue"),
        "DuplicatorTool" => "Session.Perm.Tool.Duplicator".AsLocale("Duplicator"),
        "MeshColliderTool" => "Session.Perm.Tool.MeshCollider".AsLocale("Colliders"),
        "JointTool" => "Session.Perm.Tool.Joint".AsLocale("Joints"),
        "MeterTool" => "Session.Perm.Tool.Meter".AsLocale("Measure"),
        "MicTool" => "Session.Perm.Tool.Mic".AsLocale("Microphone"),
        "CameraLeaveOutTool" => "Session.Perm.Tool.CameraLeaveOut".AsLocale("Camera hide"),
        "ScriptNodeTool" => "Session.Perm.Tool.ScriptNode".AsLocale("Loom"),
        "ScriptedTool" => "Session.Perm.Tool.Scripted".AsLocale("Scripted tools"),
        "DevToolItem" => "Session.Perm.Tool.Dev".AsLocale("Dev tool"),
        _ => LocaleText.Plain(kind),
    };

    private static string DescribeScale(float value)
        => value <= 0f ? PermissionLocale.ScaleAny.Resolve() : value.ToString("0.##") + "x";

    private void MarkDirty() => _host?.GetComponentInParents<Canvas>()?.MarkDirty();
}
