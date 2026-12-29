// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Reflection;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core;
using Lumora.Core.Components.UI;
using Lumora.Core.Localization;
using Lumora.Core.Networking.Session;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Math;

namespace Lumora.Core.Components;

[ComponentCategory("Utility/Inspectors")]
public partial class SceneInspectorPanel : Component, IInspectorActionHandler, IInspectorActionContextHandler
{
    public readonly SyncRef<Slot> Root;
    public readonly SyncRef<Slot> Selected;
    public readonly SyncFieldList<ulong> ExpandedSlots;
    public readonly SyncFieldList<ulong> ExpandedComponents;
    // one entry per press on a branch's +N more row, that branch shows another page for each
    public readonly SyncFieldList<ulong> TreePages;

    private readonly SyncRef<Slot> _hierarchyContent;
    private readonly SyncRef<Slot> _componentsContent;
    private readonly SyncRef<Text> _selectedTitle;
    private readonly SyncRef<Text> _rootTitle;
    private readonly SyncRef<ComponentSelectorPanel> _selector;

    private readonly SyncRef<Slot> _insertParentButton;
    private readonly SyncRef<Slot> _duplicateButton;
    private readonly SyncRef<Slot> _destroyAssetsButton;
    private readonly SyncRef<Slot> _destroyButton;
    private readonly SyncRef<Slot> _focusButton;

    private bool _hierarchyDirty = true;
    // reconciles the sections, the two below throw the whole pane away, the soft one only once nobody's typing in it
    private bool _componentsDirty = true;
    private bool _paneRebuild = true;
    private bool _paneSoftRebuild;
    private const float SectionSpacing = 3f;

    // rows the tree builds unasked across every branch. a branch shows at most a page of children until +N more is
    // pressed
    // a paged branch builds past this budget since the user asked for those rows
    private const int RowBudget = 250;
    private const int TreePageSize = 100;
    private static readonly LocaleText TreeMore = "Inspector.Tree.More".AsLocale("+{0} more");
    private const float RowHeight = InspectorUI.RowHeight;
    private const float IndentPerDepth = 18f;
    private const int FullIndentDepth = 6;
    private const float DeepIndentPerDepth = 7f;
    private const float MaxIndent = 170f;
    private const int NameDisplayLimit = 64;

    private static float IndentFor(int depth)
        => MathF.Min(MathF.Min(depth, FullIndentDepth) * IndentPerDepth
            + MathF.Max(0, depth - FullIndentDepth) * DeepIndentPerDepth, MaxIndent);

    private static string TreeName(string? name)
    {
        string value = name ?? "Slot";
        return value.Length <= NameDisplayLimit ? value : value.Substring(0, NameDisplayLimit - 1) + "\u2026";
    }
    // row gap for the scroll list, node wrapper and every child container, so nested rows keep the flat list's pitch
    private const float TreeSpacing = 2f;

    private readonly Dictionary<ulong, HierarchyRow> _rows = new();
    private int _visibleRows;
    private ulong _highlightedId;

    // rows whose children changed, drained once per OnChanges so a burst like an import dropping fifty slots is one
    // pass not fifty
    private readonly HashSet<ulong> _pendingChildSync = new();
    private readonly List<HierarchyRow> _syncScratch = new();
    private bool _expansionDirty;
    private bool _pagesDirty;
    private bool _traceDirty;

    private Sync<string>? _rootNameField;
    private Action<string>? _rootNameHandler;
    private Sync<string>? _titleNameField;
    private Action<string>? _titleNameHandler;

    private sealed class HierarchyRow
    {
        public Slot Target = null!;
        public ulong TargetId;
        public int Depth;
        public HierarchyRow? Parent;
        public readonly List<HierarchyRow> Children = new();

        // NodeSlot wraps the row and, while expanded, the child container
        public Slot NodeSlot = null!;
        public Slot RowSlot = null!;
        public Slot? ChildContainer;
        public Slot? OverflowRow;
        public int OverflowCount;

        public Text? Label;
        public LookGlyph? Expander;
        public Graphic? Icon;
        public Text? BranchLabel;
        public LookPlate? Background;
        public color BaseColor;
        public bool EffectivePersistent;
        public bool Expanded;

        public Action<Slot, Slot>? ChildAdded;
        public Action<Slot, Slot>? ChildRemoved;
        public Action<Slot>? OrderChanged;
        public Action<Slot>? ActiveChanged;
        public Action<Slot>? PersistentChanged;
        public Action<string>? NameChanged;
    }

    public SceneInspectorPanel()
    {
        Root = new SyncRef<Slot>(this);
        Selected = new SyncRef<Slot>(this);
        ExpandedSlots = new SyncFieldList<ulong>(this);
        ExpandedComponents = new SyncFieldList<ulong>(this);
        TreePages = new SyncFieldList<ulong>(this);
        Root.MarkUiState();
        Selected.MarkUiState();
        ExpandedSlots.MarkUiState();
        ExpandedComponents.MarkUiState();
        TreePages.MarkUiState();
        _treeQuery.MarkUiState();
        _searchBy.MarkUiState();
        _searchCollapsed.MarkUiState();
        _searchPages.MarkUiState();
        ActiveTab.MarkUiState();
        HierarchyWidth.MarkUiState();
        _hierarchyContent = new SyncRef<Slot>(this);
        _componentsContent = new SyncRef<Slot>(this);
        _selectedTitle = new SyncRef<Text>(this);
        _rootTitle = new SyncRef<Text>(this);
        _selector = new SyncRef<ComponentSelectorPanel>(this);
        _insertParentButton = new SyncRef<Slot>(this);
        _duplicateButton = new SyncRef<Slot>(this);
        _destroyAssetsButton = new SyncRef<Slot>(this);
        _destroyButton = new SyncRef<Slot>(this);
        _focusButton = new SyncRef<Slot>(this);
    }

    private static bool RefuseProtected(Slot? rootTarget, string what)
    {
        if (!ImmutableComponent.IsProtected(rootTarget))
            return false;
        Logging.Logger.Log($"SceneInspectorPanel: refusing to {what} on '{rootTarget!.SlotName.Value}' - protected by ImmutableComponent");
        return true;
    }

    private readonly InspectorAccessView _accessView = new();

    private void RefreshLocalAccess(bool scanHierarchy = true)
    {
        if (scanHierarchy)
            _accessView.Invalidate();
        // a ref still loading locks the panel till it lands, a deleted one never lands so the change pass falls back
        // instead - xlinka
        bool pending = (!Selected.Value.IsNull && Selected.Target == null && !Selected.IsTargetRemoved)
            || (!Root.Value.IsNull && Root.Target == null && !Root.IsTargetRemoved);
        _accessView.Refresh(this, Selected.Target, Root.Target, _hierarchyContent.Target,
            _componentsContent.Target?.FindChild("ConsentHost", recursive: false), pending, scanHierarchy);
    }

    // rows are SCENE content, local-only render plumbing slots and protected subtrees never show
    // skipping at the parent means their descendants are never walked
    private static bool IsHiddenFromTree(Slot slot)
        => slot.IsLocalElement || ImmutableComponent.IsProtected(slot) || UndoGraveyard.IsGraveyard(slot);

    // every inspector opens through the entry points below, so this check is the whole lock -xlinka
    private static bool RefuseLocked(World? world)
        => world == null || world.IsDestroyed || !world.AllowsWorldEditing;

    public static SceneInspectorPanel? Spawn(World world, Slot rootTarget) => Spawn(world, rootTarget, null);

    // returns null while the users favourite inspector fetches, opened fires once the panel stands
    public static SceneInspectorPanel? Spawn(World world, Slot rootTarget, Action<SceneInspectorPanel>? opened)
    {
        if (RefuseLocked(world) || RefuseProtected(rootTarget, "spawn"))
            return null;
        return Fill(PanelSlotAhead(world), rootTarget, opened);
    }

    public static SceneInspectorPanel? SpawnBuiltIn(World world, Slot rootTarget)
    {
        if (RefuseLocked(world) || RefuseProtected(rootTarget, "spawn"))
            return null;
        return BuiltIn(PanelSlotAhead(world), rootTarget);
    }

    private static Slot PanelSlotAhead(World world)
    {
        var panelSlot = world.RootSlot.AddSlot("Inspector");
        panelSlot.Persistent.Value = false;
        panelSlot.Tag.Value = "Developer";
        InspectorSpawnPose.PlaceInFront(panelSlot, world, InspectorUI.PanelScale);
        return panelSlot;
    }

    // a tab on a panel already near beats stacking another panel in front of it -xlinka
    // mineOnly = this machines panels. builder can add to another users lists, not clear, a tab there stops part way -xlinka
    public static SceneInspectorPanel? OpenOrFocus(World world, Slot rootTarget, float3 near, float3? spawnAt = null,
        bool mineOnly = false, Action<SceneInspectorPanel>? opened = null)
    {
        if (RefuseLocked(world) || RefuseProtected(rootTarget, "open"))
            return null;

        SceneInspectorPanel? nearest = null;
        float nearestDist = TabReach * TabReach;
        foreach (var panel in world.RootSlot.GetComponentsInChildren<SceneInspectorPanel>())
        {
            if (panel.IsDestroyed || panel.Slot == null || panel.Slot.IsDestroyed || UndoGraveyard.Holds(panel.Slot))
                continue;
            if (PinnedToSomeoneElse(world, panel) || (mineOnly && !MintedHere(world, panel.Slot)))
                continue;
            if (panel.HasTabFor(rootTarget))
            {
                panel.OpenTab(rootTarget);
                return Opened(panel, opened);
            }
            float d = (panel.Slot.GlobalPosition - near).LengthSquared;
            if (d < nearestDist)
            {
                nearestDist = d;
                nearest = panel;
            }
        }
        if (nearest != null)
        {
            nearest.OpenTab(rootTarget);
            return Opened(nearest, opened);
        }
        return spawnAt is { } at ? SpawnAt(world, rootTarget, at, opened) : Spawn(world, rootTarget, opened);
    }

    // Spawn() at the caller's spot, still facing the user
    // the position applies whenever the panel exists, so a favourite that arrives after its fetch lands there too
    public static SceneInspectorPanel? SpawnAt(World world, Slot root, float3 position, Action<SceneInspectorPanel>? opened = null)
        => Spawn(world, root, panel =>
        {
            panel.Slot.GlobalPosition = position;
            panel.Slot.GlobalRotation = InspectorSpawnPose.Facing(world, position, panel.Slot.GlobalRotation);
            opened?.Invoke(panel);
        });

    // A guest mints in its own allocation byte, the host in the world's.
    private static bool MintedHere(World world, Slot slot)
    {
        if (world.IsAuthority)
            return slot.ReferenceID.IsAuthorityID;
        var local = world.LocalUser;
        return local != null && RefIDConstants.IsValidUserByte(local.AllocationID.Value)
            && slot.ReferenceID.GetUserByte() == local.AllocationID.Value;
    }

    private static bool PinnedToSomeoneElse(World world, SceneInspectorPanel panel)
        => panel.Slot.GetComponent<PanelWorkspace>()?.PinnedUser.Target is { } user && !ReferenceEquals(user, world.LocalUser)
           || panel.Slot.ActiveUser is { } holder && !ReferenceEquals(holder, world.LocalUser);

    // metres. a card dropped further than this from every panel opens its own panel, not a tab across the world
    private const float TabReach = 2.5f;

    private bool HasTabFor(Slot root)
    {
        if (ReferenceEquals(Root.Target, root))
            return true;
        foreach (var tab in Tabs)
        {
            if (tab is { IsDestroyed: false } && ReferenceEquals(tab.Root.Target, root))
                return true;
        }
        return false;
    }

    // panel width plus a gap in the origin's scale, so a resized panel's neighbour still clears it
    public static SceneInspectorPanel? SpawnAdjacent(SceneInspectorPanel origin, Slot rootTarget)
        => SpawnBeside(origin, rootTarget, new float3(1440f * origin.Slot.GlobalScale.x, 0f, 0f));

