// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Components.Scripting;
using Lumora.Core.Components.UI;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Networking.Session;
using Lumora.Core.Phos;
using Lumora.Core.Physics;
using Lumora.Core.Security;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components;

// list on the authority then recheck permissions on the pressers machine
// exclude bodies and avatars even when owned by the presser - xlinka
[ComponentCategory("Utility/Inspectors")]
public sealed class ColliderWizard : Component, IInspectorActionHandler, IInspectorActionContextHandler
{
    public enum View { Colliders, Meshes }

    public enum Kind { Any, Box, Sphere, Capsule, Cylinder, Cone, Mesh, ConvexHull, Triangle }

    public enum TypePick { Any, Passthrough, Static, Trigger, Active, CharacterController }

    public enum Flag { Any, On, Off }

    public enum MeshSort { Triangles, Vertices, Name }

    public const float PanelWidth = 1100f;
    public const float PanelHeight = 1300f;
    public const int PageSize = 50;
    // past this many a bulk change asks first, on the presser's own menu
    public const int Handful = 5;

    private const float RowHeight = 30f;
    private const float TopSpacing = 3f;
    private const float JumpWidth = 96f;
    private const float FlashSeconds = 2f;
    private static readonly color FlashColor = new(0.35f, 0.85f, 1f, 1f);
    private static readonly float[] ConfirmFill = { 0.30f, 0.26f, 0.62f, 0.94f };
    private static readonly float[] RemoveFill = { 0.48f, 0.15f, 0.18f, 0.92f };

    public readonly SyncRef<Slot> Root;
    public readonly Sync<View> Showing;
    public readonly Sync<Kind> KindFilter;
    public readonly Sync<TypePick> TypeFilter;
    public readonly Sync<Flag> StopsFilter;
    public readonly Sync<Flag> LasersFilter;
    public readonly Sync<Flag> EnabledFilter;
    public readonly Sync<Flag> ColliderFilter;
    public readonly Sync<MeshSort> Sort;
    public readonly Sync<string> TagFilter;
    public readonly Sync<string> NameFilter;
    public readonly Sync<int> PageIndex;
    public readonly Sync<string> Result;

    private readonly Sync<int> _revision;
    private readonly SyncRef<Slot> _top;
    private readonly SyncRef<Slot> _list;

    private bool _topDirty = true;
    private bool _listDirty = true;
    private bool _recheckArmed;

    private enum Outcome { Changed, Already, Person, NoYes, Sealed, Marked, Driven, Refused, Skinned, NoMesh, Count }

    private struct Hit
    {
        public Component Item;
        public WizardSkip Skip;
        public int Order;
        public int Vertices;
        public int Triangles;
        public Collider? Collider;
    }

    private readonly List<Hit> _hits = new();
    private readonly List<int> _rows = new();
    private readonly Stack<(Slot Slot, WizardUnder Under)> _walk = new();
    private readonly Dictionary<User, int> _waiting = new();
    private readonly int[] _found = new int[(int)Outcome.Count];
    private long _vertices;
    private long _triangles;
    private int _withoutCollider;
    private bool _sealsHere;
    private string? _account;

    public static readonly LocaleText Title = "ColliderWizard.Title".AsLocale("Collider Management");
    private static readonly LocaleText TabColliders = "ColliderWizard.Tab.Colliders".AsLocale("Colliders");
    private static readonly LocaleText TabMeshes = "ColliderWizard.Tab.Meshes".AsLocale("Meshes");
    private static readonly LocaleText ScopeLabel = "ColliderWizard.Scope".AsLocale("Scope");
    private static readonly LocaleText ScopeWorld =
        "ColliderWizard.Scope.World".AsLocale("Looking at the whole world. Drop a slot card on Scope to look under it.");
    private static readonly LocaleText KindLabel = "ColliderWizard.Filter.Kind".AsLocale("Kind");
    private static readonly LocaleText TypeLabel = "ColliderWizard.Filter.Type".AsLocale("Type");
    private static readonly LocaleText StopsLabel = "ColliderWizard.Filter.Stops".AsLocale("Stops people");
    private static readonly LocaleText LasersLabel = "ColliderWizard.Filter.Lasers".AsLocale("Lasers pass through");
    private static readonly LocaleText EnabledLabel = "ColliderWizard.Filter.Enabled".AsLocale("Enabled");
    private static readonly LocaleText HasColliderLabel = "ColliderWizard.Filter.HasCollider".AsLocale("Has a collider");
    private static readonly LocaleText SortLabel = "ColliderWizard.Filter.Sort".AsLocale("Sort by");
    private static readonly LocaleText TagLabel = "ColliderWizard.Filter.Tag".AsLocale("Tag");
    private static readonly LocaleText NameLabel = "ColliderWizard.Filter.Name".AsLocale("Name contains");
    private static readonly LocaleText AnyText = "ColliderWizard.Any".AsLocale("Any");
    private static readonly LocaleText YesText = "ColliderWizard.Yes".AsLocale("Yes");
    private static readonly LocaleText NoText = "ColliderWizard.No".AsLocale("No");
    private static readonly LocaleText ChangeSection = "ColliderWizard.Section.Change".AsLocale("Change everything that matches");
    private static readonly LocaleText StopsOn = "ColliderWizard.Action.StopsOn".AsLocale("Stop people");
    private static readonly LocaleText StopsOff = "ColliderWizard.Action.StopsOff".AsLocale("Let people through");
    private static readonly LocaleText SetTypeLabel = "ColliderWizard.Action.SetType".AsLocale("Set type");
    private static readonly LocaleText LasersHit = "ColliderWizard.Action.LasersHit".AsLocale("Lasers hit");
    private static readonly LocaleText LasersPass = "ColliderWizard.Action.LasersPass".AsLocale("Lasers pass through");
    private static readonly LocaleText EnableLabel = "ColliderWizard.Action.Enable".AsLocale("Enable");
    private static readonly LocaleText DisableLabel = "ColliderWizard.Action.Disable".AsLocale("Disable");
    private static readonly LocaleText RemoveLabel = "ColliderWizard.Action.Remove".AsLocale("Remove");
    private static readonly LocaleText AddWalk = "ColliderWizard.Action.AddWalk".AsLocale("Add mesh colliders people walk through");
    private static readonly LocaleText AddStops = "ColliderWizard.Action.AddStops".AsLocale("Add mesh colliders that stop people");
    private static readonly LocaleText ApplyLabel = "ColliderWizard.Confirm.Apply".AsLocale("Apply");
    private static readonly LocaleText NeedsMenu = "ColliderWizard.NeedsMenu".AsLocale("Nothing changed: this needs your menu to confirm it.");
    private static readonly LocaleText Moved = "ColliderWizard.Moved".AsLocale("Nothing changed: what matches moved while you were asked. Press it again.");
    private static readonly LocaleText NothingHere = "ColliderWizard.List.None".AsLocale("Nothing here matches.");
    private static readonly LocaleText PrevLabel = "ColliderWizard.Prev".AsLocale("Back");
    private static readonly LocaleText NextLabel = "ColliderWizard.Next".AsLocale("More");
    private static readonly LocaleText RescanLabel = "ColliderWizard.Rescan".AsLocale("Look again");
    private static readonly LocaleText WhereColumn = "ColliderWizard.Column.Where".AsLocale("Where");
    private static readonly LocaleText KindColumn = "ColliderWizard.Column.Kind".AsLocale("Kind");
    private static readonly LocaleText TypeColumn = "ColliderWizard.Column.Type".AsLocale("Type");
    private static readonly LocaleText PeopleColumn = "ColliderWizard.Column.People".AsLocale("People");
    private static readonly LocaleText VerticesColumn = "ColliderWizard.Column.Vertices".AsLocale("Vertices");
    private static readonly LocaleText TrianglesColumn = "ColliderWizard.Column.Triangles".AsLocale("Triangles");
    private static readonly LocaleText ColliderColumn = "ColliderWizard.Column.Collider".AsLocale("Collider");
    private static readonly LocaleText Stopped = "ColliderWizard.Stops.Yes".AsLocale("stopped");
    private static readonly LocaleText PassThrough = "ColliderWizard.Stops.No".AsLocale("pass");
    private static readonly LocaleText NoneText = "ColliderWizard.None".AsLocale("none");
    private static readonly LocaleText JumpLabel = "ColliderWizard.Jump".AsLocale("Jump to");

