// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Components.UI;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Networking.Session;
using Lumora.Core.Networking.Streams;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Components;

// build rows on the authority but check writes for the pressing user
// user records and streams remain writable only by their owning machine - xlinka
[ComponentCategory("Utility/Inspectors")]
public sealed class UserInspectorPanel : Component, IInspectorActionHandler
{
    public enum View { User, Components, Streams }

    public const float PanelWidth = 1180f;
    public const float PanelHeight = 1100f;
    private const float ListWidth = 360f;
    private const float ChildIndent = 34f;

    public readonly SyncRef<User> ViewUser;
    public readonly Sync<View> ViewGroup;
    public readonly Sync<ushort> ViewStreamGroup;
    public readonly SyncFieldList<ulong> ExpandedUsers;

    private readonly SyncRef<Slot> _listContent;
    private readonly SyncRef<Slot> _detailContent;
    private readonly SyncRef<Text> _listTitle;
    private readonly SyncRef<Text> _detailTitle;

    private bool _listDirty = true;
    private bool _detailDirty = true;
    private World? _watched;
    private User? _watchedUser;
    private readonly Dictionary<User, Action<uint>> _streamWatches = new();

    public static readonly LocaleText Title = "UserInspector.Title".AsLocale("User Inspector");
    public static readonly LocaleText Pick = "UserInspector.Pick".AsLocale("Pick someone on the left.");
    public static readonly LocaleText RecordRow = "UserInspector.Record".AsLocale("User");
    public static readonly LocaleText HostTag = "UserInspector.Host".AsLocale("host");
    public static readonly LocaleText YouTag = "UserInspector.You".AsLocale("you");
    public static readonly LocaleText HostAndYouTag = "UserInspector.HostAndYou".AsLocale("host, you");
    public static readonly LocaleText NoComponents =
        "UserInspector.NoComponents".AsLocale("No user components. One comes when something asks for it, such as a graph reading this person's controller.");
    public static readonly LocaleText NoStreams = "UserInspector.NoStreams".AsLocale("Nothing is in this group any more.");
    public static readonly LocaleText AccountTip = "UserInspector.AccountData".AsLocale("Set by the account or the session, not edited here.");

    public static LocaleText People(int count) => "UserInspector.People".AsLocale("People ({0})", count);

    public static LocaleText ComponentsRow(int count) => "UserInspector.Components".AsLocale("Components ({0})", count);

    public static LocaleText StreamsRow(string group, int count) => "UserInspector.Streams".AsLocale("Streams: {0} ({1})", group, count);

    public static LocaleText Header(string name, string id) => "UserInspector.Header".AsLocale("User: {0} ({1})", name, id);

    public static LocaleText HeaderComponents(string name, string id, int count)
        => "UserInspector.HeaderComponents".AsLocale("User: {0} ({1}) · Components ({2})", name, id, count);

    public static LocaleText HeaderStreams(string name, string id, string group, int count)
        => "UserInspector.HeaderStreams".AsLocale("User: {0} ({1}) · Streams: {2} ({3})", name, id, group, count);

    public static LocaleText OwnMachineTip(string name) => "UserInspector.OwnMachine".AsLocale("Only {0}'s own machine writes this.", name);

    public UserInspectorPanel()
    {
        ViewUser = new SyncRef<User>(this);
        ViewGroup = new Sync<View>(this, View.User);
        ViewStreamGroup = new Sync<ushort>(this, 0);
        ExpandedUsers = new SyncFieldList<ulong>(this);
        ViewUser.MarkUiState();
        ViewGroup.MarkUiState();
        ViewStreamGroup.MarkUiState();
        ExpandedUsers.MarkUiState();
        _listContent = new SyncRef<Slot>(this);
        _detailContent = new SyncRef<Slot>(this);
        _listTitle = new SyncRef<Text>(this);
        _detailTitle = new SyncRef<Text>(this);
    }