    public override void OnAwake()
    {
        base.OnAwake();
        Selected.OnReferenceChange += OnSelectionMoved;
    }

    public override void OnAttach()
    {
        base.OnAttach();

        var theme = Slot.GetOrAttachComponent<UITheme>();
        // buttons a component builds in its own body take the panel's fill, a rebuild of that body keeps it
        theme.ButtonFill.Value = InspectorLook.Card;

        var shell = Slot.GetOrAttachComponent<PanelShell>();
        shell.SetTitle(InspectorLocale.Title);
        // tall narrow portrait, more rows at once without hogging the view
        // content scrolls on overflow anyway, bounded viewport -xlinka
        shell.Size.Value = new float2(1000f, 1360f);
        theme.ApplyTo(shell);
        // no band behind the tabs, the tools and tabs carry their own fills
        shell.HeaderColor.Value = shell.BackgroundColor.Value;
        Slot.GetOrAttachComponent<PanelWorkspace>();

        shell.RebuildContent(BuildLayout);
        _hierarchyDirty = true;
        _componentsDirty = true;
    }

    private World? _subscribedWorld;

    public override void OnStart()
    {
        base.OnStart();
        if (InspectorLock.Holds(this))
            return;
        // backstop for add paths that skip the rows' child watches. same per-row queue coalesces a burst into one pass -xlinka
        _subscribedWorld = World;
        if (_subscribedWorld != null)
        {
            _subscribedWorld.OnSlotAdded += OnWorldSlotAdded;
            _subscribedWorld.OnSlotRemoved += OnWorldSlotRemoved;
        }
        // ExpandedSlots is the synced source of truth, watching the LIST catches toggles from any peer
        // reconcile only touches rows that disagree
        ExpandedSlots.OnChanged += OnExpandedSlotsChanged;
        // same for sections, a press only flags the pressers machine and the authority does the rebuild
        ExpandedComponents.OnChanged += OnExpandedComponentsChanged;
        TreePages.OnChanged += OnTreePagesChanged;
        _searchPages.OnChanged += OnTreePagesChanged;
        _searchCollapsed.OnChanged += OnExpandedSlotsChanged;
        SessionEditConsent.Changed += OnEditConsentChanged;
        RefreshLocalAccess();

        // spawned from inventory as an object not a favourite so it starts on the world root
        // only the loading machine knows that so it sets it for all peers
        if (_fromSave && World != null)
            TakeLoaded(Root.Target ?? World.RootSlot);
        AdoptLocalParts();
    }

    private void OnExpandedSlotsChanged(SyncFieldList<ulong> list)
    {
        _expansionDirty = true;
        MarkChangeDirty();
    }

    private void OnExpandedComponentsChanged(SyncFieldList<ulong> list)
    {
        _componentsDirty = true;
        MarkChangeDirty();
    }

    // read in the change pass because the damn list event fires before an added entry even holds its value
    private void OnTreePagesChanged(SyncFieldList<ulong> list)
    {
        _pagesDirty = true;
        MarkChangeDirty();
    }

    private int PagesOf(ulong rowId)
    {
        int pages = 0;
        foreach (var id in VisiblePages)
        {
            if (id == rowId)
                pages++;
        }
        return pages;
    }

    private void OnWorldSlotAdded(Slot slot)
    {
        // CRITICAL: ignore UI chrome. row slots fire this event and two inspectors feed each other rows forever,
        // total fucking lockup -xlinka
        if (slot == null || IsUiChrome(slot) || IsHiddenFromTree(slot) || !IsUnderDisplayedRoot(slot))
            return;
        // backstop for add paths that skip the parents child event, queue the PARENT's row
        RefreshTreeSearchSoon();
        // a slot under a collapsed or missing row resolves to no row and costs nothing
        QueueChildSync(slot.Parent?.ReferenceID.RawValue ?? 0);
    }

    private void OnWorldSlotRemoved(Slot slot)
    {
        // before the filters cos a dead root reads null and IsUnderDisplayedRoot drops everything after it, the
        // fallback runs in the change pass not mid removal
        if (Root.IsTargetRemoved || Selected.IsTargetRemoved)
            MarkChangeDirty();

        // same filters as OnWorldSlotAdded, local slots churn constantly and destroying one mustnt re-tessellate
        if (slot == null || IsUiChrome(slot) || IsHiddenFromTree(slot) || !IsUnderDisplayedRoot(slot))
            return;

        // slot is off its parents child list by now so the parents reconcile drops that one row
        RefreshTreeSearchSoon();
        var parentId = slot.Parent?.ReferenceID.RawValue ?? 0;
        if (parentId == 0 && _rows.TryGetValue(slot.ReferenceID.RawValue, out var orphan))
            parentId = orphan.Parent?.TargetId ?? 0;
        QueueChildSync(parentId);
    }

    // LIVE detail pane, watch the selected slots component list so add/remove from ANY source like another user, code
    // or a tool rebuilds it
    // events only fire on the WATCHED scene slot so building our own UI rows cant re-enter this
    private Slot? _componentWatchSlot;

    private void UpdateComponentSubscription()
    {
        var selected = Selected.Target;
        if (ReferenceEquals(selected, _componentWatchSlot))
            return;
        if (_componentWatchSlot != null)
        {
            _componentWatchSlot.OnComponentAdded -= OnSelectedComponentsChanged;
            _componentWatchSlot.OnComponentRemoved -= OnSelectedComponentsChanged;
            _componentWatchSlot.ParentChanged -= OnSelectedMoved;
            _componentWatchSlot.ActiveChanged -= OnSelectedMoved;
        }
        _componentWatchSlot = selected;
        Remember(selected, _selectedTrail);
        if (selected != null)
        {
            selected.OnComponentAdded += OnSelectedComponentsChanged;
            selected.OnComponentRemoved += OnSelectedComponentsChanged;
            selected.ParentChanged += OnSelectedMoved;
            selected.ActiveChanged += OnSelectedMoved;
        }
    }

    private void OnSelectedComponentsChanged(Slot slot, Component component)
    {
        _componentsDirty = true;
        MarkChangeDirty();
    }

    // a scripted undo parks the slot or an ancestor in the graveyard, OnWorldSlotRemoved never fires, great, but the
    // move event on the selection does -xlinka
    // any other move refreshes where it sits now, a hand delete lets go and parks in one frame - xlinka
    private void OnSelectedMoved(Slot slot)
    {
        if (UndoGraveyard.Holds(slot))
        {
            MarkChangeDirty();
            return;
        }
        if (ReferenceEquals(slot, Root.Target))
            Remember(slot, _rootTrail);
        if (ReferenceEquals(slot, Selected.Target))
            Remember(slot, _selectedTrail);
    }

    private void UpdateRootWatch()
    {
        var root = Root.Target;
        if (ReferenceEquals(root, _rootWatchSlot))
            return;
        if (_rootWatchSlot != null)
            _rootWatchSlot.ParentChanged -= OnSelectedMoved;
        _rootWatchSlot = root;
        Remember(root, _rootTrail);
        if (root != null)
            root.ParentChanged += OnSelectedMoved;
    }

    private Slot? _rootWatchSlot;

    // GONE TARGETS, issue 407
    // the slots above the shown root and selection as they last sat outside the undo pen. a pen delete moves the slot
    // into the pen first, so the way back out needs where it was before that - xlinka
    private readonly List<Slot> _rootTrail = new();
    private readonly List<Slot> _selectedTrail = new();
    // what went, named on the object line until something else is picked
    private string? _goneName;
    private RefID _goneAt;

    private static void Remember(Slot? slot, List<Slot> trail)
    {
        trail.Clear();
        for (var at = slot?.Parent; at != null && !at.IsRootSlot; at = at.Parent)
        {
            if (UndoGraveyard.IsGraveyard(at))
            {
                trail.Clear();
                return;
            }
            trail.Add(at);
        }
    }

    private static bool Lost(Slot? slot) => slot != null && (slot.IsDestroyed || UndoGraveyard.Holds(slot));

    private static bool Stays(Slot slot)
        => !slot.IsDestroyed && (slot.IsRootSlot || !IsHiddenFromTree(slot) && !UndoGraveyard.Holds(slot));

    // nearest slot above still there. a destroyed slot still knows its parent, one parked in the pen only knows the
    // pen so the trail covers that
    private Slot HomeOf(Slot lost, List<Slot> trail)
    {
        for (var at = lost.Parent; at != null; at = at.Parent)
        {
            if (UndoGraveyard.IsGraveyard(at))
                break;
            if (Stays(at))
                return at;
        }
        foreach (var at in trail)
        {
            if (Stays(at))
                return at;
        }
        return World.RootSlot;
    }

    // the slot the delete took, the outermost gone one above the lost ref
    private static Slot TopOfLoss(Slot lost)
    {
        var top = lost;
        for (var at = lost.Parent; at != null && !at.IsRootSlot && !UndoGraveyard.IsGraveyard(at); at = at.Parent)
        {
            if (!at.IsDestroyed && !UndoGraveyard.Holds(at))
                break;
            top = at;
        }
        return top;
    }

    // deleting what a panel showed left it stuck on the waiting for target lock with nothing to pick. root and
    // selection drop back to the nearest slot still there and the object line names what went - xlinka
    private void FallBackFromLoss()
    {
        var lostRoot = Lost(Root.RawTarget) ? Root.RawTarget : null;
        var lostSelected = Lost(Selected.RawTarget) ? Selected.RawTarget : null;
        if (lostRoot == null && lostSelected == null)
            return;
        var gone = TopOfLoss(lostRoot ?? lostSelected!);
        if (lostRoot != null)
            Root.Target = HomeOf(lostRoot, _rootTrail);
        var root = Root.Target;
        var pick = lostSelected != null ? HomeOf(lostSelected, _selectedTrail) : Selected.Target;
        if (pick == null || root == null || !ReferenceEquals(pick, root) && !pick.IsDescendantOf(root))
            pick = root;
        SelectForUpkeep(pick);
        _goneName = gone.SlotName.Value is { Length: > 0 } name ? name : InspectorLocale.UnnamedSlot.Resolve();
        _goneAt = Selected.Value;
        _componentsDirty = true;
    }

    // every Helio UI panel, inspectors, material panel, reference cards, dashboard, menus, roots at a Canvas and
    // scene content doesnt
    // a slot under a Canvas is chrome and must never drive a tree rebuild -xlinka
    private static bool IsUiChrome(Slot slot)
    {
        for (var s = slot; s != null; s = s.Parent)
        {
            if (s.GetComponent<Canvas>() != null || s.GetComponent<PanelShell>() != null)
                return true;
        }
        return false;
    }

    private bool IsUnderDisplayedRoot(Slot slot)
    {
        var root = Root.Target;
        if (root == null)
            return false;
        for (var s = slot; s != null; s = s.Parent)
        {
            if (s == root)
                return true;
        }
        return false;
    }