    private static LocaleText ScopeUnder(string path) => "ColliderWizard.Scope.Under".AsLocale("Looking under {0}.", path);

    private static LocaleText ColliderSummary(string matches, string changeable)
        => "ColliderWizard.Summary.Colliders".AsLocale("{0} colliders match, {1} you can change.", matches, changeable);

    private static LocaleText MeshSummary(string matches, string changeable, string bare, string vertices, string triangles)
        => "ColliderWizard.Summary.Meshes".AsLocale("{0} meshes match, {1} you can change, {2} with no collider. {3} vertices and {4} triangles in all.",
            matches, changeable, bare, vertices, triangles);

    private static LocaleText ConfirmColliders(string action, string count)
        => "ColliderWizard.Confirm.Colliders".AsLocale("{0}: {1} colliders?", action, count);

    private static LocaleText ConfirmMeshes(string action, string count)
        => "ColliderWizard.Confirm.Meshes".AsLocale("{0}: {1} meshes?", action, count);

    private static LocaleText SetTo(string type) => "ColliderWizard.Action.SetTo".AsLocale("Set type: {0}", type);

    private static LocaleText UndoStep(string action) => "ColliderWizard.Undo".AsLocale("Colliders: {0}", action);

    private static LocaleText ListColliders(string from, string to, string of)
        => "ColliderWizard.List.Colliders".AsLocale("Colliders {0} to {1} of {2}", from, to, of);

    private static LocaleText ListMeshes(string from, string to, string of)
        => "ColliderWizard.List.Meshes".AsLocale("Meshes {0} to {1} of {2}", from, to, of);

    private static LocaleText Off(string what) => "ColliderWizard.Off".AsLocale("{0} (off)", what);

    private static LocaleText SkinnedMark(string what) => "ColliderWizard.Skinned".AsLocale("{0} (skinned)", what);

    private static LocaleText SkinnedOff(string what) => "ColliderWizard.SkinnedOff".AsLocale("{0} (skinned) (off)", what);

    // a label line goes in as an argument so it still follows each machine's language
    private static LocaleText Labelled(LocaleText label) => "ColliderWizard.Labelled".AsLocale("{0}:", label);

    private static LocaleText ArrowBack(LocaleText label) => "ColliderWizard.Arrow.Back".AsLocale("< {0}", label);

    private static LocaleText ArrowNext(LocaleText label) => "ColliderWizard.Arrow.Next".AsLocale("{0} >", label);

    private static LocaleText SkipText(Outcome outcome, string count) => outcome switch
    {
        Outcome.Person => WizardReach.SkipText(WizardSkip.Person, count),
        Outcome.NoYes => WizardReach.SkipText(WizardSkip.NoYes, count),
        Outcome.Sealed => WizardReach.SkipText(WizardSkip.Sealed, count),
        Outcome.Marked => WizardReach.SkipText(WizardSkip.Marked, count),
        Outcome.Driven => WizardReach.DrivenText(count),
        Outcome.Refused => WizardReach.RefusedText(count),
        Outcome.Skinned => "ColliderWizard.Skip.Skinned".AsLocale("{0} skinned, which can't take a mesh collider", count),
        Outcome.NoMesh => "ColliderWizard.Skip.NoMesh".AsLocale("{0} with nothing drawn to fit", count),
        _ => LocaleText.Plain(count),
    };

    private static LocaleText KindName(Kind kind) => kind switch
    {
        Kind.Box => "ColliderWizard.Kind.Box".AsLocale("Box"),
        Kind.Sphere => "ColliderWizard.Kind.Sphere".AsLocale("Sphere"),
        Kind.Capsule => "ColliderWizard.Kind.Capsule".AsLocale("Capsule"),
        Kind.Cylinder => "ColliderWizard.Kind.Cylinder".AsLocale("Cylinder"),
        Kind.Cone => "ColliderWizard.Kind.Cone".AsLocale("Cone"),
        Kind.Mesh => "ColliderWizard.Kind.Mesh".AsLocale("Mesh"),
        Kind.ConvexHull => "ColliderWizard.Kind.ConvexHull".AsLocale("Convex hull"),
        Kind.Triangle => "ColliderWizard.Kind.Triangle".AsLocale("Triangle"),
        _ => AnyText,
    };

    private static LocaleText TypeName(ColliderType type) => type switch
    {
        ColliderType.Passthrough => "ColliderWizard.Type.NoCollision".AsLocale("No collision"),
        ColliderType.Static => "ColliderWizard.Type.Static".AsLocale("Static"),
        ColliderType.Trigger => "ColliderWizard.Type.Trigger".AsLocale("Trigger"),
        ColliderType.Active => "ColliderWizard.Type.Active".AsLocale("Active"),
        _ => "ColliderWizard.Type.CharacterController".AsLocale("Character controller"),
    };

    private static LocaleText PickName(TypePick pick) => pick == TypePick.Any ? AnyText : TypeName(TypeOf(pick));

    private static LocaleText FlagName(Flag flag) => flag switch
    {
        Flag.On => YesText,
        Flag.Off => NoText,
        _ => AnyText,
    };