    public static UserInspectorPanel? Spawn(World world)
    {
        if (world?.RootSlot == null)
            return null;
        var panelSlot = world.AddSpawnSlot(world.RootSlot, "User Inspector");
        panelSlot.Persistent.Value = false;
        panelSlot.Tag.Value = "Developer";
        InspectorSpawnPose.PlaceInFront(panelSlot, world, InspectorUI.PanelScale);
        return panelSlot.AttachComponent<UserInspectorPanel>();
    }

    public override void OnAttach()
    {
        base.OnAttach();
        var theme = Slot.GetOrAttachComponent<UITheme>();
        var shell = Slot.GetOrAttachComponent<PanelShell>();
        shell.SetTitle(Title);
        shell.Size.Value = new float2(PanelWidth, PanelHeight);
        theme.ApplyTo(shell);
        shell.RebuildContent(BuildLayout);
    }

    public override void OnStart()
    {
        base.OnStart();
        _watched = World;
        if (_watched != null)
        {
            _watched.UserAdded += OnRosterChanged;
            _watched.UserRemoved += OnRosterChanged;
        }
        ExpandedUsers.OnChanged += OnExpandedChanged;
        SessionEditConsent.Changed += OnEditConsentChanged;
        _listDirty = _detailDirty = true;
        MarkChangeDirty();
    }

    public override void OnDestroy()
    {
        if (_watched != null)
        {
            _watched.UserAdded -= OnRosterChanged;
            _watched.UserRemoved -= OnRosterChanged;
            _watched = null;
        }
        ExpandedUsers.OnChanged -= OnExpandedChanged;
        SessionEditConsent.Changed -= OnEditConsentChanged;
        WatchUser(null);
        foreach (var (user, watch) in _streamWatches)
            user.streamConfiguration.OnChanged -= watch;
        _streamWatches.Clear();
        base.OnDestroy();
    }

    // seal and consent viewer is the panel's bringer. the authority builds all rows so the local user is the wrong viewer
    private User? Viewer => Security.ItemSeals.BringerOf(Slot);

    private void OnRosterChanged(User user)
    {
        _listDirty = true;
        if (ReferenceEquals(user, ViewUser.RawTarget))
            _detailDirty = true;
        MarkChangeDirty();
    }

    private void OnExpandedChanged(SyncFieldList<ulong> list)
    {
        _listDirty = true;
        MarkChangeDirty();
    }

    private void OnEditConsentChanged(World world, User who)
    {
        if (IsDestroyed || !ReferenceEquals(world, World) || World?.IsAuthority != true)
            return;
        if (!ReferenceEquals(who, ViewUser.Target) && !ReferenceEquals(who, Viewer))
            return;
        _detailDirty = true;
        MarkChangeDirty();
    }

    private void OnStreamsChanged(uint _)
    {
        _listDirty = true;
        if (ViewGroup.Value == View.Streams)
            _detailDirty = true;
        MarkChangeDirty();
    }

    private void OnComponentsChanged(UserComponent _)
    {
        _listDirty = true;
        if (ViewGroup.Value == View.Components)
            _detailDirty = true;
        MarkChangeDirty();
    }

    private void WatchUser(User? user)
    {
        if (ReferenceEquals(user, _watchedUser))
            return;
        if (_watchedUser != null)
        {
            _watchedUser.ComponentAdded -= OnComponentsChanged;
            _watchedUser.ComponentRemoved -= OnComponentsChanged;
        }
        _watchedUser = user;
        if (user != null)
        {
            user.ComponentAdded += OnComponentsChanged;
            user.ComponentRemoved += OnComponentsChanged;
        }
    }