    private void BuildLayout(UIBuilder ui)
    {
        var page = ui.Current;
        InspectorUI.ApplyTheme(ui, Slot);

        var vLayout = page.AttachComponent<VerticalLayout>();
        vLayout.Spacing.Value = 6f;
        vLayout.PaddingLeft.Value = 6f;
        vLayout.PaddingRight.Value = 6f;
        vLayout.PaddingTop.Value = 6f;
        vLayout.PaddingBottom.Value = 6f;
        vLayout.StretchWidth.Value = true;
        vLayout.StretchHeight.Value = false;

        BuildHeaderBar();
        BuildSelectionRow(page);

        // destructive actions at the far end, away from the everyday ones
        // each button as wide as its icon and words
        InspectorUI.FixedRow(page, "Actions", ChromeRowHeight, out var actionsUi, Slot);
        InspectorLook.Fitted(actionsUi, this, "addchild", InspectorLocale.AddChild, "plus");
        _insertParentButton.Target = InspectorLook.Fitted(actionsUi, this, "insertparent", InspectorLocale.AddParent, "plus").Slot;
        _duplicateButton.Target = InspectorLook.Fitted(actionsUi, this, "duplicate", InspectorLocale.Duplicate, "copy").Slot;
        actionsUi.PushStyle().FlexibleWidth(1f).MinWidth(0f);
        actionsUi.Empty("Spacer");
        actionsUi.PopStyle();
        _focusButton.Target = InspectorLook.Fitted(actionsUi, this, "focus", InspectorLocale.Focus, "inspect").Slot;
        _destroyAssetsButton.Target = InspectorLook.Fitted(actionsUi, this, "destroyassets", InspectorLocale.DestroyKeepAssets, "trash", InspectorLook.Tone.Danger).Slot;
        _destroyButton.Target = InspectorLook.Fitted(actionsUi, this, "destroy", InspectorLocale.Destroy, "trash", InspectorLook.Tone.Danger).Slot;

        var bodyRow = page.AddSlot("Body");
        bodyRow.AttachComponent<RectTransform>();
        var bodyLE = bodyRow.AttachComponent<LayoutElement>();
        bodyLE.FlexibleHeight.Value = 1f;
        bodyLE.MinHeight.Value = 400f;
        var bodyLayout = bodyRow.AttachComponent<HorizontalLayout>();
        bodyLayout.Spacing.Value = 4f;
        bodyLayout.StretchHeight.Value = true;
        bodyLayout.StretchWidth.Value = false;

        var leftCol = bodyRow.AddSlot("Hierarchy");
        leftCol.AttachComponent<RectTransform>();
        var leftLE = leftCol.AttachComponent<LayoutElement>();
        leftLE.MinWidth.Value = MinHierarchyWidth;
        leftLE.PreferredWidth.Value = HierarchyWidth.Value;
        leftLE.FlexibleWidth.Value = 0f;
        _hierarchyColumn.Target = leftLE;
        var leftImage = leftCol.AttachComponent<Image>();
        leftImage.Tint.Value = InspectorUI.PaneColor;
        leftImage.CornerRadius.Value = DashTheme.RadiusCard;
        leftCol.AttachComponent<DrawBatchRoot>();
        var leftLayout = leftCol.AttachComponent<VerticalLayout>();
        leftLayout.Spacing.Value = 2f;
        leftLayout.PaddingLeft.Value = 4f;
        leftLayout.PaddingRight.Value = 4f;
        leftLayout.PaddingTop.Value = 4f;
        leftLayout.PaddingBottom.Value = 4f;
        leftLayout.StretchWidth.Value = true;
        leftLayout.StretchHeight.Value = false;

        InspectorUI.FixedRow(leftCol, "RootRow", 30f, out var rootUi, Slot);
        _rootTitle.Target = ClippedLabel(rootUi, "Root", 1f, ChromeFontSize, InspectorUI.MutedColor, TextHorizontalAlignment.Left);
        InspectorLook.Fitted(rootUi, this, "rootobject", InspectorLocale.ObjectRoot, "up", size: ChromeFontSize - 1f, pad: 9f);
        InspectorLook.Fitted(rootUi, this, "rootup", InspectorLocale.Up, "up", size: ChromeFontSize - 1f, pad: 9f);

        BuildTreeSearch(leftCol);
        _hierarchyContent.Target = BuildScrollList(leftCol, "Tree", TreeSpacing, tree: true);

        BuildDivider(bodyRow);

        var rightCol = bodyRow.AddSlot("Detail");
        rightCol.AttachComponent<RectTransform>();
        var rightLE = rightCol.AttachComponent<LayoutElement>();
        rightLE.FlexibleWidth.Value = 1f;
        rightLE.MinWidth.Value = MinDetailWidth;
        var rightImage = rightCol.AttachComponent<Image>();
        rightImage.Tint.Value = InspectorUI.PaneColor;
        rightImage.CornerRadius.Value = DashTheme.RadiusCard;
        rightCol.AttachComponent<DrawBatchRoot>();
        rightCol.AttachComponent<InspectorComponentReceiver>().Panel.Target = this;
        var rightLayout = rightCol.AttachComponent<VerticalLayout>();
        rightLayout.Spacing.Value = 3f;
        rightLayout.PaddingLeft.Value = 4f;
        rightLayout.PaddingRight.Value = 4f;
        rightLayout.PaddingTop.Value = 4f;
        rightLayout.PaddingBottom.Value = 4f;
        rightLayout.StretchWidth.Value = true;
        rightLayout.StretchHeight.Value = false;

        _componentsContent.Target = BuildScrollList(rightCol, "Sections", SectionSpacing, tree: false);

        // right padding keeps the button off the resize corner
        var footer = InspectorUI.FixedRow(page, "Footer", ChromeRowHeight + 10f, out var footerUi, Slot);
        footer.GetComponent<HorizontalLayout>()!.PaddingRight.Value = 36f;
        InspectorLook.Centred(footerUi, this, "attach", InspectorLocale.Attach, "plus", InspectorLook.Tone.Accent, InspectorUI.FontSize, bold: true);
        BuildResizeHandle();
    }

    private Slot BuildScrollList(Slot column, string name, float spacing, bool tree)
    {
        var host = column.AddSlot(name);
        host.AttachComponent<RectTransform>();
        var hostLE = host.AttachComponent<LayoutElement>();
        hostLE.FlexibleHeight.Value = 1f;
        hostLE.MinHeight.Value = 200f;

        var scrollUi = new UIBuilder(host);
        InspectorUI.ApplyTheme(scrollUi, Slot);
        var scroll = scrollUi.ScrollRect(out var content, null, color.Transparent);
        // every row here selects, folds or writes the inspected object, so act on release
        scroll.RowsActOnRelease.Value = true;
        var viewport = scroll.Slot.GetComponent<RectTransform>()!;
        InspectorUI.FillParent(viewport);
        viewport.OffsetMax.Value = new float2(-(ScrollColumn + 2f), 0);
        BuildScrollControls(host, scroll, content, tree);

        var contentLayout = content.Slot.AttachComponent<VerticalLayout>();
        contentLayout.Spacing.Value = spacing;
        contentLayout.StretchWidth.Value = true;
        contentLayout.StretchHeight.Value = false;
        return content.Slot;
    }

    private Lumora.Warden.PermissionEngine.UpkeepScope? Upkeep() => World?.DataModelPermissions?.EnterUiUpkeep(this);

    public override void OnChanges()
    {
        base.OnChanges();
        if (InspectorLock.Holds(this))
            return;
        RefreshLocalAccess();
        UpdateSelectionGizmo();
        if (World?.IsAuthority != true)
            return;
        using var keep = Upkeep();

        // deleted or parked by the undo pen counts as gone, root and selection fall back to what is left above
        FallBackFromLoss();
        UpdateRootWatch();
        UpdateComponentSubscription();

        bool tabChanged = ActiveTab.GetWasChangedAndClear();
        bool selectionChanged = Selected.GetWasChangedAndClear();
        if (tabChanged)
            _hierarchyDirty = _componentsDirty = _paneRebuild = true;
        if (selectionChanged)
        {
            _componentsDirty = _paneRebuild = true;
            if (_selector.Target is { IsDestroyed: false } selector)
                SetRef(selector.TargetSlot, Selected.Target);
        }
        bool rootChanged = Root.GetWasChangedAndClear();
        bool queryChanged = _treeQuery.GetWasChangedAndClear() | _searchBy.GetWasChangedAndClear();
        if (rootChanged || tabChanged || queryChanged)
        {
            _hierarchyDirty = true;
            if ((rootChanged || tabChanged) && TreePages.Count > 0)
                TreePages.Clear();
            if (_searchCollapsed.Count > 0)
                _searchCollapsed.Clear();
            if (_searchPages.Count > 0)
                _searchPages.Clear();
            UpdateHeaderActions(Selected.Target);
        }

        if (_hierarchyDirty || _refreshSearchDue)
        {
            _refreshSearchDue = false;
            BuildSearchPath(Root.Target);
            // Unrelated slot churn shouldn't rebuild a shared inspector on every client.
            bool rebuild = _hierarchyDirty || !_searchPath.SetEquals(_previousSearchPath);
            _hierarchyDirty = false;
            if (rebuild)
                RebuildHierarchy();
        }
        bool restoredSelection = tabChanged && ReferenceEquals(Selected.Target, ActiveTab.Target?.Selected.Target);
        if (selectionChanged && !restoredSelection && !Searching)
            EnsureSelectionVisible();
        if (_expansionDirty)
        {
            _expansionDirty = false;
            SyncExpansion();
        }
        if (_pagesDirty)
        {
            // only the branches a press paged rebuild their children
            _pagesDirty = false;
            foreach (var id in VisiblePages)
                QueueChildSync(id);
        }
        DrainChildSync();
        if (selectionChanged)
            UpdateSelectionHighlight();       // the tree just retints two rows, no rebuild
        if (_traceDirty)
        {
            _traceDirty = false;
            TraceHierarchyShape(Root.Target, 0);
        }
        // a lock change rebuilds the pane too but waits out any typing, same as a section
        bool softWaits = _paneSoftRebuild && !_paneRebuild && BeingEdited(_componentsContent.Target);
        if (_paneSoftRebuild && !softWaits)
            _paneRebuild = true;
        if (_componentsDirty || _paneRebuild)
        {
            _componentsDirty = false;
            if (_paneRebuild || !ReconcileComponents())
            {
                _paneRebuild = _paneSoftRebuild = false;
                RebuildComponents();
            }
        }
        if (softWaits)
            _sectionsWaiting = true;
        RefreshWorkspace();
        LeaveRowsUnsaved();
        RefreshLocalAccess();
    }

    // full rebuild only for a new root, nothing on screen is reusable
    private void RebuildHierarchy()
    {
        var container = _hierarchyContent.Target;
        var root = Root.Target;
        if (container == null || container.IsDestroyed)
            return;

        var rootTitle = _rootTitle.Target;
        if (rootTitle != null && !rootTitle.IsDestroyed)
            LocaleTextRegistry.Bind(rootTitle, root?.SlotName.Value is { } rootName ? InspectorLocale.Root(rootName) : InspectorLocale.RootNone);

        int staleRows = container.ChildCount + container.LocalChildCount;
        ClearRows();
        container.DestroyChildren();
        _highlightedId = Selected.Target?.ReferenceID.RawValue ?? 0;
        ClearRootNameSubscription();
        if (root == null || root.IsDestroyed || ImmutableComponent.IsProtected(root))
            return;

        _rootNameField = root.SlotName;
        _rootNameHandler = value =>
        {
            using var keep = Upkeep();
            var title = _rootTitle.Target;
            if (title != null && !title.IsDestroyed)
                LocaleTextRegistry.Bind(title, InspectorLocale.Root(value ?? string.Empty));
        };
        _rootNameField.OnChanged += _rootNameHandler;

        BuildRow(container, root, 0, null, AncestorsPersistent(root), -1);
        if (Searching && _searchPath.Count == 0)
        {
            InspectorUI.FixedRow(container, "EmptySearch", RowHeight, out var ui, Slot);
            var label = ClippedLabel(ui, "Empty", 1f, ChromeFontSize, InspectorUI.MutedColor, TextHorizontalAlignment.Left);
            LocaleTextRegistry.Bind(label, "Inspector.Tree.Empty".AsLocale("No matching slots"));
        }
        InvalidateContentHeight();
        TraceHierarchyShape(root, staleRows);
    }

    private string _lastHierarchyTrace = "";