    private static LocaleText SortName(MeshSort sort) => sort switch
    {
        MeshSort.Vertices => "ColliderWizard.Sort.Vertices".AsLocale("Most vertices"),
        MeshSort.Name => "ColliderWizard.Sort.Name".AsLocale("Name"),
        _ => "ColliderWizard.Sort.Triangles".AsLocale("Most triangles"),
    };

    public ColliderWizard()
    {
        Root = new SyncRef<Slot>(this);
        Showing = new Sync<View>(this, View.Colliders);
        KindFilter = new Sync<Kind>(this, Kind.Any);
        TypeFilter = new Sync<TypePick>(this, TypePick.Any);
        StopsFilter = new Sync<Flag>(this, Flag.Any);
        LasersFilter = new Sync<Flag>(this, Flag.Any);
        EnabledFilter = new Sync<Flag>(this, Flag.On);
        ColliderFilter = new Sync<Flag>(this, Flag.Any);
        Sort = new Sync<MeshSort>(this, MeshSort.Triangles);
        TagFilter = new Sync<string>(this, string.Empty);
        NameFilter = new Sync<string>(this, string.Empty);
        PageIndex = new Sync<int>(this, 0);
        Result = new Sync<string>(this, string.Empty);
        _revision = new Sync<int>(this, 0);
        _top = new SyncRef<Slot>(this);
        _list = new SyncRef<Slot>(this);
        Root.MarkUiState();
        Showing.MarkUiState();
        KindFilter.MarkUiState();
        TypeFilter.MarkUiState();
        StopsFilter.MarkUiState();
        LasersFilter.MarkUiState();
        EnabledFilter.MarkUiState();
        ColliderFilter.MarkUiState();
        Sort.MarkUiState();
        TagFilter.MarkUiState();
        NameFilter.MarkUiState();
        PageIndex.MarkUiState();
        Result.MarkUiState();
        _revision.MarkUiState();
    }

    // same rule as the inspector, a world locked against edits has nothing here to change
    public static ColliderWizard? Spawn(World world, Slot? root = null)
    {
        if (world?.RootSlot == null || !world.AllowsWorldEditing)
            return null;
        var panelSlot = world.AddSpawnSlot(world.RootSlot, "Collider Management");
        panelSlot.Persistent.Value = false;
        panelSlot.Tag.Value = "Developer";
        InspectorSpawnPose.PlaceInFront(panelSlot, world, InspectorUI.PanelScale);
        var wizard = panelSlot.AttachComponent<ColliderWizard>();
        if (root != null && !root.IsDestroyed && !root.IsRootSlot)
            wizard.Root.Target = root;
        return wizard;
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
        SessionEditConsent.Changed += OnEditConsentChanged;
        UndoManager.Replayed += OnUndoReplayed;
        _topDirty = _listDirty = true;
        MarkChangeDirty();
    }

    public override void OnDestroy()
    {
        SessionEditConsent.Changed -= OnEditConsentChanged;
        UndoManager.Replayed -= OnUndoReplayed;
        base.OnDestroy();
    }

    private void OnEditConsentChanged(World world, User who)
    {
        if (IsDestroyed || !ReferenceEquals(world, World) || World?.IsAuthority != true)
            return;
        _listDirty = true;
        MarkChangeDirty();
    }

    // undo runs on the machine of whoever pressed it, from there the revision tells the authority to build the list again
    private void OnUndoReplayed(UndoManager manager, IUndoBatch batch)
    {
        if (IsDestroyed || !ReferenceEquals(manager.World, World) || !WizardReach.Touches(batch, Scope))
            return;
        Dirty();
    }

    // opener, for what the list shows. the authority builds every row so its own user cant be the test
    private User? Viewer => ItemSeals.BringerOf(Slot) ?? World?.LocalUser;

    private Slot? Scope => Root.Target is { IsDestroyed: false } root ? root : World?.RootSlot;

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
        column.StretchWidth.Value = true;
        column.StretchHeight.Value = false;

        var top = page.AddSlot("Top");
        top.AttachComponent<RectTransform>();
        var topElement = top.AttachComponent<LayoutElement>();
        topElement.MinHeight.Value = 300f;
        topElement.PreferredHeight.Value = 300f;
        var topLayout = top.AttachComponent<VerticalLayout>();
        topLayout.Spacing.Value = TopSpacing;
        topLayout.StretchWidth.Value = true;
        topLayout.StretchHeight.Value = false;
        _top.Target = top;