    private void BuildLayout(UIBuilder ui)
    {
        var page = ui.Current;
        InspectorUI.ApplyTheme(ui, Slot);
        var column = page.AttachComponent<VerticalLayout>();
        column.Spacing.Value = 6f;
        column.PaddingLeft.Value = 6f;
        column.PaddingRight.Value = 6f;
        column.PaddingTop.Value = 6f;
        column.PaddingBottom.Value = 6f;
        column.ForceExpandWidth.Value = true;
        column.ForceExpandHeight.Value = false;

        var body = page.AddSlot("Body");
        body.AttachComponent<RectTransform>();
        var bodyElement = body.AttachComponent<LayoutElement>();
        bodyElement.FlexibleHeight.Value = 1f;
        bodyElement.MinHeight.Value = 400f;
        var bodyLayout = body.AttachComponent<HorizontalLayout>();
        bodyLayout.Spacing.Value = 6f;
        bodyLayout.ForceExpandHeight.Value = true;
        bodyLayout.ForceExpandWidth.Value = false;

        var left = Pane(body, "People", ListWidth, 0f);
        _listTitle.Target = PaneTitle(left);
        _listContent.Target = ScrollList(left, "List");

        var right = Pane(body, "Detail", 0f, 1f);
        _detailTitle.Target = PaneTitle(right);
        _detailContent.Target = ScrollList(right, "Members");
    }

    private Slot Pane(Slot body, string name, float width, float flexible)
    {
        var pane = body.AddSlot(name);
        pane.AttachComponent<RectTransform>();
        var element = pane.AttachComponent<LayoutElement>();
        if (width > 0f)
        {
            element.MinWidth.Value = width;
            element.PreferredWidth.Value = width;
        }
        else
        {
            element.MinWidth.Value = 420f;
        }
        element.FlexibleWidth.Value = flexible;
        var image = pane.AttachComponent<Image>();
        image.Tint.Value = InspectorUI.PaneColor;
        image.CornerRadius.Value = DashTheme.RadiusCard;
        pane.AttachComponent<GraphicChunkRoot>();
        var layout = pane.AttachComponent<VerticalLayout>();
        layout.Spacing.Value = 3f;
        layout.PaddingLeft.Value = 4f;
        layout.PaddingRight.Value = 4f;
        layout.PaddingTop.Value = 4f;
        layout.PaddingBottom.Value = 4f;
        layout.ForceExpandWidth.Value = true;
        layout.ForceExpandHeight.Value = false;
        return pane;
    }

    private Text PaneTitle(Slot pane)
    {
        InspectorUI.FixedRow(pane, "Title", 30f, out var ui, Slot);
        ui.PushStyle();
        ui.FlexibleWidth(1f);
        var text = ui.Text(string.Empty, InspectorUI.FontSize, InspectorUI.MutedColor);
        InspectorUI.FillParent(text.RectTransform!);
        text.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        text.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        ui.PopStyle();
        return text;
    }

    private Slot ScrollList(Slot pane, string name)
    {
        var host = pane.AddSlot(name);
        host.AttachComponent<RectTransform>();
        var element = host.AttachComponent<LayoutElement>();
        element.FlexibleHeight.Value = 1f;
        element.MinHeight.Value = 200f;
        var scrollUi = new UIBuilder(host);
        InspectorUI.ApplyTheme(scrollUi, Slot);
        var scroll = scrollUi.ScrollRect(out var content, null, color.Transparent);
        scroll.RowsActOnRelease.Value = true;
        InspectorUI.FillParent(scroll.Slot.GetComponent<RectTransform>()!);
        var layout = content.Slot.AttachComponent<VerticalLayout>();
        layout.Spacing.Value = 2f;
        layout.ForceExpandWidth.Value = true;
        layout.ForceExpandHeight.Value = false;
        return content.Slot;
    }

    public override void OnChanges()
    {
        base.OnChanges();
        if (World?.IsAuthority != true)
            return;
        using var keep = World.DataModelPermissions?.EnterUiUpkeep(this);
        if (ViewUser.Target is { IsDestroyed: true })
            ViewUser.Target = null;
        bool picked = ViewUser.GetWasChangedAndClear() | ViewGroup.GetWasChangedAndClear() | ViewStreamGroup.GetWasChangedAndClear();
        if (picked)
            _listDirty = _detailDirty = true;
        WatchStreams();
        if (_listDirty)
        {
            _listDirty = false;
            RebuildList();
        }
        if (_detailDirty)
        {
            _detailDirty = false;
            RebuildDetail();
        }
    }