    private void TraceHierarchyShape(Slot? root, int staleRows)
    {
        if (!Lumora.Core.Logging.Logger.EnableDebug || root == null || root.IsDestroyed)
            return;
        var sb = new System.Text.StringBuilder();
        sb.Append("SceneInspector.Hierarchy: root='").Append(root.SlotName.Value)
          .Append("' id=").Append(root.ReferenceID)
          .Append(" local=").Append(root.IsLocalElement)
          .Append(" isWorldRoot=").Append(root.IsRootSlot)
          // from the row map, the content slot holds ONE top-level node and the rest hang off it
          .Append(" rows=").Append(_rows.Count)
          .Append(" staleBeforeClear=").Append(staleRows);

        sb.Append(" parents=");
        if (root.Parent == null)
        {
            sb.Append("<none>");
        }
        else
        {
            int guard = 0;
            var child = root;
            for (var parent = root.Parent; parent != null && guard++ < 16; parent = parent.Parent)
            {
                sb.Append('\'').Append(parent.SlotName.Value).Append("'#").Append(parent.ReferenceID)
                  .Append(Contains(parent.Children, child) ? "[children]"
                        : Contains(parent.LocalChildren, child) ? "[localChildren]" : "[MISSING]")
                  .Append('/');
                child = parent;
            }
        }

        int duplicates = 0;
        bool selfChild = false;
        var children = root.Children;
        for (int i = 0; i < children.Count; i++)
        {
            if (ReferenceEquals(children[i], root))
                selfChild = true;
            for (int j = i + 1; j < children.Count; j++)
            {
                if (ReferenceEquals(children[i], children[j]))
                    duplicates++;
            }
        }
        sb.Append(" dupChildren=").Append(duplicates).Append(" selfChild=").Append(selfChild);

        sb.Append(" children=[");
        for (int i = 0; i < children.Count && i < 24; i++)
        {
            if (i > 0) sb.Append(", ");
            sb.Append(children[i].SlotName.Value).Append('#').Append(children[i].ReferenceID);
        }
        if (children.Count > 24) sb.Append(", ...");
        sb.Append(']');

        var trace = sb.ToString();
        if (trace == _lastHierarchyTrace)
            return;
        _lastHierarchyTrace = trace;
        Lumora.Core.Logging.Logger.Debug(trace);
    }

    private static bool Contains(System.Collections.Generic.IReadOnlyList<Slot> list, Slot slot)
    {
        for (int i = 0; i < list.Count; i++)
        {
            if (ReferenceEquals(list[i], slot))
                return true;
        }
        return false;
    }

    private static bool AncestorsPersistent(Slot slot)
    {
        for (var parent = slot.Parent; parent != null; parent = parent.Parent)
        {
            if (!parent.Persistent.Value)
                return false;
        }
        return true;
    }

    private void ClearRootNameSubscription()
    {
        if (_rootNameField != null && _rootNameHandler != null)
            _rootNameField.OnChanged -= _rootNameHandler;
        _rootNameField = null;
        _rootNameHandler = null;
    }

    private void ClearTitleSubscription()
    {
        if (_titleNameField != null && _titleNameHandler != null)
            _titleNameField.OnChanged -= _titleNameHandler;
        _titleNameField = null;
        _titleNameHandler = null;
    }

    public override void OnDestroy()
    {
        _accessView.Dispose();
        SessionEditConsent.Changed -= OnEditConsentChanged;
        Selected.OnReferenceChange -= OnSelectionMoved;
        if (_subscribedWorld != null)
        {
            _subscribedWorld.OnSlotAdded -= OnWorldSlotAdded;
            _subscribedWorld.OnSlotRemoved -= OnWorldSlotRemoved;
            _subscribedWorld = null;
        }
        ExpandedSlots.OnChanged -= OnExpandedSlotsChanged;
        ExpandedComponents.OnChanged -= OnExpandedComponentsChanged;
        TreePages.OnChanged -= OnTreePagesChanged;
        _searchPages.OnChanged -= OnTreePagesChanged;
        _searchCollapsed.OnChanged -= OnExpandedSlotsChanged;
        ClearRows();
        ClearRootNameSubscription();
        ClearTitleSubscription();
        ClearSelectionGizmo();
        if (_componentWatchSlot != null)
        {
            _componentWatchSlot.OnComponentAdded -= OnSelectedComponentsChanged;
            _componentWatchSlot.OnComponentRemoved -= OnSelectedComponentsChanged;
            _componentWatchSlot.ParentChanged -= OnSelectedMoved;
            _componentWatchSlot.ActiveChanged -= OnSelectedMoved;
            _componentWatchSlot = null;
        }
        if (_rootWatchSlot != null)
        {
            _rootWatchSlot.ParentChanged -= OnSelectedMoved;
            _rootWatchSlot = null;
        }
        base.OnDestroy();
    }

    // tree selection shows a transform gizmo on the slot in-world
    // only a gizmo THIS panel spawned goes on deselect, one the user already had there from the dev tool is borrowed
    // and left alone
    private Slot? _gizmoTarget;
    private bool _gizmoOwned;

    // create selection rigs on the selecting peers machine even when the host owns the panel rebuild - xlinka
    private bool _selectsHere;
    private RefID _selectionSeen;
    private int _upkeepSelecting;

    private void OnSelectionMoved(SyncRef<Slot> selected)
    {
        var now = selected.Value;
        if (now == _selectionSeen)
            return;
        _selectionSeen = now;
        // a fallback write from SelectForUpkeep leaves _selectsHere alone so the current picker keeps it
        if (_upkeepSelecting == 0)
            _selectsHere = !selected.IsLoading;
        MarkChangeDirty();
    }

    private void SelectForUpkeep(Slot? slot)
    {
        _upkeepSelecting++;
        try
        {
            Selected.Target = slot!;
        }
        finally
        {
            _upkeepSelecting--;
        }
    }

    private void UpdateSelectionGizmo()
    {
        var selected = _selectsHere ? Selected.Target : null;
        if (InspectorAccessView.Refuses(selected, World?.LocalUser))
            selected = null;
        if (ReferenceEquals(selected, _gizmoTarget))
            return;

        ClearSelectionGizmo();

        if (selected == null || selected.IsDestroyed || selected.IsRootSlot)
            return;
        bool existed = Gizmos.GizmoHelper.HasGizmo(selected);
        var gizmo = Gizmos.GizmoHelper.SpawnGizmoFor(selected);
        if (gizmo == null)
            return;
        gizmo.LinkedInspector.Target = this;
        _gizmoTarget = selected;
        _gizmoOwned = !existed;
    }

    private void ClearSelectionGizmo()
    {
        if (_gizmoTarget != null && !_gizmoTarget.IsDestroyed && _gizmoOwned)
            Gizmos.GizmoHelper.DestroyGizmo(_gizmoTarget);
        _gizmoTarget = null;
        _gizmoOwned = false;
    }

    // selecting a slot must NOT rebuild the tree
    private void UpdateSelectionHighlight()
    {
        ulong newId = Selected.Target?.ReferenceID.RawValue ?? 0;
        if (newId == _highlightedId)
            return;
        if (_rows.TryGetValue(_highlightedId, out var previous))
        {
            ShowSelected(previous, false);
            if (previous.Label != null && !previous.Label.IsDestroyed)
                previous.Label.Color.Value = previous.BaseColor;
        }
        if (_rows.TryGetValue(newId, out var current))
        {
            ShowSelected(current, true);
            if (current.Label != null && !current.Label.IsDestroyed)
                current.Label.Color.Value = InspectorUI.TextColor;
        }
        _highlightedId = newId;
    }

    // ---- incremental tree ------------------------------------------------------------------------

    private bool IsLiveRow(HierarchyRow row)
        => row.NodeSlot != null && !row.NodeSlot.IsDestroyed
           && _rows.TryGetValue(row.TargetId, out var mapped) && ReferenceEquals(mapped, row);

    private void QueueChildSync(ulong rowId)
    {
        if (rowId == 0 || !_rows.ContainsKey(rowId))
            return;
        if (_pendingChildSync.Add(rowId))
            MarkChangeDirty();
    }

    // removals across ALL rows before any additions, a reparent is remove plus add and a slot must never own two rows
    private void DrainChildSync()
    {
        if (_pendingChildSync.Count == 0)
            return;

        _syncScratch.Clear();
        foreach (var id in _pendingChildSync)
        {
            if (_rows.TryGetValue(id, out var row))
                _syncScratch.Add(row);
        }
        _pendingChildSync.Clear();

        for (int i = 0; i < _syncScratch.Count; i++)
        {
            if (IsLiveRow(_syncScratch[i]))
                PruneRowChildren(_syncScratch[i]);
        }
        for (int i = 0; i < _syncScratch.Count; i++)
        {
            var row = _syncScratch[i];
            if (!IsLiveRow(row))
                continue;
            BuildRowChildren(row);
            UpdateExpanderGlyph(row);
        }
        _syncScratch.Clear();
        _traceDirty = true;
        InvalidateContentHeight();
    }

    // ExpandedSlots is the synced truth so toggles from any peer land here
    // expand or collapse only the built rows that disagree with the list
    private void SyncExpansion()
    {
        if (_rows.Count == 0)
            return;

        _syncScratch.Clear();
        foreach (var row in _rows.Values)
            _syncScratch.Add(row);
        for (int i = 0; i < _syncScratch.Count; i++)
        {
            var row = _syncScratch[i];
            if (!IsLiveRow(row))
                continue;
            bool wanted = ShowBranch(row);
            if (wanted == row.Expanded)
                continue;
            if (wanted)
                ExpandRow(row);
            else
                CollapseRow(row);
            _traceDirty = true;
        }
        _syncScratch.Clear();
        InvalidateContentHeight();
    }

    private void ExpandRow(HierarchyRow row)
    {
        if (row.Expanded)
            return;
        row.Expanded = true;
        PruneRowChildren(row);
        BuildRowChildren(row);
        UpdateExpanderGlyph(row);
    }

    private void CollapseRow(HierarchyRow row)
    {
        if (!row.Expanded)
            return;
        row.Expanded = false;
        DropChildContainer(row);
        UpdateExpanderGlyph(row);
    }

    // collapse is ONE destroy, the child container takes the subtrees rows with it and nothing outside this node is touched
    private void DropChildContainer(HierarchyRow row)
    {
        for (int i = 0; i < row.Children.Count; i++)
            UnregisterSubtree(row.Children[i]);
        row.Children.Clear();
        var container = row.ChildContainer;
        row.ChildContainer = null;
        row.OverflowRow = null;
        row.OverflowCount = 0;
        if (container != null && !container.IsDestroyed)
            container.Destroy();
    }

    // exists only while the row has children to show
    // a node holding only its row adds no layout spacing, that's what keeps the nested tree at the flat list's row pitch -xlinka
    private static Slot CreateChildContainer(Slot node)
    {
        var container = node.AddSlot("Children");
        container.AttachComponent<RectTransform>();
        var layout = container.AttachComponent<VerticalLayout>();
        layout.Spacing.Value = TreeSpacing;
        layout.StretchWidth.Value = true;
        layout.StretchHeight.Value = false;
        return container;
    }

    // drops rows whose slot is gone, went local or moved to another parent
    // runs before any additions anywhere so a reparented slot's old row is dead before its new one exists
    private void PruneRowChildren(HierarchyRow row)
    {
        if (!row.Expanded || row.Target == null || row.Target.IsDestroyed)
            return;
        for (int i = row.Children.Count - 1; i >= 0; i--)
        {
            var child = row.Children[i];
            var target = child.Target;
            if (target != null && !target.IsDestroyed && !IsHiddenFromTree(target)
                && ReferenceEquals(target.Parent, row.Target))
                continue;
            row.Children.RemoveAt(i);
            DestroyRow(child);
        }
    }