        var host = page.AddSlot("List");
        host.AttachComponent<RectTransform>();
        var hostElement = host.AttachComponent<LayoutElement>();
        hostElement.FlexibleHeight.Value = 1f;
        hostElement.MinHeight.Value = 300f;
        var scrollUi = new UIBuilder(host);
        InspectorUI.ApplyTheme(scrollUi, Slot);
        var scroll = scrollUi.ScrollRect(out var content, null, InspectorUI.PaneColor);
        scroll.RowsActOnRelease.Value = true;
        InspectorUI.FillParent(scroll.Slot.GetComponent<RectTransform>()!);
        var contentLayout = content.Slot.AttachComponent<VerticalLayout>();
        contentLayout.Spacing.Value = 2f;
        contentLayout.PaddingLeft.Value = 4f;
        contentLayout.PaddingRight.Value = 4f;
        contentLayout.StretchWidth.Value = true;
        contentLayout.StretchHeight.Value = false;
        _list.Target = content.Slot;
    }

    public override void OnChanges()
    {
        base.OnChanges();
        if (World?.IsAuthority != true)
            return;
        using var keep = World.DataModelPermissions?.EnterUiUpkeep(this);
        if (Root.Target is { IsDestroyed: true })
            Root.Target = null!;
        bool layout = Showing.GetWasChangedAndClear() | KindFilter.GetWasChangedAndClear() | TypeFilter.GetWasChangedAndClear()
                      | StopsFilter.GetWasChangedAndClear() | LasersFilter.GetWasChangedAndClear() | EnabledFilter.GetWasChangedAndClear()
                      | ColliderFilter.GetWasChangedAndClear() | Sort.GetWasChangedAndClear();
        bool typed = TagFilter.GetWasChangedAndClear() | NameFilter.GetWasChangedAndClear() | Root.GetWasChangedAndClear();
        bool other = PageIndex.GetWasChangedAndClear() | Result.GetWasChangedAndClear() | _revision.GetWasChangedAndClear();
        if ((layout || typed) && PageIndex.Value != 0)
        {
            PageIndex.Value = 0;
            PageIndex.GetWasChangedAndClear();
        }
        if (layout)
            _topDirty = true;
        if (layout || typed || other)
            _listDirty = true;
        if (_topDirty)
        {
            _topDirty = false;
            RebuildTop();
        }
        if (_listDirty)
        {
            _listDirty = false;
            RebuildList();
        }
    }

    private void Dirty() => _revision.Value++;

    // THE TOP: scope, the two views and the filters of each. only rebuilt when a view or an arrow filter moves
    // so a half typed tag keeps its field through the lists rebuilds

    private static FieldInfo? FieldOf(string name) => typeof(ColliderWizard).GetField(name);

    private void RebuildTop()
    {
        var top = _top.Target;
        if (top == null || top.IsDestroyed)
            return;
        top.DestroyChildren();
        int rows = 0;
        MemberRow(top, Root, ScopeLabel, nameof(Root));
        rows++;
        TabsRow(top);
        rows++;
        if (Showing.Value == View.Colliders)
        {
            CycleRow(top, KindLabel, KindName(KindFilter.Value), "kind");
            CycleRow(top, TypeLabel, PickName(TypeFilter.Value), "type");
            CycleRow(top, StopsLabel, FlagName(StopsFilter.Value), "stops");
            CycleRow(top, LasersLabel, FlagName(LasersFilter.Value), "lasers");
            rows += 4;
        }
        else
        {
            CycleRow(top, HasColliderLabel, FlagName(ColliderFilter.Value), "collider");
            CycleRow(top, SortLabel, SortName(Sort.Value), "sort");
            rows += 2;
        }
        CycleRow(top, EnabledLabel, FlagName(EnabledFilter.Value), "enabled");
        MemberRow(top, TagFilter, TagLabel, nameof(TagFilter));
        MemberRow(top, NameFilter, NameLabel, nameof(NameFilter));
        rows += 3;
        float height = rows * InspectorUI.RowHeight + (rows - 1) * TopSpacing;
        if (top.GetComponent<LayoutElement>() is { } element)
        {
            element.MinHeight.Value = height;
            element.PreferredHeight.Value = height;
        }
    }

    // the member row is built under its English name, then its label is bound so each machine reads its own words
    private void MemberRow(Slot top, Networking.Sync.ISyncMember member, LocaleText label, string field)
    {
        EditorRowBuilder.Build(member, LocaleManager.ResolveEnglish(in label), FieldOf(field), top, Slot);
        var children = top.Children;
        var row = children.Count > 0 ? children[children.Count - 1] : null;
        LocaleTextRegistry.Bind(row?.FindChild("Text", recursive: false)?.GetComponent<Text>(), Labelled(label));
    }

    private void TabsRow(Slot container)
    {
        InspectorUI.FixedRow(container, "Tabs", InspectorUI.RowHeight, out var ui, Slot);
        TabButton(ui, View.Colliders, TabColliders);
        TabButton(ui, View.Meshes, TabMeshes);
    }

    private void TabButton(UIBuilder ui, View view, LocaleText label)
    {
        bool on = Showing.Value == view;
        ui.PushStyle();
        if (on)
            ui.BackgroundColor(InspectorUI.SelectionColor);
        ui.TextColor(on ? InspectorUI.TextColor : InspectorUI.MutedColor);
        InspectorUI.RelayButton(ui, this, view == View.Colliders ? "tab:colliders" : "tab:meshes", label, 0f);
        ui.PopStyle();
    }

    private void CycleRow(Slot container, LocaleText label, LocaleText value, string key)
    {
        InspectorUI.FixedRow(container, key, InspectorUI.RowHeight, out var ui, Slot);
        InspectorUI.MemberLead(ui, Labelled(label));
        ui.PushStyle();
        ui.TextColor(InspectorUI.AccentColor);
        InspectorUI.RelayButton(ui, this, "cycle:" + key + ":-1", "<", 34f);
        ui.PopStyle();
        ui.PushStyle();
        ui.FlexibleWidth(1f);
        var text = ui.Text(in value, InspectorUI.FontSize, InspectorUI.TextColor);
        InspectorUI.FillParent(text.RectTransform!);
        text.HorizontalAlignment.Value = TextHorizontalAlignment.Center;
        text.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        ui.PopStyle();
        ui.PushStyle();
        ui.TextColor(InspectorUI.AccentColor);
        InspectorUI.RelayButton(ui, this, "cycle:" + key + ":1", ">", 34f);
        ui.PopStyle();
    }

    // THE LIST: what matches, what is left alone and why, the bulk changes, then the rows themselves

    private void RebuildList()
    {
        var list = _list.Target;
        if (list == null || list.IsDestroyed || World == null)
            return;
        list.DestroyChildren();
        var scope = Scope;
        if (scope == null)
            return;
        var viewer = Viewer;
        Scan(Showing.Value, scope, viewer);

        NoteRow(list, ReferenceEquals(scope, World.RootSlot) ? ScopeWorld : ScopeUnder(PathOf(scope, null)),
            InspectorUI.MutedColor);
        int changeable = _rows.Count;
        if (Showing.Value == View.Colliders)
            NoteRow(list, ColliderSummary(Number(_hits.Count), Number(changeable)), InspectorUI.TextColor);
        else
            NoteRow(list, MeshSummary(Number(_hits.Count), Number(changeable), Number(_withoutCollider), Number(_vertices), Number(_triangles)),
                InspectorUI.TextColor);
        // the reasons are joined in the builder's words, a list of lines has no one table line
        if (Reasons(_found) is { Length: > 0 } skipped)
            NoteRow(list, WizardReach.LeftAlone(skipped), DashTheme.Warning);
        AskRows(list, viewer);

        InspectorUI.SectionHeader(list, ChangeSection, Slot);
        if (Showing.Value == View.Colliders)
        {
            ButtonRow(list, "Stops", (StopsOn, "do:stops-on", InspectorUI.TextColor), (StopsOff, "do:stops-off", InspectorUI.TextColor));
            TypeRow(list);
            ButtonRow(list, "Lasers", (LasersHit, "do:lasers-hit", InspectorUI.TextColor), (LasersPass, "do:lasers-pass", InspectorUI.TextColor));
            ButtonRow(list, "Switch", (EnableLabel, "do:enable", InspectorUI.TextColor), (DisableLabel, "do:disable", InspectorUI.TextColor),
                (RemoveLabel, "do:remove", InspectorUI.DangerColor));
        }
        else
        {
            ButtonRow(list, "AddWalk", (AddWalk, "do:add-walk", InspectorUI.TextColor));
            ButtonRow(list, "AddStops", (AddStops, "do:add-stops", InspectorUI.TextColor));
        }
        // written in the presser's words on the presser's machine
        if (!string.IsNullOrEmpty(Result.Value))
            NoteRow(list, LocaleText.Plain(Result.Value), InspectorUI.CyanColor, "Result");

        int pages = System.Math.Max(1, (changeable + PageSize - 1) / PageSize);
        if (PageIndex.Value >= pages || PageIndex.Value < 0)
        {
            PageIndex.Value = System.Math.Clamp(PageIndex.Value, 0, pages - 1);
            PageIndex.GetWasChangedAndClear();
        }
        int from = PageIndex.Value * PageSize;
        int to = System.Math.Min(changeable, from + PageSize);
        var heading = changeable == 0
            ? NothingHere
            : Showing.Value == View.Colliders
                ? ListColliders(Number(from + 1), Number(to), Number(changeable))
                : ListMeshes(Number(from + 1), Number(to), Number(changeable));
        InspectorUI.SectionHeader(list, heading, Slot);
        PagingRow(list, from > 0, to < changeable);
        if (changeable == 0)
            return;
        if (Showing.Value == View.Colliders)
        {
            HeaderRow(list, (WhereColumn, 0f), (KindColumn, 120f), (TypeColumn, 170f), (PeopleColumn, 90f), (LocaleText.Empty, JumpWidth));
            for (int i = from; i < to; i++)
                ColliderRow(list, _hits[_rows[i]], scope);
        }
        else
        {
            HeaderRow(list, (WhereColumn, 0f), (VerticesColumn, 110f), (TrianglesColumn, 110f), (ColliderColumn, 120f), (LocaleText.Empty, JumpWidth));
            for (int i = from; i < to; i++)
                MeshRow(list, _hits[_rows[i]], scope);
        }
    }

    private static string Number(long value) => WizardReach.Number(value);

    private static string Reasons(int[] counts)
    {
        var parts = new List<string>();
        for (var outcome = Outcome.Person; outcome < Outcome.Count; outcome++)
        {
            int count = counts[(int)outcome];
            if (count > 0)
                parts.Add(SkipText(outcome, Number(count)).Resolve());
        }
        return string.Join(", ", parts);
    }

    private void AskRows(Slot container, User? viewer)
    {
        long left = WizardReach.AskRows(container, this, _waiting, viewer, Slot);
        // a no or a wait runs out with nothing on either record moving, so look again then
        if (left > 0 && !_recheckArmed && World != null)
        {
            _recheckArmed = true;
            World.RunInSeconds(left + 1, () =>
            {
                _recheckArmed = false;
                if (IsDestroyed)
                    return;
                _listDirty = true;
                MarkChangeDirty();
            });
        }
    }

    private void ButtonRow(Slot container, string name, params (LocaleText Label, string Action, color Tint)[] buttons)
    {
        InspectorUI.FixedRow(container, name, InspectorUI.RowHeight, out var ui, Slot);
        foreach (var (label, action, tint) in buttons)
        {
            ui.PushStyle();
            ui.TextColor(tint);
            InspectorUI.RelayButton(ui, this, action, label, 0f);
            ui.PopStyle();
        }
    }

    private void TypeRow(Slot container)
    {
        InspectorUI.FixedRow(container, "Type", InspectorUI.RowHeight, out var ui, Slot);
        ui.PushStyle();
        ui.MinWidth(150f);
        ui.PreferredWidth(150f);
        ui.FlexibleWidth(0f);
        var label = ui.Text(Labelled(SetTypeLabel), InspectorUI.FontSize, InspectorUI.MutedColor);
        InspectorUI.FillParent(label.RectTransform!);
        label.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        label.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        ui.PopStyle();
        foreach (var type in new[] { ColliderType.Passthrough, ColliderType.Static, ColliderType.Trigger, ColliderType.Active })
            InspectorUI.RelayButton(ui, this, "do:type-" + type, TypeName(type), 0f);
    }

    private void PagingRow(Slot container, bool back, bool more)
    {
        InspectorUI.FixedRow(container, "Paging", InspectorUI.RowHeight, out var ui, Slot);
        ui.PushStyle();
        ui.TextColor(back ? InspectorUI.TextColor : InspectorUI.MutedColor);
        InspectorUI.RelayButton(ui, this, "page:-1", ArrowBack(PrevLabel), 0f);
        ui.PopStyle();
        InspectorUI.RelayButton(ui, this, "rescan", RescanLabel, 0f);
        ui.PushStyle();
        ui.TextColor(more ? InspectorUI.TextColor : InspectorUI.MutedColor);
        InspectorUI.RelayButton(ui, this, "page:1", ArrowNext(NextLabel), 0f);
        ui.PopStyle();
    }

    private void HeaderRow(Slot container, params (LocaleText Label, float Width)[] columns)
    {
        InspectorUI.FixedRow(container, "Columns", RowHeight, out var ui, Slot);
        foreach (var (label, width) in columns)
            Cell(ui, label, width, InspectorUI.CyanColor);
    }

    private void ColliderRow(Slot container, in Hit hit, Slot scope)
    {
        var collider = (Collider)hit.Item;
        bool on = collider.Enabled.Value && collider.Slot.IsActive;
        InspectorUI.FixedRow(container, "Row", RowHeight, out var ui, Slot);
        string where = PathOf(collider.Slot, scope);
        Cell(ui, on ? LocaleText.Plain(where) : Off(where), 0f, on ? InspectorUI.TextColor : InspectorUI.MutedColor);
        Cell(ui, KindName(KindOf(collider)), 120f, InspectorUI.MutedColor);
        Cell(ui, TypeName(collider.Type.Value), 170f, InspectorUI.MutedColor);
        Cell(ui, collider.CharacterSolid.Value ? Stopped : PassThrough, 90f, InspectorUI.MutedColor);
        JumpButton(ui, collider);
    }

    private void MeshRow(Slot container, in Hit hit, Slot scope)
    {
        var renderer = hit.Item;
        bool on = renderer.Enabled.Value && renderer.Slot.IsActive;
        InspectorUI.FixedRow(container, "Row", RowHeight, out var ui, Slot);
        string where = PathOf(renderer.Slot, scope);
        bool skinned = renderer is SkinnedMeshRenderer;
        var place = on ? (skinned ? SkinnedMark(where) : LocaleText.Plain(where)) : (skinned ? SkinnedOff(where) : Off(where));
        Cell(ui, place, 0f, on ? InspectorUI.TextColor : InspectorUI.MutedColor);
        Cell(ui, Number(hit.Vertices), 110f, InspectorUI.MutedColor);
        Cell(ui, Number(hit.Triangles), 110f, InspectorUI.MutedColor);
        Cell(ui, hit.Collider != null ? KindName(KindOf(hit.Collider)) : NoneText, 120f,
            hit.Collider != null ? InspectorUI.MutedColor : DashTheme.Warning);
        JumpButton(ui, renderer);
    }

    private void JumpButton(UIBuilder ui, Component target)
    {
        ui.PushStyle();
        ui.TextColor(InspectorUI.AccentColor);
        InspectorUI.RelayButton(ui, this, "jump:" + target.ReferenceID.RawValue.ToString(CultureInfo.InvariantCulture), JumpLabel, JumpWidth);
        ui.PopStyle();
    }

    private static void Cell(UIBuilder ui, in LocaleText words, float width, color tint)
    {
        ui.PushStyle();
        if (width > 0f)
        {
            ui.MinWidth(width);
            ui.PreferredWidth(width);
            ui.FlexibleWidth(0f);
        }
        else
        {
            ui.FlexibleWidth(1f);
        }
        var text = ui.Text(in words, InspectorUI.FontSize - 2f, tint);
        InspectorUI.FillParent(text.RectTransform!);
        text.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        text.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        text.ClipToRect.Value = true;
        text.Ellipsis.Value = true;
        ui.PopStyle();
    }

    // row height is synced so it goes by the English, with room for a translation running a third longer
    private void NoteRow(Slot container, in LocaleText words, color tint, string name = "Note")
    {
        int english = LocaleManager.ResolveEnglish(in words).Length;
        float lines = System.Math.Clamp((english * 4 / 3 + 89) / 90, 1, 4);
        InspectorUI.FixedRow(container, name, InspectorUI.RowHeight * lines, out var ui, Slot);
        ui.PushStyle();
        ui.FlexibleWidth(1f);
        var text = ui.Text(in words, InspectorUI.FontSize - 1f, tint);
        InspectorUI.FillParent(text.RectTransform!);
        text.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        text.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        ui.PopStyle();
    }

    private static string PathOf(Slot slot, Slot? scope)
    {
        var parts = new List<string>(4);
        bool cut = false;
        for (var at = slot; at != null && !ReferenceEquals(at, scope) && !at.IsRootSlot; at = at.Parent)
        {
            if (parts.Count == 3)
            {
                cut = true;
                break;
            }
            parts.Add(at.Name.Value ?? string.Empty);
        }
        if (parts.Count == 0)
            return slot.Name.Value ?? string.Empty;
        parts.Reverse();
        var path = string.Join("/", parts);
        return cut ? ".../" + path : path;
    }

    // THE SCAN, run by the authority for the list and by a pressers machine for a change
    // one walk down from the scope carrying what each slot is under, climbing every ancestor per item is most of the
    // bloody cost on 40k renderers -xlinka

    private void Scan(View view, Slot scope, User? viewer)
    {
        _hits.Clear();
        _rows.Clear();
        _waiting.Clear();
        Array.Clear(_found);
        _vertices = 0;
        _triangles = 0;
        _withoutCollider = 0;
        _sealsHere = ItemSeals.CountIn(World) > 0;
        _account = ItemSeals.AccountOf(viewer);
        string tag = (TagFilter.Value ?? string.Empty).Trim();
        string name = (NameFilter.Value ?? string.Empty).Trim();
        bool meshes = view == View.Meshes;
        if (WizardReach.Hidden(scope))
            return;

        _walk.Clear();
        _walk.Push((scope, WizardReach.Above(scope)));
        while (_walk.Count > 0)
        {
            var (slot, under) = _walk.Pop();
            if (slot.IsDestroyed || slot.IsLocalElement || (slot.IsPanel && !slot.Persistent.Value) || UndoGraveyard.IsGraveyard(slot))
                continue;
            var components = slot.Components;
            Collider? collider = null;
            bool wanted = false;
            for (int i = 0; i < components.Count; i++)
            {
                var component = components[i];
                if (component.IsDestroyed)
                    continue;
                // a collider or a renderer is never what puts a slot under anything so those skip the rules checks
                if (component is Collider found)
                {
                    collider ??= found;
                    wanted |= !meshes;
                }
                else if (component is MeshRenderer or SkinnedMeshRenderer)
                {
                    wanted |= meshes;
                }
                else
                {
                    under = WizardReach.With(under, component);
                }
            }
            if (wanted && Named(slot, tag, name))
            {
                for (int i = 0; i < components.Count; i++)
                {
                    var component = components[i];
                    if (component.IsDestroyed)
                        continue;
                    if (meshes && component is MeshRenderer or SkinnedMeshRenderer)
                        AddMesh(component, slot, under, collider, viewer);
                    else if (!meshes && component is Collider found)
                        AddCollider(found, slot, under, viewer);
                }
            }
            var below = WizardReach.Below(slot, under);
            var children = slot.Children;
            for (int i = children.Count - 1; i >= 0; i--)
                _walk.Push((children[i], below));
        }
        _walk.Clear();
        if (!meshes)
            return;

        var sort = Sort.Value;
        _hits.Sort((a, b) =>
        {
            int order = sort switch
            {
                MeshSort.Vertices => b.Vertices.CompareTo(a.Vertices),
                MeshSort.Name => string.Compare(a.Item.Slot.Name.Value, b.Item.Slot.Name.Value, StringComparison.OrdinalIgnoreCase),
                _ => b.Triangles.CompareTo(a.Triangles),
            };
            return order != 0 ? order : a.Order.CompareTo(b.Order);
        });
        _rows.Clear();
        for (int i = 0; i < _hits.Count; i++)
        {
            if (_hits[i].Skip == WizardSkip.None)
                _rows.Add(i);
        }
    }

    private void AddCollider(Collider collider, Slot slot, WizardUnder under, User? viewer)
    {
        if (!Passes(EnabledFilter.Value, collider.Enabled.Value && slot.IsActive)
            || (KindFilter.Value != Kind.Any && KindOf(collider) != KindFilter.Value)
            || (TypeFilter.Value != TypePick.Any && collider.Type.Value != TypeOf(TypeFilter.Value))
            || !Passes(StopsFilter.Value, collider.CharacterSolid.Value)
            || !Passes(LasersFilter.Value, collider.SkipRaycasts.Value))
            return;
        Add(new Hit { Item = collider }, slot, under, viewer);
    }

    // a Canvas's meshes are its own drawing, not geometry anyone made
    private void AddMesh(Component renderer, Slot slot, WizardUnder under, Collider? collider, User? viewer)
    {
        if ((under & WizardUnder.Canvas) != 0
            || !Passes(EnabledFilter.Value, renderer.Enabled.Value && slot.IsActive)
            || !Passes(ColliderFilter.Value, collider != null))
            return;
        var geometry = MeshSource.Geometry(renderer);
        var hit = new Hit
        {
            Item = renderer,
            Collider = collider,
            Vertices = geometry?.VertexCount ?? 0,
            Triangles = TrianglesOf(geometry),
        };
        _vertices += hit.Vertices;
        _triangles += hit.Triangles;
        if (collider == null)
            _withoutCollider++;
        Add(hit, slot, under, viewer);
    }

    private void Add(Hit hit, Slot slot, WizardUnder under, User? viewer)
    {
        hit.Skip = WizardReach.Judge(slot, under, viewer, _sealsHere, _account, out var person);
        hit.Order = _hits.Count;
        switch (hit.Skip)
        {
            case WizardSkip.None:
                _rows.Add(_hits.Count);
                break;
            case WizardSkip.NoYes when person != null:
                _waiting[person] = _waiting.TryGetValue(person, out int held) ? held + 1 : 1;
                break;
        }
        if (hit.Skip != WizardSkip.None)
            _found[(int)OutcomeOf(hit.Skip)]++;
        _hits.Add(hit);
    }

    private static Outcome OutcomeOf(WizardSkip skip) => skip switch
    {
        WizardSkip.Person => Outcome.Person,
        WizardSkip.NoYes => Outcome.NoYes,
        WizardSkip.Sealed => Outcome.Sealed,
        _ => Outcome.Marked,
    };

    private static int TrianglesOf(PhosMesh? mesh)
    {
        if (mesh == null)
            return 0;
        int total = 0;
        foreach (var submesh in mesh.Submeshes)
        {
            if (submesh is PhosTriangleSubmesh)
                total += submesh.Count;
        }
        return total;
    }

    private static bool Passes(Flag flag, bool value) => flag switch
    {
        Flag.On => value,
        Flag.Off => !value,
        _ => true,
    };

    private static bool Named(Slot slot, string tag, string name)
        => (tag.Length == 0 || string.Equals((slot.Tag.Value ?? string.Empty).Trim(), tag, StringComparison.OrdinalIgnoreCase))
           && (name.Length == 0 || (slot.Name.Value ?? string.Empty).Contains(name, StringComparison.OrdinalIgnoreCase));

    private static Kind KindOf(Collider collider) => collider switch
    {
        BoxCollider => Kind.Box,
        SphereCollider => Kind.Sphere,
        CapsuleCollider => Kind.Capsule,
        CylinderCollider => Kind.Cylinder,
        ConeCollider => Kind.Cone,
        MeshCollider => Kind.Mesh,
        ConvexHullCollider => Kind.ConvexHull,
        TriangleCollider => Kind.Triangle,
        _ => Kind.Any,
    };

    private static ColliderType TypeOf(TypePick pick) => pick switch
    {
        TypePick.Passthrough => ColliderType.Passthrough,
        TypePick.Static => ColliderType.Static,
        TypePick.Trigger => ColliderType.Trigger,
        TypePick.Active => ColliderType.Active,
        _ => ColliderType.CharacterOnly,
    };

    // PRESSES

    private static bool IsBulk(string argument) => argument.StartsWith("do:", StringComparison.Ordinal);

    private static bool IsMeshAction(string argument) => argument.StartsWith("do:add-", StringComparison.Ordinal);

    public void HandleInspectorAction(string argument, UIInteractionContext context)
    {
        if (!IsBulk(argument))
        {
            HandleInspectorAction(argument);
            return;
        }
        var world = World;
        if (world == null || IsDestroyed)
            return;
        int changing = Plan(argument);
        if (changing <= Handful)
        {
            Run(argument, changing);
            return;
        }
        var actor = context.Actor ?? world.LocalUser;
        var menu = ContextMenuSystem.Of(actor?.Root?.Slot);
        if (menu == null || !ReferenceEquals(actor, world.LocalUser))
        {
            Result.Value = NeedsMenu.Resolve();
            return;
        }
        if (menu.IsShown)
            menu.Close();
        string confirmed = argument;
        string title = IsMeshAction(argument)
            ? ConfirmMeshes(ActionLabel(argument), Number(changing)).Resolve()
            : ConfirmColliders(ActionLabel(argument), Number(changing)).Resolve();
        menu.OpenConfirm(title, argument == "do:remove" ? RemoveLabel.Resolve() : ApplyLabel.Resolve(),
            argument == "do:remove" ? RemoveFill : ConfirmFill,
            () =>
            {
                if (!IsDestroyed)
                    Run(confirmed, changing);
            }, MemberActionsRelay.BuildMenuContext(this, actor),
            RingColour.WizardApply, argument == "do:remove" ? "trash" : "check", destructive: argument == "do:remove");
    }

    public void HandleInspectorAction(string argument)
    {
        if (string.IsNullOrEmpty(argument) || World == null)
            return;
        if (IsBulk(argument))
        {
            HandleInspectorAction(argument, default);
            return;
        }
        int colon = argument.IndexOf(':');
        string verb = colon < 0 ? argument : argument[..colon];
        string rest = colon < 0 ? string.Empty : argument[(colon + 1)..];
        switch (verb)
        {
            case "tab":
                Showing.Value = rest == "meshes" ? View.Meshes : View.Colliders;
                return;
            case "cycle":
                Cycle(rest);
                return;
            case "page":
                if (int.TryParse(rest, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int step))
                    PageIndex.Value = System.Math.Max(0, PageIndex.Value + step);
                return;
            case "rescan":
                Dirty();
                return;
            case "jump":
                if (ulong.TryParse(rest, NumberStyles.None, CultureInfo.InvariantCulture, out ulong id))
                    JumpTo(id);
                return;
            case "ask":
                WizardReach.Ask(World, rest);
                return;
        }
    }

    private void Cycle(string rest)
    {
        int colon = rest.IndexOf(':');
        if (colon < 0 || !int.TryParse(rest[(colon + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int step))
            return;
        switch (rest[..colon])
        {
            case "kind": KindFilter.Value = Step(KindFilter.Value, step); break;
            case "type": TypeFilter.Value = Step(TypeFilter.Value, step); break;
            case "stops": StopsFilter.Value = Step(StopsFilter.Value, step); break;
            case "lasers": LasersFilter.Value = Step(LasersFilter.Value, step); break;
            case "enabled": EnabledFilter.Value = Step(EnabledFilter.Value, step); break;
            case "collider": ColliderFilter.Value = Step(ColliderFilter.Value, step); break;
            case "sort": Sort.Value = Step(Sort.Value, step); break;
        }
    }

    private static T Step<T>(T value, int step) where T : struct, Enum
    {
        var values = Enum.GetValues<T>();
        int index = Array.IndexOf(values, value);
        return values[((index + step) % values.Length + values.Length) % values.Length];
    }

    private static string ActionLabel(string action)
    {
        if (action.StartsWith("do:type-", StringComparison.Ordinal) && TryType(action, out var type))
            return SetTo(TypeName(type).Resolve()).Resolve();
        return action switch
        {
            "do:stops-on" => StopsOn.Resolve(),
            "do:stops-off" => StopsOff.Resolve(),
            "do:lasers-hit" => LasersHit.Resolve(),
            "do:lasers-pass" => LasersPass.Resolve(),
            "do:enable" => EnableLabel.Resolve(),
            "do:disable" => DisableLabel.Resolve(),
            "do:remove" => RemoveLabel.Resolve(),
            "do:add-walk" => AddWalk.Resolve(),
            "do:add-stops" => AddStops.Resolve(),
            _ => action,
        };
    }

    // a character controller collider wants a controller on its slot to own it so its not a bulk choice
    private static bool TryType(string action, out ColliderType type)
        => Enum.TryParse(action["do:type-".Length..], out type) && type != ColliderType.CharacterOnly;

    // how many the change would really change, judged here for the presser
    private int Plan(string action)
    {
        var scope = Scope;
        if (scope == null)
            return 0;
        Scan(IsMeshAction(action) ? View.Meshes : View.Colliders, scope, World?.LocalUser);
        int changing = 0;
        foreach (int row in _rows)
        {
            if (Act(_hits[row], action, apply: false, null, default) == Outcome.Changed)
                changing++;
        }
        return changing;
    }

    private void Run(string action, int confirmed)
    {
        var world = World;
        var scope = Scope;
        if (world == null || scope == null || IsDestroyed)
            return;
        if (Plan(action) != confirmed)
        {
            Result.Value = Moved.Resolve();
            return;
        }
        var counts = (int[])_found.Clone();
        string label = ActionLabel(action);
        var step = UndoStep(label);
        var undo = UndoManager.ForLocalUser(world);
        using (undo != null ? undo.BeginBatch(step) : default)
        {
            foreach (int row in _rows)
                counts[(int)Act(_hits[row], action, apply: true, undo, step)]++;
        }
        string line = WizardReach.Done(label, Number(counts[(int)Outcome.Changed])).Resolve();
        if (counts[(int)Outcome.Already] > 0)
            line += ", " + WizardReach.AlreadyWere(Number(counts[(int)Outcome.Already])).Resolve();
        line += ".";
        if (Reasons(counts) is { Length: > 0 } skipped)
            line += " " + WizardReach.LeftAlone(skipped).Resolve();
        Result.Value = line;
        Dirty();
    }

    private Outcome Act(in Hit hit, string action, bool apply, UndoManager? undo, LocaleText step)
    {
        if (IsMeshAction(action))
        {
            if (hit.Item is not MeshRenderer renderer)
                return Outcome.Skinned;
            if (hit.Collider is { IsDestroyed: false })
                return Outcome.Already;
            if (!MeshColliders.CanTake(renderer))
                return Outcome.NoMesh;
            if (!apply)
                return Outcome.Changed;
            if (!MeshColliders.Fit(renderer, action == "do:add-stops", step, out var made))
                return Outcome.Refused;
            undo?.Record(made);
            return Outcome.Changed;
        }

        if (hit.Item is not Collider { IsDestroyed: false } collider)
            return Outcome.Refused;
        if (action.StartsWith("do:type-", StringComparison.Ordinal))
            return TryType(action, out var type) ? Set(collider.Type, type, apply, undo, step) : Outcome.Refused;
        return action switch
        {
            "do:stops-on" => Set(collider.CharacterSolid, true, apply, undo, step),
            "do:stops-off" => Set(collider.CharacterSolid, false, apply, undo, step),
            "do:lasers-pass" => Set(collider.SkipRaycasts, true, apply, undo, step),
            "do:lasers-hit" => Set(collider.SkipRaycasts, false, apply, undo, step),
            "do:enable" => Set(collider.Enabled, true, apply, undo, step),
            "do:disable" => Set(collider.Enabled, false, apply, undo, step),
            "do:remove" => Remove(collider, apply, undo),
            _ => Outcome.Refused,
        };
    }

    private static Outcome Set<T>(Sync<T> field, T value, bool apply, UndoManager? undo, LocaleText step)
        => WizardReach.Set(field, value, apply, undo, step) switch
        {
            WizardWrite.Changed => Outcome.Changed,
            WizardWrite.Already => Outcome.Already,
            WizardWrite.Driven => Outcome.Driven,
            _ => Outcome.Refused,
        };

    private static Outcome Remove(Collider collider, bool apply, UndoManager? undo)
    {
        if (!apply)
            return Outcome.Changed;
        try
        {
            var batch = ComponentExistenceUndoBatch.CreateDestroy(collider);
            if (batch != null)
                undo?.Record(batch);
            else if (!collider.IsDestroyed)
                collider.Destroy();
        }
        catch (UnauthorizedAccessException ex)
        {
            LumoraLogger.Warn($"ColliderWizard: refused: {ex.Message}");
            return Outcome.Refused;
        }
        return collider.IsDestroyed ? Outcome.Changed : Outcome.Refused;
    }

    // JUMP: through the character controller like the inspectors, to the near side of the thing, then a short flash

    private void JumpTo(ulong id)
    {
        var world = World;
        if (world?.ReferenceController?.GetObjectOrNull(new RefID(id)) is not Component { IsDestroyed: false, Slot: { IsDestroyed: false } slot } item)
            return;
        var root = world.LocalUser?.Root;
        if (root?.Slot == null || root.Slot.IsDestroyed)
            return;

        var bounds = item is Collider collider ? collider.GetLocalBounds() : MeshSource.Geometry(item)?.CalculateBoundingBox() ?? default;
        float3 localCenter = bounds.Center;
        float3 localSize = bounds.Size;
        if (!float.IsFinite(localCenter.x + localCenter.y + localCenter.z + localSize.x + localSize.y + localSize.z))
        {
            localCenter = float3.Zero;
            localSize = float3.Zero;
        }
        float3 center = slot.LocalPointToGlobal(localCenter);
        float3 scale = slot.GlobalScale;
        float3 size = new(MathF.Abs(localSize.x * scale.x), MathF.Abs(localSize.y * scale.y), MathF.Abs(localSize.z * scale.z));

        float3 away = root.Slot.GlobalPosition - center;
        away.y = 0f;
        away = away.LengthSquared > 1e-6f ? away.Normalized : float3.Backward;
        float reach = 1.5f + MathF.Min(MathF.Max(size.x, size.z) * 0.5f, 3f);
        float3 stand = center + away * reach;
        stand.y = center.y - size.y * 0.5f;
        var character = root.GetRegisteredComponent<CharacterController>();
        if (character != null)
            character.Teleport(stand);
        else
            root.Slot.GlobalPosition = stand;

        var layer = ScriptDrawingLayer.For(world);
        switch (item)
        {
            case Collider shape:
                layer.AddFlash(new[] { shape }, FlashColor, FlashSeconds);
                break;
            case MeshRenderer renderer:
                layer.AddFlash(new[] { renderer }, FlashColor, FlashSeconds);
                break;
            default:
                layer.AddFlash(slot, FlashColor, FlashSeconds, meshes: true, colliders: false, hidden: true, follow: true);
                break;
        }
    }
}