    // groups are added and removed by their owner, it reaches every machine as that user's stream configuration
    private void WatchStreams()
    {
        var here = new HashSet<User>();
        foreach (var user in World.GetAllUsers())
        {
            if (user == null || user.IsDestroyed)
                continue;
            here.Add(user);
            if (_streamWatches.ContainsKey(user))
                continue;
            Action<uint> watch = OnStreamsChanged;
            user.streamConfiguration.OnChanged += watch;
            _streamWatches[user] = watch;
        }
        foreach (var user in new List<User>(_streamWatches.Keys))
        {
            if (here.Contains(user))
                continue;
            if (!user.IsDisposed)
                user.streamConfiguration.OnChanged -= _streamWatches[user];
            _streamWatches.Remove(user);
        }
    }

    private static string IdOf(User user) => user.ReferenceID.RawValue.ToString(CultureInfo.InvariantCulture);

    private User? UserById(string id)
    {
        if (World == null || !ulong.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out ulong raw))
            return null;
        foreach (var user in World.GetAllUsers())
        {
            if (user is { IsDestroyed: false } && user.ReferenceID.RawValue == raw)
                return user;
        }
        return null;
    }

    private bool IsExpanded(User user)
    {
        ulong id = user.ReferenceID.RawValue;
        foreach (var value in ExpandedUsers)
        {
            if (value == id)
                return true;
        }
        return false;
    }

    private void RebuildList()
    {
        var container = _listContent.Target;
        if (container == null || container.IsDestroyed)
            return;
        container.DestroyChildren();
        var users = new List<User>();
        foreach (var user in World.GetAllUsers())
        {
            if (user is { IsDestroyed: false })
                users.Add(user);
        }
        if (_listTitle.Target is { IsDestroyed: false } title)
            LocaleTextRegistry.Bind(title, People(users.Count));

        var shown = ViewUser.Target;
        var viewer = Viewer;
        foreach (var user in users)
        {
            string id = IdOf(user);
            bool picked = ReferenceEquals(user, shown);
            bool open = IsExpanded(user);
            var row = InspectorUI.FixedRow(container, "Person", InspectorUI.RowHeight, out var ui, Slot);
            if (picked)
                Tint(row, InspectorUI.SelectionColor);
            ui.PushStyle();
            ui.BackgroundColor(color.Transparent);
            ui.TextColor(InspectorUI.MutedColor);
            InspectorUI.RelayButton(ui, this, "expand:" + id, open ? "v" : ">", 26f);
            ui.PopStyle();
            LeftLabel(InspectorUI.RelayButton(ui, this, "user:" + id, SessionPermissionsPanel.DisplayName(user), 0f));
            bool you = ReferenceEquals(user, viewer);
            LocaleText tags = user.IsHost ? (you ? HostAndYouTag : HostTag) : you ? YouTag : LocaleText.Empty;
            if (!tags.IsEmpty)
            {
                ui.PushStyle();
                ui.MinWidth(80f);
                ui.PreferredWidth(80f);
                ui.FlexibleWidth(0f);
                var tagText = ui.Text(in tags, InspectorUI.FontSize - 2f, InspectorUI.MutedColor);
                InspectorUI.FillParent(tagText.RectTransform!);
                tagText.HorizontalAlignment.Value = TextHorizontalAlignment.Right;
                tagText.VerticalAlignment.Value = TextVerticalAlignment.Middle;
                ui.PopStyle();
            }
            if (!open)
                continue;
            ChildRow(container, "user:" + id, RecordRow, picked && ViewGroup.Value == View.User);
            ChildRow(container, "comps:" + id, ComponentsRow(user.ComponentCount), picked && ViewGroup.Value == View.Components);
            foreach (var group in SortedGroups(user))
            {
                bool on = picked && ViewGroup.Value == View.Streams && ViewStreamGroup.Value == group.GroupIndex;
                ChildRow(container, "streams:" + id + ":" + group.GroupIndex.ToString(CultureInfo.InvariantCulture),
                    StreamsRow(GroupName(group), group.StreamCount), on);
            }
        }
    }

    private void ChildRow(Slot container, string action, in LocaleText label, bool on)
    {
        var row = InspectorUI.FixedRow(container, "Part", InspectorUI.RowHeight - 4f, out var ui, Slot);
        row.GetComponent<HorizontalLayout>()!.PaddingLeft.Value = ChildIndent;
        if (on)
            Tint(row, InspectorUI.SelectionColor);
        ui.PushStyle();
        ui.FontSize(InspectorUI.FontSize - 1f);
        LeftLabel(InspectorUI.RelayButton(ui, this, action, label, 0f));
        ui.PopStyle();
    }

    private static void Tint(Slot row, color tint)
    {
        var image = row.AttachComponent<Image>();
        image.Tint.Value = tint;
        image.CornerRadius.Value = DashTheme.RadiusControl;
    }

    private static void LeftLabel(Button button)
    {
        if (button.Slot.GetComponentInChildren<Text>() is { } text)
        {
            text.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
            text.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        }
    }

    private static List<StreamGroup> SortedGroups(User user)
    {
        var groups = new List<StreamGroup>();
        if (user.StreamGroupManager == null)
            return groups;
        foreach (var group in user.StreamGroupManager.Groups)
        {
            if (group.StreamCount > 0)
                groups.Add(group);
        }
        groups.Sort((a, b) => a.GroupIndex.CompareTo(b.GroupIndex));
        return groups;
    }

    // group names only exist on the machine that named them, elsewhere it's the number
    private static string GroupName(StreamGroup group)
        => group.Manager?.GetGroupName(group.GroupIndex) ?? "Group " + group.GroupIndex.ToString(CultureInfo.InvariantCulture);

    private void RebuildDetail()
    {
        var container = _detailContent.Target;
        if (container == null || container.IsDestroyed)
            return;
        container.DestroyChildren();
        var user = ViewUser.Target;
        WatchUser(user);
        LocaleText title;
        if (user == null)
        {
            title = Pick;
        }
        else
        {
            string who = SessionPermissionsPanel.DisplayName(user);
            string id = user.ReferenceID.ToString();
            title = ViewGroup.Value switch
            {
                View.Components => HeaderComponents(who, id, user.ComponentCount),
                View.Streams => HeaderStreams(who, id, GroupOf(user) is { } group ? GroupName(group) : "?", GroupOf(user)?.StreamCount ?? 0),
                _ => Header(who, id),
            };
        }
        if (_detailTitle.Target is { IsDestroyed: false } text)
            LocaleTextRegistry.Bind(text, in title);
        if (user == null)
            return;

        BuildConsentRows(container, user);
        switch (ViewGroup.Value)
        {
            case View.User:
                BuildMembers(container, user, user);
                break;
            case View.Components:
                if (user.ComponentCount == 0)
                    NoteRow(container, NoComponents);
                foreach (var component in user.Components)
                {
                    if (component == null || component.IsDestroyed)
                        continue;
                    SectionRow(container, SyncMemberEditorBuilder.NiceTypeName(component.GetType()));
                    BuildMembers(container, component, user);
                }
                break;
            case View.Streams:
                var streams = GroupOf(user)?.Streams;
                if (streams == null || streams.Count == 0)
                    NoteRow(container, NoStreams);
                else
                {
                    foreach (var each in new List<IStream>(streams))
                    {
                        if (each is not Stream stream || stream.IsDestroyed)
                            continue;
                        string name = string.IsNullOrEmpty(stream.Name) ? stream.ReferenceID.ToString() : stream.Name;
                        SectionRow(container, SyncMemberEditorBuilder.NiceTypeName(stream.GetType()) + " · " + name);
                        BuildMembers(container, stream, user);
                    }
                }
                break;
        }
    }

    private StreamGroup? GroupOf(User user) => user.StreamGroupManager?.GetGroup(ViewStreamGroup.Value);

    private void BuildMembers(Slot container, Worker owner, User person)
    {
        for (int i = 0; i < owner.SyncMemberCount; i++)
        {
            var fieldInfo = owner.GetSyncMemberFieldInfo(i);
            if (fieldInfo?.GetCustomAttribute<HideInInspectorAttribute>() != null)
                continue;
            var member = owner.GetSyncMember(i);
            if (member == null || member is UserStreamStorage || member is ReplicatedComponentCollection<UserComponent>)
                continue;
            int before = container.ChildCount;
            SyncMemberEditorBuilder.Build(member, owner.GetSyncMemberName(i), fieldInfo, container, Slot);
            if (LockTip(member, owner, person) is not { } tip)
                continue;
            var rows = container.Children;
            for (int row = before; row < rows.Count; row++)
                Lock(rows[row], tip);
        }
    }

    // why the opener can't change this, null if they can
    // a press gets checked again for the presser, by the editor on their machine and by the gate
    private string? LockTip(ISyncMember member, Worker owner, User person)
    {
        // identity not behaviour, fields the account or host set are only set there, consent or not
        if (member is ConflictingSyncElement { IsHostOnly: true })
            return AccountTip.Resolve();
        var viewer = Viewer;
        if (ReferenceEquals(person, viewer))
            return null;
        string name = SessionPermissionsPanel.DisplayName(person);
        bool yes = viewer != null && SessionEditConsent.Allows(person, viewer);
        if (owner is User or Stream || member is ConflictingSyncElement { IsOwnUserOnly: true })
            return yes ? OwnMachineTip(name).Resolve() : EditConsentLocale.ReadOnlyTip(name).Resolve();
        return UserPartProtectionRule.Refusal(owner, viewer) == null ? null : EditConsentLocale.ReadOnlyTip(name).Resolve();
    }

    // rows rebuild whenever consent is given or withdrawn, so a lock never needs removing
    private static void Lock(Slot row, string tip)
    {
        foreach (var element in row.GetComponentsInChildren<InteractionElement>())
        {
            element.Interactable.Value = false;
            element.Tip.Value = tip;
            foreach (var driver in element.Slot.GetComponentsInChildren<ColorDriver>())
            {
                if (driver.Interaction.Target is { } owner && !ReferenceEquals(owner, element))
                    continue;
                var normal = driver.NormalColor.Value;
                if (!driver.DisabledColor.IsDriven)
                    driver.DisabledColor.Value = color.Lerp(normal, InspectorUI.PaneColor, 0.6f) with { a = normal.a };
            }
        }
        foreach (var text in row.GetComponentsInChildren<Text>())
        {
            if (!text.Color.IsDriven)
                text.Color.Value = color.Lerp(text.Color.Value, InspectorUI.PaneColor, 0.55f) with { a = text.Color.Value.a };
        }
    }

    private void BuildConsentRows(Slot container, User person)
    {
        var viewer = Viewer;
        if (viewer == null || ReferenceEquals(person, viewer))
            return;
        string name = SessionPermissionsPanel.DisplayName(person);
        var state = SessionEditConsent.StateOf(viewer, person);
        long left = SessionEditConsent.SecondsLeft(viewer, person);
        color tint = InspectorUI.MutedColor;
        LocaleText line;
        if (state == EditAskState.Granted)
        {
            line = EditConsentLocale.InspectorGranted(name);
            tint = DashTheme.Positive;
        }
        else
        {
            line = state switch
            {
                EditAskState.Pending => EditConsentLocale.InspectorPending(name),
                EditAskState.Denied => EditConsentLocale.InspectorDenied(name, EditConsentLocale.Clock(left)),
                EditAskState.Waiting => EditConsentLocale.InspectorWaiting(name, EditConsentLocale.Clock(left)),
                _ => EditConsentLocale.InspectorLocked(name),
            };
            if (state == EditAskState.Denied)
                tint = DashTheme.Warning;
        }
        NoteRow(container, line, tint, "Consent");
        if (state == EditAskState.None)
        {
            InspectorUI.FixedRow(container, "ConsentAsk", InspectorUI.RowHeight, out var askUi, Slot);
            InspectorUI.RelayButton(askUi, this, "askedit", EditConsentLocale.InspectorAsk(name), 0f);
        }
        // a refusal or wait can expire without either record changing, recheck then
        if (left > 0)
            World?.RunInSeconds(left + 1, () =>
            {
                if (IsDestroyed || !ReferenceEquals(ViewUser.Target, person))
                    return;
                _detailDirty = true;
                MarkChangeDirty();
            });
    }

    // row height is synced so it goes by the English, with room for a translation running a third longer
    private void NoteRow(Slot container, in LocaleText words, color? tint = null, string name = "Note")
    {
        bool tall = LocaleManager.ResolveEnglish(in words).Length > 54;
        InspectorUI.FixedRow(container, name, InspectorUI.RowHeight * (tall ? 2f : 1f), out var ui, Slot);
        ui.PushStyle();
        ui.FlexibleWidth(1f);
        var text = ui.Text(in words, InspectorUI.FontSize, tint ?? InspectorUI.MutedColor);
        InspectorUI.FillParent(text.RectTransform!);
        text.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        text.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        ui.PopStyle();
    }

    private void SectionRow(Slot container, string label)
    {
        var header = InspectorUI.FixedRow(container, "Section", InspectorUI.RowHeight + 4f, out var ui, Slot);
        Tint(header, InspectorUI.HeaderColor);
        ui.PushStyle();
        ui.FlexibleWidth(1f);
        var text = ui.Text(label, InspectorUI.FontSize + 1f, InspectorUI.TextColor);
        InspectorUI.FillParent(text.RectTransform!);
        text.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        text.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        ui.PopStyle();
    }

    public void HandleInspectorAction(string argument)
    {
        if (argument == "askedit")
        {
            if (World != null && ViewUser.Target is { IsDestroyed: false } person)
                SessionEditConsent.Ask(World, person);
            return;
        }
        int colon = argument.IndexOf(':');
        if (colon < 0)
            return;
        string verb = argument[..colon];
        string rest = argument[(colon + 1)..];
        string? group = null;
        int second = rest.IndexOf(':');
        if (second >= 0)
        {
            group = rest[(second + 1)..];
            rest = rest[..second];
        }
        if (UserById(rest) is not { } user)
            return;
        switch (verb)
        {
            case "expand":
                ToggleExpanded(user);
                return;
            case "user":
                Show(user, View.User, 0);
                return;
            case "comps":
                Show(user, View.Components, 0);
                return;
            case "streams" when ushort.TryParse(group, NumberStyles.None, CultureInfo.InvariantCulture, out ushort index):
                Show(user, View.Streams, index);
                return;
        }
    }

    private void Show(User user, View view, ushort group)
    {
        if (!ReferenceEquals(ViewUser.Target, user))
            ViewUser.Target = user;
        if (ViewGroup.Value != view)
            ViewGroup.Value = view;
        if (ViewStreamGroup.Value != group)
            ViewStreamGroup.Value = group;
        if (!IsExpanded(user))
            ExpandedUsers.Add(user.ReferenceID.RawValue);
    }

    private void ToggleExpanded(User user)
    {
        ulong id = user.ReferenceID.RawValue;
        for (int i = 0; i < ExpandedUsers.Count; i++)
        {
            if (ExpandedUsers[i] == id)
            {
                ExpandedUsers.RemoveAt(i);
                return;
            }
        }
        ExpandedUsers.Add(id);
    }
}