    private void BuildRowChildren(HierarchyRow row)
    {
        var target = row.Target;
        if (!row.Expanded || target == null || target.IsDestroyed)
            return;
        if (!HasVisibleChildren(target))
        {
            // expanded with nothing under it means no container, or the node layout spacing opens a gap under the row
            DropChildContainer(row);
            return;
        }
        if (row.ChildContainer == null || row.ChildContainer.IsDestroyed)
            row.ChildContainer = CreateChildContainer(row.NodeSlot);
        var container = row.ChildContainer;
        row.RowSlot?.GetComponent<ReferenceGripSource>()?.RefreshLocalRowAccess();

        // rows follow scene order, the child list already is that on every machine
        var ordered = new List<Slot>();
        foreach (var child in target.Children)
        {
            if (ShowTreeChild(child))
                ordered.Add(child);
        }

        var existing = new Dictionary<ulong, HierarchyRow>(row.Children.Count);
        for (int i = 0; i < row.Children.Count; i++)
            existing[row.Children[i].TargetId] = row.Children[i];

        var placed = new List<HierarchyRow>(ordered.Count);
        int refused = 0;
        int pages = PagesOf(row.TargetId);
        int limit = TreePageSize * (1 + pages);
        for (int i = 0; i < ordered.Count; i++)
        {
            ulong childId = ordered[i].ReferenceID.RawValue;
            if (existing.TryGetValue(childId, out var childRow))
            {
                // an untouched child keeps its row, subtree and baked chunk, only its index in the container can change
                if (childRow.NodeSlot.SiblingIndex != placed.Count)
                    container.MoveChildToIndex(childRow.NodeSlot, placed.Count);
                placed.Add(childRow);
                continue;
            }
            // only gates NEW rows, rows on screen stay so a full tree doesnt shuffle when another branch expands
            if (placed.Count >= limit || (pages == 0 && _visibleRows >= RowBudget))
            {
                refused++;
                continue;
            }
            var built = BuildRow(container, ordered[i], row.Depth + 1, row,
                row.EffectivePersistent, placed.Count);
            if (built != null)
                placed.Add(built);
        }

        for (int i = 0; i < placed.Count; i++)
            existing.Remove(placed[i].TargetId);
        foreach (var orphan in existing.Values)
            DestroyRow(orphan);

        row.Children.Clear();
        row.Children.AddRange(placed);

        UpdateOverflowRow(row, refused);
    }

    private void UpdateOverflowRow(HierarchyRow row, int hidden)
    {
        var container = row.ChildContainer;
        if (row.OverflowCount == hidden)
        {
            if (hidden > 0 && row.OverflowRow != null && !row.OverflowRow.IsDestroyed
                && container != null && !container.IsDestroyed)
                container.MoveChildToIndex(row.OverflowRow, row.Children.Count);
            return;
        }
        if (row.OverflowRow != null && !row.OverflowRow.IsDestroyed)
            row.OverflowRow.Destroy();
        row.OverflowRow = null;
        row.OverflowCount = hidden;
        if (hidden <= 0 || container == null || container.IsDestroyed)
            return;

        var marker = InspectorUI.FixedRow(container, "More", RowHeight, out var markerUi, Slot);
        marker.GetComponent<HorizontalLayout>()!.PaddingLeft.Value = 4f + IndentFor(row.Depth + 1);
        markerUi.PushStyle();
        markerUi.BackgroundColor(color.Transparent);
        markerUi.TextColor(InspectorUI.AccentColor);
        var more = InspectorUI.RelayButton(markerUi, this, $"more:{row.TargetId}",
            TreeMore.WithArgs(hidden), 0f);
        SetChipColors(more, color.Transparent);
        if (more.Slot.GetComponentInChildren<Text>() is { } text)
        {
            text.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
            text.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        }
        markerUi.PopStyle();
        row.OverflowRow = marker;
        // new slots sort by offset and moved rows keep theirs, so move the marker to the end
        container.MoveChildToIndex(marker, row.Children.Count);
    }

    private HierarchyRow? BuildRow(Slot container, Slot target, int depth, HierarchyRow? parent,
        bool ancestorsPersistent, int insertIndex)
    {
        if (target == null || target.IsDestroyed)
            return null;

        // node wraps the row and, while expanded, its child container
        // that nesting makes collapse one destroy and leaves every sibling's row and baked chunk alone
        // the indent is row padding per depth so it still looks flat
        var node = container.AddSlot("Node");
        node.AttachComponent<RectTransform>();
        var nodeLayout = node.AttachComponent<VerticalLayout>();
        nodeLayout.Spacing.Value = TreeSpacing;
        nodeLayout.StretchWidth.Value = true;
        nodeLayout.StretchHeight.Value = false;
        if (insertIndex >= 0)
            container.MoveChildToIndex(node, insertIndex);

        var row = new HierarchyRow
        {
            Target = target,
            TargetId = target.ReferenceID.RawValue,
            Depth = depth,
            Parent = parent,
            NodeSlot = node,
        };

        // one row per slot. an entry already here means an add beat the old container's prune, drop the old row so
        // there's no duplicate
        if (_rows.TryGetValue(row.TargetId, out var stale))
        {
            stale.Parent?.Children.Remove(stale);
            DestroyRow(stale);
        }
        _rows[row.TargetId] = row;
        _visibleRows++;

        BuildRowContent(row, ancestorsPersistent);

        if (ShowBranch(row))
            ExpandRow(row);
        else
            UpdateExpanderGlyph(row);
        return row;
    }

    private void BuildRowContent(HierarchyRow row, bool ancestorsPersistent)
    {
        var target = row.Target;
        var rowSlot = InspectorUI.FixedRow(row.NodeSlot, "Row", RowHeight, out var ui, Slot);
        row.RowSlot = rowSlot;
        var rowBackground = rowSlot.AttachComponent<LookPlate>();
        rowBackground.Tint.Value = color.Transparent;
        rowBackground.Rim.Value = color.Transparent;
        rowBackground.RimWidth.Value = 1.5f;
        rowBackground.CornerRadius.Value = InspectorLook.Radius;
        row.Background = rowBackground;
        rowSlot.GetComponent<HorizontalLayout>()!.PaddingLeft.Value = 4f + IndentFor(row.Depth);

        // the ≡ cell at the end of the row pulls the slot's card
        var rowSource = rowSlot.AttachComponent<ReferenceGripSource>();
        rowSource.Target.Target = target;

        // dropping a slot card on the row reparents it under this one, undoable
        var reparent = rowSlot.AttachComponent<SlotReparentReceiver>();
        reparent.NewParent.Target = target;

        // flat text rows, transparent expander/name buttons, selection backing is the only fill
        ui.PushStyle();
        ui.BackgroundColor(color.Transparent);

        // expander cell is ALWAYS a button, its own backing drawn as the chevron and switched off with no children, so
        // gaining or losing the first child only flips one graphic
        // swapping it for a spacer relayouts the row and re-meshes its chunk on every bloody add -xlinka
        ui.PushStyle().MinWidth(28f).PreferredWidth(28f).FlexibleWidth(0f);
        var expander = ui.Next("Button");
        ui.PopStyle();
        var expanderButton = InspectorLook.MarkButton(expander, "forward", 14f, InspectorLook.Dim, InspectorLook.Ink, InspectorUI.AccentColor);
        BindRelay(expanderButton, $"expand:{row.TargetId}");
        var chevron = expander.GetComponent<LookGlyph>()!;
        chevron.Enabled.Value = false;
        row.Expander = chevron;

        ui.PushStyle();
        ui.FlexibleWidth(1f);
        // name gets what's left of the row and the ellipsis cuts it there
        // sized from its own text a long name shoves the row's buttons over. 1 not 0, zero reads as unset
        ui.MinWidth(1f);
        ui.PreferredWidth(1f);
        var nameButton = InspectorUI.RelayButton(ui, this, $"select:{row.TargetId}",
            TreeName(target.SlotName.Value), 0f);
        var nameText = nameButton.Slot.GetComponentInChildren<Text>();
        // the slot's icon in front of its name, the text moves over for it
        row.Icon = InspectorLook.IconAt(nameButton.Slot, "package", 1f, 16f, InspectorLook.Dim);
        if (nameText != null)
        {
            nameText.RectTransform!.OffsetMin.Value = new float2(26f, 0f);
            nameText.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
            nameText.RichText.Value = true;
            nameText.WordWrap.Value = false;
            nameText.Ellipsis.Value = true;
            // clip to the name cell so it never draws over the row's buttons
            nameText.ClipToRect.Value = true;
        }
        row.Label = nameText;
        ui.PopStyle();
        ui.PopStyle();

        // unfolds the whole branch. blank on a childless row, same reason as the expander
        ui.PushStyle();
        ui.BackgroundColor(color.Transparent);
        ui.TextColor(InspectorUI.MutedColor);
        var branch = InspectorUI.RelayButton(ui, this, $"branch:{row.TargetId}", "", 24f);
        row.BranchLabel = branch.Slot.GetComponentInChildren<Text>();
        ui.PopStyle();
        rowSource.GrabArea.Target = nameButton.Slot;

        ui.PushStyle();
        ui.MinWidth(28f);
        ui.PreferredWidth(28f);
        ui.FlexibleWidth(0f);
        var editorHost = ui.Next("Active");
        var editorUi = new UIBuilder(editorHost);
        InspectorUI.ApplyTheme(editorUi, Slot);
        var active = editorHost.AttachComponent<BoolEditor>();
        active.TickBox = true;
        active.Setup(target.ActiveSelf, "", editorUi);
        ui.PopStyle();

        ApplyRowTint(row, ancestorsPersistent);
        SubscribeRow(row);
        rowSource.RefreshLocalRowAccess();
    }

    private void ApplyRowTint(HierarchyRow row, bool ancestorsPersistent)
    {
        var target = row.Target;
        bool selfPersistent = target.Persistent.Value;
        row.EffectivePersistent = ancestorsPersistent && selfPersistent;
        color baseColor = row.EffectivePersistent
            ? InspectorUI.TextColor
            : selfPersistent ? InspectorUI.NonPersistentInheritedColor : InspectorUI.NonPersistentColor;
        // inactive = dimmer solid text. fading alpha leaves the outline at full strength round a vanished fill, an
        // unreadable hollow 1px trace, looks shit -xlinka
        if (!target.IsActive)
            baseColor = color.Lerp(baseColor, DashTheme.Panel, target.ActiveSelf.Value ? 0.35f : 0.5f) with { a = 1f };
        row.BaseColor = baseColor;

        bool selected = row.TargetId == (Selected.Target?.ReferenceID.RawValue ?? 0);
        if (row.Label != null && !row.Label.IsDestroyed)
            row.Label.Color.Value = selected ? InspectorUI.TextColor : baseColor;
        ShowSelected(row, selected);
    }

    // accent fill and outline on the picked row, every write gated so a refresh of an unchanged row costs nothing
    private static void ShowSelected(HierarchyRow row, bool selected)
    {
        if (row.Background is { IsDestroyed: false } background)
        {
            SetColor(background.Tint, selected ? InspectorLook.Selected : color.Transparent);
            SetColor(background.Rim, selected ? InspectorUI.AccentColor : color.Transparent);
        }
        if (InspectorLook.TintOf(row.Icon) is { IsDestroyed: false } icon)
            SetColor(icon, selected ? InspectorUI.TextColor : InspectorLook.Dim);
    }

    private void RefreshRowTint(HierarchyRow row)
    {
        if (!IsLiveRow(row))
            return;
        ApplyRowTint(row, row.Parent?.EffectivePersistent ?? AncestorsPersistent(row.Target));
    }

    private void RefreshRowTintTree(HierarchyRow row)
    {
        RefreshRowTint(row);
        for (int i = 0; i < row.Children.Count; i++)
            RefreshRowTintTree(row.Children[i]);
    }

    private void UpdateExpanderGlyph(HierarchyRow row)
    {
        var chevron = row.Expander;
        if (chevron == null || chevron.IsDestroyed || row.Target == null || row.Target.IsDestroyed)
            return;
        bool hasChildren = HasVisibleChildren(row.Target);
        if (chevron.Enabled.Value != hasChildren)
            chevron.Enabled.Value = hasChildren;
        var shape = row.Expanded ? LookGlyph.Kind.ChevronDown : LookGlyph.Kind.ChevronRight;
        if (hasChildren && chevron.Shape.Value != shape)
            chevron.Shape.Value = shape;
        var branch = row.BranchLabel;
        string branchGlyph = hasChildren ? "↘" : "";
        if (branch != null && !branch.IsDestroyed && branch.Content.Value != branchGlyph)
            branch.Content.Value = branchGlyph;
    }

    private void SubscribeRow(HierarchyRow row)
    {
        var target = row.Target;
        row.ChildAdded = (_, _) => QueueChildSync(row.TargetId);
        row.ChildRemoved = (_, _) => QueueChildSync(row.TargetId);
        row.OrderChanged = _ => QueueChildSync(row.Parent?.TargetId ?? 0);
        row.ActiveChanged = _ =>
        {
            using var keep = Upkeep();
            RefreshRowTint(row);
        };
        row.PersistentChanged = _ =>
        {
            using var keep = Upkeep();
            RefreshRowTintTree(row);
        };
        row.NameChanged = value =>
        {
            RefreshTreeSearchSoon();
            using var keep = Upkeep();
            if (row.Label != null && !row.Label.IsDestroyed)
                row.Label.Content.Value = TreeName(value);
        };

        target.OnChildAdded += row.ChildAdded;
        target.OnChildRemoved += row.ChildRemoved;
        target.OrderOffsetChanged += row.OrderChanged;
        target.ActiveChanged += row.ActiveChanged;
        target.PersistentChanged += row.PersistentChanged;
        target.SlotName.OnChanged += row.NameChanged;
    }

    private static void UnsubscribeRow(HierarchyRow row)
    {
        var target = row.Target;
        if (target != null)
        {
            if (row.ChildAdded != null) target.OnChildAdded -= row.ChildAdded;
            if (row.ChildRemoved != null) target.OnChildRemoved -= row.ChildRemoved;
            if (row.OrderChanged != null) target.OrderOffsetChanged -= row.OrderChanged;
            if (row.ActiveChanged != null) target.ActiveChanged -= row.ActiveChanged;
            if (row.PersistentChanged != null) target.PersistentChanged -= row.PersistentChanged;
            if (row.NameChanged != null && target.SlotName != null)
                target.SlotName.OnChanged -= row.NameChanged;
        }
        row.ChildAdded = null;
        row.ChildRemoved = null;
        row.OrderChanged = null;
        row.ActiveChanged = null;
        row.PersistentChanged = null;
        row.NameChanged = null;
    }

    private void DestroyRow(HierarchyRow row)
    {
        var node = row.NodeSlot;
        UnregisterSubtree(row);
        if (node != null && !node.IsDestroyed)
            node.Destroy();
    }

    // forgets a row and its subtree, the slot destroy after takes the UI and this frees the subscriptions and the row budget
    private void UnregisterSubtree(HierarchyRow row)
    {
        for (int i = 0; i < row.Children.Count; i++)
            UnregisterSubtree(row.Children[i]);
        row.Children.Clear();
        UnsubscribeRow(row);
        if (_rows.TryGetValue(row.TargetId, out var mapped) && ReferenceEquals(mapped, row))
        {
            _rows.Remove(row.TargetId);
            _visibleRows--;
        }
        row.ChildContainer = null;
        row.OverflowRow = null;
        row.OverflowCount = 0;
    }

    private void ClearRows()
    {
        foreach (var row in _rows.Values)
        {
            UnsubscribeRow(row);
            row.Children.Clear();
        }
        _rows.Clear();
        _visibleRows = 0;
        _pendingChildSync.Clear();
        _syncScratch.Clear();
    }

    // a selection from outside the tree can sit under collapsed ancestors, expand only the chain from the displayed
    // root to it
    private void EnsureSelectionVisible()
    {
        var selected = Selected.Target;
        var root = Root.Target;
        if (selected == null || selected.IsDestroyed || root == null || root.IsDestroyed)
            return;
        if (_rows.ContainsKey(selected.ReferenceID.RawValue))
            return;

        bool underRoot = false;
        for (var s = selected; s != null; s = s.Parent)
        {
            if (ReferenceEquals(s, root))
            {
                underRoot = true;
                break;
            }
        }
        if (!underRoot)
            return;

        for (var s = selected.Parent; s != null; s = s.Parent)
        {
            ulong id = s.ReferenceID.RawValue;
            if (!IsExpanded(ExpandedSlots, id))
                ExpandedSlots.Add(id);
            if (ReferenceEquals(s, root))
                break;
        }
    }

    // sizer latches on direct child count and the tree has one top-level node so a collapse alone never re-pins, ffs -xlinka
    private void InvalidateContentHeight()
    {
        var container = _hierarchyContent.Target;
        if (container == null || container.IsDestroyed)
            return;
        container.GetComponent<ScrollContentSizer>()?.Invalidate();
    }

    // local-only children are render plumbing, canvas chunks and material caches
    private bool HasVisibleChildren(Slot slot)
    {
        foreach (var child in slot.Children)
        {
            if (ShowTreeChild(child))
                return true;
        }
        return false;
    }

    // right pane, the slots own member and action rows first then a section per component
    private void RebuildComponents()
    {
        var container = _componentsContent.Target;
        var selected = Selected.Target;
        if (container == null || container.IsDestroyed)
            return;

        var title = _selectedTitle.Target;
        if (title != null && !title.IsDestroyed)
            LocaleTextRegistry.Bind(title, selected == null ? InspectorLocale.NothingSelected : LocaleText.Plain(selected.SlotName.Value ?? "Slot"));

        UpdateHeaderActions(selected);

        ClearTitleSubscription();
        if (selected != null && !selected.IsDestroyed)
        {
            _titleNameField = selected.SlotName;
            _titleNameHandler = value =>
            {
                using var keep = Upkeep();
                var titleText = _selectedTitle.Target;
                if (titleText != null && !titleText.IsDestroyed)
                    LocaleTextRegistry.Bind(titleText, LocaleText.Plain(value ?? "Slot"));
            };
            _titleNameField.OnChanged += _titleNameHandler;
        }

        container.DestroyChildren();
        ForgetSections();
        if (selected == null || selected.IsDestroyed)
            return;
        _sectionsFor = selected;

        BuildConsentRows(container, selected);
        BuildSlotSection(container, selected);

        _builtOrder = OrderSignature(selected);
        foreach (var component in InspectedComponents(selected))
            _sections.Add(BuildSection(container, component, -1));
        RefreshLocalAccess(scanHierarchy: false);
    }

    private void BuildConsentRows(Slot container, Slot selected)
    {
        if (InspectorAccessView.HasBoundary(selected))
            InspectorAccessView.BuildStatusHost(container, Slot);
    }

    private void OnEditConsentChanged(World world, User who)
    {
        if (!IsDestroyed && ReferenceEquals(world, World))
        {
            RefreshLocalAccess();
            RefreshTreeSearchSoon();
        }
    }

    private IEnumerable<Component> InspectedComponents(Slot slot)
    {
        foreach (var component in OrderedComponents(slot))
        {
            if (component == null || component.IsDestroyed)
                continue;
            // class-level opt-out, render plumbing gets no section
            if (component.GetType().GetCustomAttribute<HideInInspectorAttribute>() != null)
                continue;
            yield return component;
        }
    }

    private bool HasInspectedComponents(Slot slot)
    {
        foreach (var _ in InspectedComponents(slot))
            return true;
        return false;
    }

    private void SetComponentsExpanded(Slot slot, bool expanded)
    {
        foreach (var component in InspectedComponents(slot))
        {
            ulong id = component.ReferenceID.RawValue;
            if (IsExpanded(ExpandedComponents, id) != expanded)
                ToggleExpanded(ExpandedComponents, id);
        }
    }

    private void UpdateHeaderActions(Slot? selected)
    {
        bool offer = selected != null && !selected.IsDestroyed && !selected.IsRootSlot;
        SetActionVisible(_insertParentButton.Target, offer);
        SetActionVisible(_duplicateButton.Target, offer);
        SetActionVisible(_destroyAssetsButton.Target, offer);
        SetActionVisible(_destroyButton.Target, offer);
        SetActionVisible(_focusButton.Target, selected != null && !selected.IsDestroyed && !ReferenceEquals(selected, Root.Target));
    }

    private static void SetActionVisible(Slot? button, bool visible)
    {
        if (button == null || button.IsDestroyed)
            return;
        if (button.ActiveSelf.Value != visible)
            button.ActiveSelf.Value = visible;
    }

    // slot rows Name, Parent, Tag, Active, Persistent, Position, Rotation, Scale, OrderOffset, axis legend above the
    // transform rows
    // then the transform and parenting actions
    private void BuildSlotSection(Slot container, Slot selected)
    {
        WorkerInspectorBuilder.BuildMemberRows(selected, container, Slot, name =>
        {
            if (name == "Position")
                BuildAxisLegend(container);
        });

        InspectorUI.FixedRow(container, "ResetRow", 34f, out var resetUi, Slot);
        InspectorUI.MemberLead(resetUi, InspectorLocale.Reset);
        InspectorUI.Columns(resetUi, "Buttons");
        InspectorLook.Button(resetUi, this, "resetpos", InspectorLocale.ResetPosition, 0f, "refresh");
        InspectorLook.Button(resetUi, this, "resetrot", InspectorLocale.ResetRotation, 0f, "refresh");
        InspectorLook.Button(resetUi, this, "resetscale", InspectorLocale.ResetScale, 0f, "refresh");
        resetUi.Ascend();

        InspectorUI.FixedRow(container, "ResetAllRow", InspectorUI.RowHeight, out var resetAllUi, Slot);
        InspectorLook.Button(resetAllUi, this, "resetall", InspectorLocale.ResetAll, 0f, "refresh");

        InspectorUI.FixedRow(container, "PivotRow", 34f, out var pivotUi, Slot);
        pivotUi.PushStyle();
        pivotUi.FlexibleWidth(1f);
        InspectorLook.Button(pivotUi, this, "pivot", InspectorLocale.CreatePivot, 0f, "package");
        pivotUi.PopStyle();

        InspectorUI.FixedRow(container, "FocusRow", 34f, out var focusUi, Slot);
        InspectorLook.Button(focusUi, this, "jumpto", InspectorLocale.JumpTo, 0f, "location");
        InspectorLook.Button(focusUi, this, "bringto", InspectorLocale.BringTo, 0f, "move");

        InspectorUI.FixedRow(container, "ParentRow", 34f, out var parentUi, Slot);
        InspectorUI.MemberLead(parentUi, InspectorLocale.ParentUnder);
        InspectorUI.Columns(parentUi, "Buttons");
        InspectorLook.Button(parentUi, this, "parentuser", InspectorLocale.ParentUser, 0f, "avatar");
        InspectorLook.Button(parentUi, this, "parentroot", InspectorLocale.ParentRoot, 0f, "worlds");
        parentUi.Ascend();

        // last, right above the sections it opens and closes. built either way and hidden over none so the first
        // component added shows it without a rebuild
        var componentsRow = InspectorUI.FixedRow(container, "ComponentsRow", 34f, out var componentsUi, Slot);
        InspectorUI.MemberLead(componentsUi, InspectorLocale.Components);
        InspectorUI.Columns(componentsUi, "Buttons");
        InspectorLook.Button(componentsUi, this, "expandall", InspectorLocale.ExpandAll, 0f, "chevron-down");
        InspectorLook.Button(componentsUi, this, "collapseall", InspectorLocale.CollapseAll, 0f, "forward");
        componentsUi.Ascend();
        componentsRow.ActiveSelf.Value = HasInspectedComponents(selected);
        _componentsRow = componentsRow;
    }

    // X red, Y green, Z blue, each centred over its vector column
    // same lead and columns as a member row so the letters stay over the fields at any panel width
    private void BuildAxisLegend(Slot container)
    {
        InspectorUI.FixedRow(container, "AxisLegend", 24f, out var ui, Slot);
        InspectorUI.MemberLead(ui);
        InspectorUI.Columns(ui, "Axes");
        AddAxisLabel(ui, "X", InspectorUI.AxisXColor);
        AddAxisLabel(ui, "Y", InspectorUI.AxisYColor);
        AddAxisLabel(ui, "Z", InspectorUI.AxisZColor);
        ui.Ascend();
    }

    private static void AddAxisLabel(UIBuilder ui, string label, color tint)
    {
        ui.PushStyle();
        ui.FlexibleWidth(1f);
        var text = ui.Text(label, InspectorUI.FontSize - 2f, tint);
        InspectorUI.FillParent(text.RectTransform!);
        text.HorizontalAlignment.Value = TextHorizontalAlignment.Center;
        text.VerticalAlignment.Value = TextVerticalAlignment.Bottom;
        InspectorLook.Embolden(text, ui.Root);
        ui.PopStyle();
    }

    internal static bool IsExpanded(SyncFieldList<ulong> list, ulong id)
    {
        foreach (var value in list)
        {
            if (value == id)
                return true;
        }
        return false;
    }

    private static void ToggleExpanded(SyncFieldList<ulong> list, ulong id)
    {
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i] == id)
            {
                list.RemoveAt(i);
                return;
            }
        }
        list.Add(id);
    }

    public void HandleInspectorAction(string argument, UIInteractionContext context)
    {
        var actor = InspectorAccessView.Actor(World, context.Actor);
        if (!AllowsInspectorAction(argument, actor))
            return;
        if (TryConfirmDestructiveAction(argument, context))
            return;
        _actionActor = actor;
        try
        {
            HandleInspectorAction(argument);
        }
        finally
        {
            _actionActor = null;
        }
    }

    private bool CanSelectHierarchySlot(Slot? target, User? actor)
    {
        var root = Root.Target;
        var hierarchy = _hierarchyContent.Target;
        if (target == null || target.IsDestroyed || target.World != World || root == null || hierarchy == null)
            return false;
        bool inside = ReferenceEquals(target, root);
        for (var at = target.Parent; !inside && at != null; at = at.Parent)
        {
            if (!Looks(at, actor))
                return false;
            inside = ReferenceEquals(at, root);
        }
        if (!inside)
            return false;
        foreach (var source in hierarchy.GetComponentsInChildren<ReferenceGripSource>())
            if (source.Slot.IsActive && ReferenceEquals(source.Target.Target, target))
                return true;
        return false;
    }

    private bool AllowsInspectorAction(string argument, User? actor)
    {
        if (argument is "askedit" or "rootup")
            return true;
        if (argument.StartsWith("select:", StringComparison.Ordinal))
            return ulong.TryParse(argument[7..], out var selectedId)
                && CanSelectHierarchySlot(World?.ReferenceController?.GetObjectOrNull(new RefID(selectedId)) as Slot, actor);
        int prefix = argument.StartsWith("expand:", StringComparison.Ordinal) ? 7
            : argument.StartsWith("branch:", StringComparison.Ordinal) ? 7
            : argument.StartsWith("more:", StringComparison.Ordinal) ? 5 : 0;
        if (prefix != 0)
        {
            var target = ulong.TryParse(argument[prefix..], out var targetId)
                ? World?.ReferenceController?.GetObjectOrNull(new RefID(targetId)) as Slot : null;
            return CanSelectHierarchySlot(target, actor) && Looks(target, actor);
        }
        if (argument is "rootobject" or "focus" or "clearsearch" || argument.StartsWith("comp:", StringComparison.Ordinal)
            || argument.StartsWith("scroll:", StringComparison.Ordinal) || argument.StartsWith("tab:", StringComparison.Ordinal)
            || argument is HistoryBack or HistoryForward)
            return Looks(Selected.Target, actor) && Looks(Root.Target, actor);
        return !InspectorAccessView.Refuses(Selected.Target, actor) && !InspectorAccessView.Refuses(Root.Target, actor);
    }

    // view only lets its viewer move about their own inspector over the person, opening rows and components to read.
    // never on a panel the person shows to everyone, and nothing that changes anything - xlinka
    private bool Looks(Slot? slot, User? actor)
        => !InspectorAccessView.Refuses(slot, actor)
           || InspectorAccessView.LookGranted(slot, actor) && !SessionEditConsent.Shows(LookOwner(), this);

    private static readonly float[] DestroyConfirmFill = { 0.48f, 0.15f, 0.18f, 0.92f };

    // the slot or component pressed for goes into the confirmed action by id so a selection change before the confirm
    // cant redirect it
    // a press always confirms first, an open menu gets replaced by the question and with no menu to put it on nothing
    // gets destroyed -xlinka
    private bool TryConfirmDestructiveAction(string argument, UIInteractionContext context)
    {
        string? title = null;
        string confirmed = argument;
        if (argument is "destroy" or "destroyassets")
        {
            var selected = Selected.Target;
            if (selected == null || selected.IsDestroyed || selected.IsRootSlot)
                return true;
            confirmed = $"{argument}:{selected.ReferenceID.RawValue}";
            // the menu is the presser's own, it reads in the presser's language
            string name = selected.SlotName.Value ?? InspectorLocale.UnnamedSlot.Resolve();
            title = (argument == "destroy"
                ? InspectorLocale.ConfirmDestroy(name)
                : InspectorLocale.ConfirmDestroyKeepAssets(name)).Resolve();
        }
        else if (argument.StartsWith("remove:", StringComparison.Ordinal) && ulong.TryParse(argument[7..], out ulong id))
        {
            var component = World?.ReferenceController?.GetObjectOrNull(new RefID(id)) as Component;
            title = InspectorLocale.ConfirmDestroy(component != null ? EditorRowBuilder.NiceTypeName(component.GetType()) : InspectorLocale.UnknownComponent.Resolve()).Resolve();
        }
        if (title == null)
            return false;

        var actor = InspectorAccessView.Actor(World, context.Actor);
        var menu = UI.ContextMenuSystem.Of(actor?.Root?.Slot);
        if (menu == null)
            return true;
        if (menu.IsShown)
            menu.Close();

        var ctx = MemberActionsRelay.BuildMenuContext(this, actor);
        menu.OpenConfirm(title, InspectorLocale.Destroy.Resolve(), DestroyConfirmFill,
            () => { if (!IsDestroyed) HandleInspectorAction(confirmed); }, ctx, icon: "trash", destructive: true);
        return true;
    }

    public void HandleInspectorAction(string argument)
    {
        try
        {
            HandleInspectorActionCore(argument);
        }
        catch (UnauthorizedAccessException ex)
        {
            // gate already logged the denial with actor and target. escaping here turns a refused click into a panel-wide
            // error
            Lumora.Core.Logging.Logger.Warn($"Inspector: '{argument}' refused: {ex.Message}");
        }
    }

    private void HandleInspectorActionCore(string argument)
    {
        if (string.IsNullOrEmpty(argument))
            return;

        var actor = _actionActor ?? InspectorAccessView.Actor(World);
        if (!AllowsInspectorAction(argument, actor))
            return;

        if (HandleWorkspaceAction(argument, _actionActor ?? World?.LocalUser))
            return;

        if (argument == "clearsearch")
        {
            ++_searchRevision;
            if (_treeSearch.Target is { IsDestroyed: false } input)
                input.Text.Value = string.Empty;
            SetTreeQuery(string.Empty, actor);
            return;
        }

        if (argument.StartsWith("expand:", StringComparison.Ordinal) && ulong.TryParse(argument[7..], out ulong slotId))
        {
            // refuse the toggle rather than park a dead id in the list
            if (World?.ReferenceController?.GetObjectOrNull(new RefID(slotId)) is Slot expandTarget
                && (!Searching || World.IsAuthority) && !HasVisibleChildren(expandTarget))
                return;
            // the list's change event drives the reconcile, which expands or collapses THAT row
            ToggleExpanded(Searching ? _searchCollapsed : ExpandedSlots, slotId);
            RunApplyChangesSafe();
            return;
        }
        if (argument.StartsWith("more:", StringComparison.Ordinal) && ulong.TryParse(argument[5..], out ulong pagedId))
        {
            VisiblePages.Add(pagedId);
            RunApplyChangesSafe();
            return;
        }
        if (argument.StartsWith("select:", StringComparison.Ordinal) && ulong.TryParse(argument[7..], out ulong selId))
        {
            if (World?.ReferenceController?.GetObjectOrNull(new RefID(selId)) is Slot slot)
                Selected.Target = slot;
            RunApplyChangesSafe();
            return;
        }
        if (argument.StartsWith("comp:", StringComparison.Ordinal) && ulong.TryParse(argument[5..], out ulong compId))
        {
            ToggleExpanded(ExpandedComponents, compId);
            _componentsDirty = true;
            RunApplyChangesSafe();
            return;
        }
        if (argument.StartsWith("remove:", StringComparison.Ordinal) && ulong.TryParse(argument[7..], out ulong remId))
        {
            // serialize then destroy so the X is undoable, the batch re-attaches + loads the state back
            if (World?.ReferenceController?.GetObjectOrNull(new RefID(remId)) is Component component
                && !WorldConfigLock.IsConfigComponent(component) && component is not UI.ContextMenuSystem { IsPersonsMenu: true })
                ComponentUndo.RecordDestroy(this, component);
            _componentsDirty = true;
            RunApplyChangesSafe();
            return;
        }
        if (argument.StartsWith("gizmo:", StringComparison.Ordinal) && ulong.TryParse(argument[6..], out ulong gizId))
        {
            // explicit only, selecting never spawns these, the header button is the only way in and out
            // the pressers own rig, the chip lights for each viewer on their own, see ComponentGizmoLight
            if (World?.ReferenceController?.GetObjectOrNull(new RefID(gizId)) is Component gizmoTarget)
                Gizmos.GizmoHelper.ToggleComponentGizmo(gizmoTarget);
            return;
        }
        if ((argument.StartsWith("destroy:", StringComparison.Ordinal) || argument.StartsWith("destroyassets:", StringComparison.Ordinal))
            && ulong.TryParse(argument[(argument.IndexOf(':') + 1)..], out ulong doomedId))
        {
            if (World?.ReferenceController?.GetObjectOrNull(new RefID(doomedId)) is Slot doomed)
                DestroySlot(doomed, keepAssets: argument.StartsWith("destroyassets:", StringComparison.Ordinal));
            _componentsDirty = true;
            RunApplyChangesSafe();
            return;
        }
        if (argument.StartsWith("dupcomp:", StringComparison.Ordinal) && ulong.TryParse(argument[8..], out ulong dupId))
        {
            if (World?.ReferenceController?.GetObjectOrNull(new RefID(dupId)) is Component source
                && source.Slot != null && !source.Slot.IsDestroyed
                && !WorldConfigLock.IsConfigComponent(source))
            {
                if (source.Slot.DuplicateComponent(source) is { } clone)
                    ComponentUndo.RecordAttach(this, clone);
            }
            _componentsDirty = true;
            RunApplyChangesSafe();
            return;
        }

        switch (argument)
        {
            case "askedit":
                {
                    var world = World;
                    var person = SessionEditConsent.PersonOf(Selected.Target, world?.LocalUser);
                    if (world != null && person != null)
                        SessionEditConsent.Ask(world, person);
                    return;
                }
            case "rootup":
                {
                    var root = Root.Target;
                    if (root == null || root.IsRootSlot || root.Parent == null) return;
                    Root.Target = root.Parent;
                    break;
                }
            case "rootobject":
                {
                    // straight to the object the selection is part of, the one the selection line names. pressed there it
                    // steps out to the object around it (issue 359) - xlinka
                    var start = Selected.Target is { IsDestroyed: false } picked ? picked : Root.Target;
                    var target = ObjectRootOf(start);
                    if (target != null && ReferenceEquals(target, Root.Target) && ReferenceEquals(target, Selected.Target))
                        target = ObjectRootOf(target.Parent);
                    if (target == null || target.IsRootSlot || IsHiddenFromTree(target) || !Looks(target, actor))
                        return;
                    Root.Target = target;
                    Selected.Target = target;
                    break;
                }
            case "focus":
                {
                    // selected slot becomes this tab's hierarchy root, like a new tab without the tab. ↑ Up walks back out
                    var selected = Selected.Target;
                    if (selected == null || selected.IsDestroyed || ReferenceEquals(selected, Root.Target)
                        || RefuseProtected(selected, "focus"))
                        return;
                    Root.Target = selected;
                    break;
                }
            case "addchild":
                {
                    var selected = Selected.Target;
                    if (selected == null) return;
                    var child = selected.AddSlot("Slot");
                    RecordUndo(SlotExistenceUndoBatch.Created(World, new[] { child }, UndoLocale.AddChild));
                    if (!IsExpanded(ExpandedSlots, selected.ReferenceID.RawValue))
                        ExpandedSlots.Add(selected.ReferenceID.RawValue);
                    Selected.Target = child;
                    break;
                }
            case "insertparent":
                {
                    InsertParentAboveSelected();
                    break;
                }
            case "pivot":
                {
                    CreatePivotAboveSelected();
                    break;
                }
            case "duplicate":
                {
                    var selected = Selected.Target;
                    if (selected == null || selected == Root.Target || selected.IsRootSlot) return;
                    if (Security.ItemSeals.RefusesHere(selected, Security.SealRule.SaveCopy)) return;
                    // the copy is its maker's own, and an own object saves freely
                    if (PublishedWorldCopies.RefusesObject(selected, _actionActor ?? World?.LocalUser, out var copyRefusal))
                    {
                        Interaction.ToolNotice.Say(World, PublishedWorldCopies.RefusedShort.Resolve(), copyRefusal ?? string.Empty);
                        return;
                    }
                    var copy = selected.Duplicate();
                    if (copy == null) return;
                    RecordUndo(SlotExistenceUndoBatch.Created(World, new[] { copy }, UndoLocale.Duplicate));
                    Selected.Target = copy;
                    break;
                }
            case "destroy":
            case "destroyassets":
                // only ever through the confirm, which names its slot, destroy:<id>
                return;
            case "expandall":
            case "collapseall":
                {
                    var selected = Selected.Target;
                    if (selected == null || selected.IsDestroyed) return;
                    SetComponentsExpanded(selected, argument == "expandall");
                    _componentsDirty = true;
                    RunApplyChangesSafe();
                    return;
                }
            case "resetpos":
                {
                    // editors watch the field and refresh in place, no rebuild
                    var selected = Selected.Target;
                    if (selected == null || selected.IsRootSlot) return;
                    var undo = SlotTransformUndoBatch.Begin(selected, UndoLocale.ResetPosition);
                    selected.LocalPosition.Value = float3.Zero;
                    RecordUndo(undo?.Commit());
                    return;
                }
            case "resetrot":
                {
                    var selected = Selected.Target;
                    if (selected == null || selected.IsRootSlot) return;
                    var undo = SlotTransformUndoBatch.Begin(selected, UndoLocale.ResetRotation);
                    selected.LocalRotation.Value = floatQ.Identity;
                    RecordUndo(undo?.Commit());
                    return;
                }
            case "resetscale":
                {
                    var selected = Selected.Target;
                    if (selected == null || selected.IsRootSlot) return;
                    var undo = SlotTransformUndoBatch.Begin(selected, UndoLocale.ResetScale);
                    selected.LocalScale.Value = float3.One;
                    RecordUndo(undo?.Commit());
                    return;
                }
            case "resetall":
                {
                    var selected = Selected.Target;
                    if (selected == null || selected.IsRootSlot) return;
                    var undo = SlotTransformUndoBatch.Begin(selected, UndoLocale.ResetTransform);
                    selected.LocalPosition.Value = float3.Zero;
                    selected.LocalRotation.Value = floatQ.Identity;
                    selected.LocalScale.Value = float3.One;
                    RecordUndo(undo?.Commit());
                    return;
                }
            case "jumpto":
                {
                    JumpToSelected();
                    return;
                }
            case "bringto":
                {
                    var selected = Selected.Target;
                    var head = World?.LocalUser?.Root?.HeadSlot;
                    if (selected == null || selected.IsRootSlot || head == null) return;
                    var undo = SlotTransformUndoBatch.Begin(selected, UndoLocale.BringTo);
                    var forward = head.GlobalRotation * float3.Backward; // view forward is -Z
                    selected.GlobalPosition = head.GlobalPosition + forward * 0.6f;
                    RecordUndo(undo?.Commit());
                    return;
                }
            case "parentuser":
                {
                    ReparentSelected(World?.LocalUser?.Root?.Slot, InspectorLocale.UndoParentUser);
                    break;
                }
            case "parentroot":
                {
                    ReparentSelected(World?.RootSlot, InspectorLocale.UndoParentRoot);
                    break;
                }
            case "attach":
                {
                    var selected = Selected.Target;
                    if (selected == null) return;
                    var existing = _selector.Target;
                    if (existing != null && !existing.IsDestroyed)
                        existing.TargetSlot.Target = selected;
                    else
                        _selector.Target = ComponentSelectorPanel.Spawn(this, selected, _selectorCategory);
                    return;
                }
        }
        // no hierarchy flag, every structural edit above like add child, duplicate, destroy, reparent, insert parent
        // and pivot reaches the tree as a child add/remove on the row
        // a new ROOT is the exception, Roots own changed flag handles it
        _componentsDirty = true;
        RunApplyChangesSafe();
    }

    private void DestroySlot(Slot selected, bool keepAssets)
    {
        if (selected.IsDestroyed || selected.IsRootSlot)
            return;
        // refused here is refused on the host too, the person pressing it hears why instead of a log line - xlinka
        bool mine = ReferenceEquals(_actionActor ?? World?.LocalUser, World?.LocalUser);
        if (Interaction.DeleteRefusal.Refuses(selected, tell: mine))
            return;
        if (mine)
            Interaction.DeleteRefusal.Watch(selected);
        var parent = selected.Parent;
        bool shown = Selected.Target is { } current && (ReferenceEquals(current, selected) || current.IsDescendantOf(selected));
        // a focused slot is the tabs own root, the tab walks out to its parent first like Up does or the root going
        // would close it
        // and walks back in when the destroy is refused -xlinka
        var root = Root.Target;
        bool rooted = root != null && parent != null && (ReferenceEquals(root, selected) || root.IsDescendantOf(selected));
        if (rooted)
            Root.Target = parent!;
        var manager = FindUndoManager();
        bool held = ObjectAssetHolders.HolderAround(selected) != null;
        try
        {
            if (keepAssets)
            {
                // the recording variant snapshots the object first so the step reverses, when it declines the plain strip
                // runs instead so the button is never dead
                var batch = manager != null ? PreserveAssetsUndoBatch.Perform(selected) : null;
                if (batch != null)
                    manager!.Record(batch);
                else
                    selected.DestroyPreservingAssets();
            }
            else
            {
                // destroyed for real either way, with an undo manager the batch keeps a snapshot to rebuild from
                var batch = manager != null ? SlotExistenceUndoBatch.DestroyThroughPen(World, new[] { selected }) : null;
                if (batch != null)
                    manager!.Record(batch);
                else
                    selected.Destroy();
            }
        }
        finally
        {
            if (rooted && !selected.IsDestroyed && !UndoGraveyard.Holds(selected))
                Root.Target = root;
        }
        if (held && ReferenceEquals(_actionActor ?? World?.LocalUser, World?.LocalUser))
            ObjectAssetHolders.SayStillUsed(selected);
        if (shown)
            Selected.Target = parent;
    }

    // keeps the world pose while changing parent
    private void ReparentSelected(Slot? newParent, LocaleText description)
    {
        var selected = Selected.Target;
        if (selected == null || newParent == null || selected.IsRootSlot)
            return;
        if (newParent == selected || newParent.IsDescendantOf(selected))
            return;
        var undo = SlotTransformUndoBatch.Begin(selected, description);
        selected.SetParent(newParent, preserveGlobalTransform: true);
        RecordUndo(undo?.Commit());
    }

    // new parent at the selected slot's exact pose, the slot's local transform goes to identity under it
    private void InsertParentAboveSelected()
    {
        var target = Selected.Target;
        if (target == null || target.IsRootSlot || target.Parent == null)
            return;

        var wrapper = target.Parent.AddSlot(target.SlotName.Value + " - Parent");
        wrapper.LocalPosition.Value = target.LocalPosition.Value;
        wrapper.LocalRotation.Value = target.LocalRotation.Value;
        wrapper.LocalScale.Value = target.LocalScale.Value;

        using (BeginUndoBatch(UndoLocale.InsertParent))
        {
            RecordUndo(SlotExistenceUndoBatch.Created(World, new[] { wrapper }, UndoLocale.InsertParent));
            var move = SlotTransformUndoBatch.Begin(target, UndoLocale.InsertParent);
            target.SetParent(wrapper);
            target.LocalPosition.Value = float3.Zero;
            target.LocalRotation.Value = floatQ.Identity;
            target.LocalScale.Value = float3.One;
            RecordUndo(move?.Commit());
        }

        if (Root.Target == target)
            Root.Target = wrapper;
        Selected.Target = wrapper;
    }

    // new parent at the centre of the subtree's visual bounds, object stays put
    // so grab/scale/rotate work around the middle, not the authored origin
    private void CreatePivotAboveSelected()
    {
        var target = Selected.Target;
        if (target == null || target.IsRootSlot || target.Parent == null)
            return;
        if (!SlotBoundsHelper.TryComputeWorldBounds(target, out var bounds))
            return;
        var center = bounds.Center;
        if (float3.DistanceSquared(center, target.GlobalPosition) < 1e-10f)
            return;

        var wrapper = target.Parent.AddSlot(target.SlotName.Value + " - Pivot");
        wrapper.GlobalPosition = center;
        wrapper.GlobalRotation = target.GlobalRotation;

        using (BeginUndoBatch(UndoLocale.CreatePivot))
        {
            RecordUndo(SlotExistenceUndoBatch.Created(World, new[] { wrapper }, UndoLocale.CreatePivot));
            var move = SlotTransformUndoBatch.Begin(target, UndoLocale.CreatePivot);
            target.SetParent(wrapper, preserveGlobalTransform: true);
            RecordUndo(move?.Commit());
        }

        if (Root.Target == target)
            Root.Target = wrapper;
        Selected.Target = wrapper;
    }

    // through the character controller so physics state stays coherent
    private void JumpToSelected()
    {
        var selected = Selected.Target;
        var userRoot = World?.LocalUser?.Root;
        if (selected == null || userRoot == null)
            return;
        var character = userRoot.GetRegisteredComponent<CharacterController>();
        if (character == null)
            return;

        var away = userRoot.Slot.GlobalPosition - selected.GlobalPosition;
        away.y = 0f;
        away = away.LengthSquared > 1e-6f ? away.Normalized : float3.Backward;
        character.Teleport(selected.GlobalPosition + away * 1.5f);
    }

    private UndoManager? FindUndoManager()
        => OwnParts.Component<UndoManager>(World?.LocalUser?.Root?.Slot);

    private UndoBatchScope BeginUndoBatch(LocaleText description)
    {
        var manager = FindUndoManager();
        return manager != null ? manager.BeginBatch(description) : default;
    }

    private void RecordUndo(IUndoBatch? batch)
    {
        if (batch != null)
            FindUndoManager()?.Record(batch);
    }

    // selector calls this after attaching so the component list refreshes
    public void MarkListsDirty()
    {
        // attaching a component can't change the slot tree, slots it spawns arrive as child events on their row
        _componentsDirty = true;
        RunApplyChangesSafe();
    }

    // category the last selector closed on, the next one opens there
    // plain field since closing one selector and opening the next both run on the pressers machine
    private string _selectorCategory = "";

    internal void RememberSelectorCategory(string? path) => _selectorCategory = path ?? "";

    private void RunApplyChangesSafe()
    {
        // rebuild runs in OnChanges on the authority. every action path above changed a synced member, which marks
        // this dirty on all peers
        MarkChangeDirty();
    }
}
