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
        public Text? ExpanderLabel;
        public Text? BranchLabel;
        public Image? Background;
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
        if (Security.ItemSeals.RefusesHere(rootTarget, Security.SealRule.Inspect, inside: true))
        {
            Logging.Logger.Log($"SceneInspectorPanel: refusing to {what} on '{rootTarget!.SlotName.Value}': it has Avatar Protection");
            return true;
        }
        if (!ImmutableComponent.IsProtected(rootTarget))
            return false;
        Logging.Logger.Log($"SceneInspectorPanel: refusing to {what} on '{rootTarget!.SlotName.Value}' - protected by ImmutableComponent");
        return true;
    }

    // seal gate viewer, pinned user else opener. authority builds all rows so the local user cant be the test
    private User? Viewer
        => Slot?.GetComponent<PanelWorkspace>()?.PinnedUser.Target ?? Security.ItemSeals.BringerOf(Slot);

    private bool SealedFromViewer(Slot? target, out string? reason)
    {
        reason = null;
        return target != null && Security.ItemSeals.JudgeInside(target, Viewer?.AccountId.Value, Security.SealRule.Inspect, out reason, out _)
            == Security.SealVerdict.Refused;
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

        var shell = Slot.GetOrAttachComponent<PanelShell>();
        shell.SetTitle(InspectorLocale.Title);
        // tall narrow portrait, more rows at once without hogging the view
        // content scrolls on overflow anyway, bounded viewport -xlinka
        shell.Size.Value = new float2(1000f, 1360f);
        theme.ApplyTo(shell);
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
        SessionEditConsent.Changed += OnEditConsentChanged;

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
        foreach (var id in TreePages)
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
        // a slot under a collapsed or missing row resolves to no row and costs nothing
        QueueChildSync(slot.Parent?.ReferenceID.RawValue ?? 0);
    }

    private void OnWorldSlotRemoved(Slot slot)
    {
        // same filters as OnWorldSlotAdded, local slots churn constantly and destroying one mustnt re-tessellate
        if (slot == null || IsUiChrome(slot) || IsHiddenFromTree(slot) || !IsUnderDisplayedRoot(slot))
            return;

        // RawTarget cos a destroyed refs Target already reads null here
        // deferred, it fires mid slot-removal and closing inline would re-enter the event
        var root = Root.RawTarget;
        if (root != null && (ReferenceEquals(root, slot) || root.IsDestroyed))
        {
            if (World?.IsAuthority == true)
                World.RunSynchronously(CloseActiveTabOrPanel);
            return;
        }

        // a destroyed selection leaves a dead detail pane, fall back to the displayed root
        var selected = Selected.Target;
        if (selected != null && (selected == slot || selected.IsDescendantOf(slot)))
        {
            SelectForUpkeep(Root.Target);
            _componentsDirty = true;
        }
        // slot is off its parents child list by now so the parents reconcile drops that one row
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
    private void OnSelectedMoved(Slot slot)
    {
        if (UndoGraveyard.Holds(slot))
            MarkChangeDirty();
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
        vLayout.ForceExpandWidth.Value = true;
        vLayout.ForceExpandHeight.Value = false;

        BuildHeaderBar();
        BuildSelectionRow(page);

        // destructive actions at the far end, away from the everyday ones
        InspectorUI.FixedRow(page, "Actions", ChromeRowHeight, out var actionsUi, Slot);
        actionsUi.FontSize(ChromeFontSize);
        InspectorUI.RelayButton(actionsUi, this, "addchild", InspectorLocale.AddChild, 74f);
        _insertParentButton.Target = InspectorUI.RelayButton(actionsUi, this, "insertparent", InspectorLocale.AddParent, 84f).Slot;
        _duplicateButton.Target = InspectorUI.RelayButton(actionsUi, this, "duplicate", InspectorLocale.Duplicate, 88f).Slot;
        actionsUi.PushStyle().FlexibleWidth(1f);
        actionsUi.Empty("Spacer");
        actionsUi.PopStyle();
        _focusButton.Target = InspectorUI.RelayButton(actionsUi, this, "focus", InspectorLocale.Focus, 68f).Slot;
        actionsUi.PushStyle().TextColor(InspectorUI.DangerColor);
        _destroyAssetsButton.Target = InspectorUI.RelayButton(actionsUi, this, "destroyassets", InspectorLocale.DestroyKeepAssets, 160f).Slot;
        _destroyButton.Target = InspectorUI.RelayButton(actionsUi, this, "destroy", InspectorLocale.Destroy, 76f).Slot;
        actionsUi.PopStyle();

        var bodyRow = page.AddSlot("Body");
        bodyRow.AttachComponent<RectTransform>();
        var bodyLE = bodyRow.AttachComponent<LayoutElement>();
        bodyLE.FlexibleHeight.Value = 1f;
        bodyLE.MinHeight.Value = 400f;
        var bodyLayout = bodyRow.AttachComponent<HorizontalLayout>();
        bodyLayout.Spacing.Value = 4f;
        bodyLayout.ForceExpandHeight.Value = true;
        bodyLayout.ForceExpandWidth.Value = false;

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
        leftCol.AttachComponent<GraphicChunkRoot>();
        var leftLayout = leftCol.AttachComponent<VerticalLayout>();
        leftLayout.Spacing.Value = 2f;
        leftLayout.PaddingLeft.Value = 4f;
        leftLayout.PaddingRight.Value = 4f;
        leftLayout.PaddingTop.Value = 4f;
        leftLayout.PaddingBottom.Value = 4f;
        leftLayout.ForceExpandWidth.Value = true;
        leftLayout.ForceExpandHeight.Value = false;

        InspectorUI.FixedRow(leftCol, "RootRow", 30f, out var rootUi, Slot);
        _rootTitle.Target = ClippedLabel(rootUi, "Root", 1f, ChromeFontSize, InspectorUI.MutedColor, TextHorizontalAlignment.Left);
        rootUi.PushStyle().FontSize(ChromeFontSize);
        InspectorUI.RelayButton(rootUi, this, "rootup", InspectorLocale.Up, 56f);
        rootUi.PopStyle();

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
        rightCol.AttachComponent<GraphicChunkRoot>();
        rightCol.AttachComponent<InspectorComponentReceiver>().Panel.Target = this;
        var rightLayout = rightCol.AttachComponent<VerticalLayout>();
        rightLayout.Spacing.Value = 3f;
        rightLayout.PaddingLeft.Value = 4f;
        rightLayout.PaddingRight.Value = 4f;
        rightLayout.PaddingTop.Value = 4f;
        rightLayout.PaddingBottom.Value = 4f;
        rightLayout.ForceExpandWidth.Value = true;
        rightLayout.ForceExpandHeight.Value = false;

        _componentsContent.Target = BuildScrollList(rightCol, "Sections", SectionSpacing, tree: false);

        // right padding keeps the button off the resize corner
        var footer = InspectorUI.FixedRow(page, "Footer", ChromeRowHeight + 4f, out var footerUi, Slot);
        footer.GetComponent<HorizontalLayout>()!.PaddingRight.Value = 36f;
        footerUi.PushStyle();
        footerUi.FlexibleWidth(1f);
        InspectorUI.RelayButton(footerUi, this, "attach", InspectorLocale.Attach, 0f);
        footerUi.PopStyle();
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
        contentLayout.ForceExpandWidth.Value = true;
        contentLayout.ForceExpandHeight.Value = false;
        return content.Slot;
    }

    private Lumora.Warden.PermissionEngine.UpkeepScope? Upkeep() => World?.DataModelPermissions?.EnterUiUpkeep(this);

    public override void OnChanges()
    {
        base.OnChanges();
        if (InspectorLock.Holds(this))
            return;
        UpdateSelectionGizmo();
        if (World?.IsAuthority != true)
            return;
        using var keep = Upkeep();

        // parked by a scripted undo counts as destroyed, the tab closes and the selection falls back
        if (Root.Target is { } parkedRoot && UndoGraveyard.Holds(parkedRoot))
        {
            World.RunSynchronously(CloseActiveTabOrPanel);
            return;
        }
        if (Selected.Target is { } parked && UndoGraveyard.Holds(parked))
            SelectForUpkeep(Root.Target);

        bool tabChanged = ActiveTab.GetWasChangedAndClear();
        bool selectionChanged = Selected.GetWasChangedAndClear();
        if (tabChanged)
            _hierarchyDirty = _componentsDirty = _paneRebuild = true;
        if (selectionChanged)
        {
            _componentsDirty = _paneRebuild = true;
            UpdateComponentSubscription();
            if (_selector.Target is { IsDestroyed: false } selector)
                SetRef(selector.TargetSlot, Selected.Target);
        }
        if (Root.GetWasChangedAndClear())
        {
            _hierarchyDirty = true;
            UpdateHeaderActions(Selected.Target);
        }

        // only a DIFFERENT tree, root change or "Up", fully rebuilds, everything below reconciles the rows that moved
        if (_hierarchyDirty)
        {
            _hierarchyDirty = false;
            RebuildHierarchy();
        }
        bool restoredSelection = tabChanged && ReferenceEquals(Selected.Target, ActiveTab.Target?.Selected.Target);
        if (selectionChanged && !restoredSelection)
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
            foreach (var id in TreePages)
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
        // pages belong to the tree that was showing, a new root starts at one page per branch
        if (TreePages.Count > 0)
            TreePages.Clear();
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
            if (previous.Background != null && !previous.Background.IsDestroyed)
                previous.Background.Tint.Value = color.Transparent;
            if (previous.Label != null && !previous.Label.IsDestroyed)
                previous.Label.Color.Value = previous.BaseColor;
        }
        if (_rows.TryGetValue(newId, out var current))
        {
            if (current.Background != null && !current.Background.IsDestroyed)
                current.Background.Tint.Value = InspectorUI.SelectionColor;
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
            bool wanted = row.Depth == 0 || IsExpanded(ExpandedSlots, row.TargetId);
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
        layout.ForceExpandWidth.Value = true;
        layout.ForceExpandHeight.Value = false;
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
        if (!HasVisibleChildren(target) || SealedFromViewer(target, out _))
        {
            // expanded with nothing under it means no container, or the node layout spacing opens a gap under the row
            DropChildContainer(row);
            return;
        }
        if (row.ChildContainer == null || row.ChildContainer.IsDestroyed)
            row.ChildContainer = CreateChildContainer(row.NodeSlot);
        var container = row.ChildContainer;

        // rows follow scene order, the child list already is that on every machine
        var ordered = new List<Slot>();
        foreach (var child in target.Children)
        {
            if (!IsHiddenFromTree(child))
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
        nodeLayout.ForceExpandWidth.Value = true;
        nodeLayout.ForceExpandHeight.Value = false;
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

        if (depth == 0 || IsExpanded(ExpandedSlots, row.TargetId))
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
        var rowBackground = rowSlot.AttachComponent<Image>();
        rowBackground.Tint.Value = color.Transparent;
        rowBackground.CornerRadius.Value = DashTheme.RadiusChip;
        row.Background = rowBackground;
        rowSlot.GetComponent<HorizontalLayout>()!.PaddingLeft.Value = 4f + IndentFor(row.Depth);

        // the ≡ cell at the end of the row pulls the slot's card
        var rowSource = rowSlot.AttachComponent<ReferenceProxySource>();
        rowSource.Target.Target = target;

        // dropping a slot card on the row reparents it under this one, undoable
        var reparent = rowSlot.AttachComponent<SlotReparentReceiver>();
        reparent.NewParent.Target = target;

        // flat text rows, transparent expander/name buttons, selection backing is the only fill
        ui.PushStyle();
        ui.BackgroundColor(color.Transparent);

        // expander cell is ALWAYS a button, blank with no children, so gaining or losing the first child only retexts
        // one glyph
        // swapping it for a spacer relayouts the row and re-meshes its chunk on every bloody add -xlinka
        ui.PushStyle();
        ui.TextColor(InspectorUI.MutedColor);
        var expander = InspectorUI.RelayButton(ui, this, $"expand:{row.TargetId}", "", 28f);
        row.ExpanderLabel = expander.Slot.GetComponentInChildren<Text>();
        ui.PopStyle();

        ui.PushStyle();
        ui.FlexibleWidth(1f);
        // name gets what's left of the row and the ellipsis cuts it there
        // sized from its own text a long name shoves the row's buttons over. 1 not 0, zero reads as unset
        ui.MinWidth(1f);
        ui.PreferredWidth(1f);
        var nameButton = InspectorUI.RelayButton(ui, this, $"select:{row.TargetId}",
            TreeName(target.SlotName.Value), 0f);
        var nameText = nameButton.Slot.GetComponentInChildren<Text>();
        if (nameText != null)
        {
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
        editorHost.AttachComponent<HorizontalLayout>();
        var editorUi = new UIBuilder(editorHost);
        InspectorUI.ApplyTheme(editorUi, Slot);
        editorHost.AttachComponent<BooleanMemberEditor>().Setup(target.ActiveSelf, "", editorUi);
        ui.PopStyle();

        ApplyRowTint(row, ancestorsPersistent);
        SubscribeRow(row);
        LockControls(rowSlot, PersonLockTip(target));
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
        if (row.Background != null && !row.Background.IsDestroyed)
            row.Background.Tint.Value = selected ? InspectorUI.SelectionColor : color.Transparent;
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

    private static void UpdateExpanderGlyph(HierarchyRow row)
    {
        var label = row.ExpanderLabel;
        if (label == null || label.IsDestroyed || row.Target == null || row.Target.IsDestroyed)
            return;
        bool hasChildren = HasVisibleChildren(row.Target);
        string glyph = hasChildren ? (row.Expanded ? "v" : ">") : "";
        if (label.Content.Value != glyph)
            label.Content.Value = glyph;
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
    private static bool HasVisibleChildren(Slot slot)
    {
        foreach (var child in slot.Children)
        {
            if (!IsHiddenFromTree(child))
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

        if (SealedFromViewer(selected, out var sealedReason))
        {
            _sectionsSealed = true;
            InspectorUI.FixedRow(container, "Sealed", InspectorUI.RowHeight * 2f, out var sealedUi, Slot);
            sealedUi.PushStyle();
            sealedUi.FlexibleWidth(1f);
            var owner = Security.ItemSeals.SealOf(selected)?.Owner;
            var note = sealedUi.Text(owner != null
                    ? Security.ProtectionLocale.InspectorHidden(Security.ItemSeals.NameOf(World, owner))
                    : LocaleText.Plain(sealedReason ?? string.Empty),
                InspectorUI.FontSize, InspectorUI.MutedColor);
            InspectorUI.FillParent(note.RectTransform!);
            note.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
            note.VerticalAlignment.Value = TextVerticalAlignment.Middle;
            sealedUi.PopStyle();
            // unlocked by the owner's consent, so the request rows go right here -xlinka
            BuildConsentRows(container, selected);
            return;
        }

        BuildConsentRows(container, selected);
        BuildSlotSection(container, selected);

        _builtOrder = OrderSignature(selected);
        foreach (var component in InspectedComponents(selected))
            _sections.Add(BuildSection(container, component, -1));
        ApplyPersonLock();
    }

    private void BuildConsentRows(Slot container, Slot selected)
    {
        var viewer = Viewer;
        var person = SessionEditConsent.PersonOf(selected, viewer);
        if (person == null || viewer == null)
            return;

        string name = SessionPermissionsPanel.DisplayName(person);
        var state = SessionEditConsent.StateOf(viewer, person);
        long left = SessionEditConsent.SecondsLeft(viewer, person);
        LocaleText line;
        color tint = InspectorUI.MutedColor;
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

        InspectorUI.FixedRow(container, "Consent", InspectorUI.RowHeight, out var noteUi, Slot);
        noteUi.PushStyle();
        noteUi.FlexibleWidth(1f);
        var note = noteUi.Text(in line, InspectorUI.FontSize, tint);
        InspectorUI.FillParent(note.RectTransform!);
        note.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        note.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        noteUi.PopStyle();

        if (state == EditAskState.None)
        {
            InspectorUI.FixedRow(container, "ConsentAsk", InspectorUI.RowHeight, out var askUi, Slot);
            InspectorUI.RelayButton(askUi, this, "askedit", EditConsentLocale.InspectorAsk(name), 0f);
        }
        // a refusal or wait can expire without either record changing, recheck then
        if (left > 0)
            World?.RunInSeconds(left + 1, () =>
            {
                if (IsDestroyed || !ReferenceEquals(Selected.Target, selected))
                    return;
                _paneSoftRebuild = true;
                RunApplyChangesSafe();
            });
    }

    private readonly HashSet<InteractionElement> _personLocked = new();
    // faded text on locked controls and their original colour
    // the stock disabled fill is a light grey that reads louder on this dark panel than the live control
    private readonly Dictionary<Text, color> _fadedText = new();

    private static readonly string[] SelectionActions = { "addchild", "insertparent", "duplicate", "destroyassets", "destroy", "attach" };

    // tip for every control that would edit the slot for the viewer, null when nothing blocks it
    private string? PersonLockTip(Slot? slot)
    {
        var viewer = Viewer;
        var person = SessionEditConsent.PersonOf(slot, viewer);
        if (person == null || viewer == null || !SessionEditConsent.Refuses(slot, viewer))
            return null;
        return EditConsentLocale.ReadOnlyTip(SessionPermissionsPanel.DisplayName(person)).Resolve();
    }

    private void ApplyPersonLock()
    {
        if (World?.IsAuthority != true)
            return;

        foreach (var element in new List<InteractionElement>(_personLocked))
        {
            if (element.IsDestroyed || element.Slot == null)
                _personLocked.Remove(element);
        }
        foreach (var text in new List<Text>(_fadedText.Keys))
        {
            if (text.IsDestroyed)
                _fadedText.Remove(text);
        }

        var selected = Selected.Target;
        string? tip = PersonLockTip(selected);
        if (_componentsContent.Target is { IsDestroyed: false } pane)
            LockControls(pane, tip);
        foreach (var relay in Slot.GetComponentsInChildren<InspectorButtonRelay>())
        {
            if (Array.IndexOf(SelectionActions, relay.Argument.Value ?? "") >= 0 && relay.Slot.GetComponent<InteractionElement>() is { } button)
                SetLocked(button, tip);
        }
        foreach (var row in _rows.Values)
        {
            if (row.RowSlot is { IsDestroyed: false } rowSlot && row.Target is { IsDestroyed: false } target)
                LockControls(rowSlot, PersonLockTip(target));
        }
    }

    private void LockControls(Slot root, string? tip)
    {
        if (World?.IsAuthority != true)
            return;
        foreach (var element in root.GetComponentsInChildren<InteractionElement>())
        {
            if (IsViewOnly(element))
                continue;
            SetLocked(element, tip);
        }
    }

    private void SetLocked(InteractionElement element, string? tip)
    {
        if (tip != null)
        {
            if (!element.Interactable.Value && !_personLocked.Contains(element))
                return;
            if (element.Interactable.Value)
                element.Interactable.Value = false;
            if (element.Tip.Value != tip)
                element.Tip.Value = tip;
            if (_personLocked.Add(element))
                Fade(element, true);
        }
        else if (_personLocked.Remove(element))
        {
            element.Interactable.Value = true;
            element.Tip.Value = string.Empty;
            Fade(element, false);
        }
    }

    private void Fade(InteractionElement element, bool faded)
    {
        var slot = element.Slot;
        foreach (var driver in slot.GetComponentsInChildren<ColorDriver>())
        {
            if (driver.Interaction.Target is { } owner && !ReferenceEquals(owner, element))
                continue;
            var normal = driver.NormalColor.Value;
            var dim = color.Lerp(normal, InspectorUI.PaneColor, 0.6f) with { a = normal.a };
            if (faded && !driver.DisabledColor.IsDriven && driver.DisabledColor.Value != dim)
                driver.DisabledColor.Value = dim;
        }
        foreach (var text in slot.GetComponentsInChildren<Text>())
        {
            if (text.Color.IsDriven)
                continue;
            if (faded && !_fadedText.ContainsKey(text))
            {
                _fadedText[text] = text.Color.Value;
                text.Color.Value = color.Lerp(text.Color.Value, InspectorUI.PaneColor, 0.55f) with { a = text.Color.Value.a };
            }
            else if (!faded && _fadedText.Remove(text, out var was))
            {
                text.Color.Value = was;
            }
        }
    }

    private static bool IsViewOnly(InteractionElement element)
    {
        var slot = element.Slot;
        for (var at = slot; at != null; at = at.Parent)
        {
            if (at.Name.Value is "Consent" or "ConsentAsk")
                return true;
            if (at.GetComponent<SceneInspectorPanel>() != null)
                break;
        }
        if (slot?.GetComponent<InspectorButtonRelay>() is not { } relay)
            return false;
        var argument = relay.Argument.Value ?? "";
        return argument is "expandall" or "collapseall" or "jumpto" or "focus" or "rootup" or "askedit"
            || argument.StartsWith("comp:", StringComparison.Ordinal)
            || argument.StartsWith("expand:", StringComparison.Ordinal)
            || argument.StartsWith("more:", StringComparison.Ordinal)
            || argument.StartsWith("select:", StringComparison.Ordinal)
            || argument.StartsWith("branch:", StringComparison.Ordinal);
    }

    private void OnEditConsentChanged(World world, User who)
    {
        if (IsDestroyed || !ReferenceEquals(world, World) || World?.IsAuthority != true)
            return;
        var viewer = Viewer;
        var person = SessionEditConsent.PersonOf(Selected.Target, viewer);
        if (person == null || (!ReferenceEquals(who, person) && !ReferenceEquals(who, viewer)))
            return;
        _paneSoftRebuild = true;
        RunApplyChangesSafe();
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
        InspectorUI.RelayButton(resetUi, this, "resetpos", InspectorLocale.ResetPosition, 0f);
        InspectorUI.RelayButton(resetUi, this, "resetrot", InspectorLocale.ResetRotation, 0f);
        InspectorUI.RelayButton(resetUi, this, "resetscale", InspectorLocale.ResetScale, 0f);
        resetUi.NestOut();

        InspectorUI.FixedRow(container, "ResetAllRow", InspectorUI.RowHeight, out var resetAllUi, Slot);
        InspectorUI.RelayButton(resetAllUi, this, "resetall", InspectorLocale.ResetAll, 0f);

        InspectorUI.FixedRow(container, "PivotRow", 34f, out var pivotUi, Slot);
        pivotUi.PushStyle();
        pivotUi.FlexibleWidth(1f);
        InspectorUI.RelayButton(pivotUi, this, "pivot", InspectorLocale.CreatePivot, 0f);
        pivotUi.PopStyle();

        InspectorUI.FixedRow(container, "FocusRow", 34f, out var focusUi, Slot);
        InspectorUI.RelayButton(focusUi, this, "jumpto", InspectorLocale.JumpTo, 0f);
        InspectorUI.RelayButton(focusUi, this, "bringto", InspectorLocale.BringTo, 0f);

        InspectorUI.FixedRow(container, "ParentRow", 34f, out var parentUi, Slot);
        InspectorUI.MemberLead(parentUi, InspectorLocale.ParentUnder);
        InspectorUI.Columns(parentUi, "Buttons");
        InspectorUI.RelayButton(parentUi, this, "parentuser", InspectorLocale.ParentUser, 0f);
        InspectorUI.RelayButton(parentUi, this, "parentroot", InspectorLocale.ParentRoot, 0f);
        parentUi.NestOut();

        // last, right above the sections it opens and closes. built either way and hidden over none so the first
        // component added shows it without a rebuild
        var componentsRow = InspectorUI.FixedRow(container, "ComponentsRow", 34f, out var componentsUi, Slot);
        InspectorUI.MemberLead(componentsUi, InspectorLocale.Components);
        InspectorUI.Columns(componentsUi, "Buttons");
        InspectorUI.RelayButton(componentsUi, this, "expandall", InspectorLocale.ExpandAll, 0f);
        InspectorUI.RelayButton(componentsUi, this, "collapseall", InspectorLocale.CollapseAll, 0f);
        componentsUi.NestOut();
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
        ui.NestOut();
    }

    private static void AddAxisLabel(UIBuilder ui, string label, color tint)
    {
        ui.PushStyle();
        ui.FlexibleWidth(1f);
        var text = ui.Text(label, InspectorUI.FontSize, tint);
        InspectorUI.FillParent(text.RectTransform!);
        text.HorizontalAlignment.Value = TextHorizontalAlignment.Center;
        text.VerticalAlignment.Value = TextVerticalAlignment.Middle;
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
        if (TryConfirmDestructiveAction(argument, context))
            return;
        _actionActor = context.Actor;
        try
        {
            HandleInspectorAction(argument);
        }
        finally
        {
            _actionActor = null;
        }
    }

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
            title = InspectorLocale.ConfirmDestroy(component?.GetType().Name ?? InspectorLocale.UnknownComponent.Resolve()).Resolve();
        }
        if (title == null)
            return false;

        var menu = OwnParts.Component<UI.ContextMenuSystem>(context.Actor?.Root?.Slot);
        if (menu == null)
            return true;
        if (menu.IsShown)
            menu.Close();

        var ctx = MemberActionsRelay.BuildMenuContext(this, context.Actor);
        menu.OpenConfirm(title, InspectorLocale.Destroy.Resolve(), DestroyConfirmFill,
            () => { if (!IsDestroyed) HandleInspectorAction(confirmed); }, ctx);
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

        if (HandleWorkspaceAction(argument, _actionActor ?? World?.LocalUser))
            return;

        if (argument.StartsWith("expand:", StringComparison.Ordinal) && ulong.TryParse(argument[7..], out ulong slotId))
        {
            // refuse the toggle rather than park a dead id in the list
            if (World?.ReferenceController?.GetObjectOrNull(new RefID(slotId)) is Slot expandTarget
                && !HasVisibleChildren(expandTarget))
                return;
            // the list's change event drives the reconcile, which expands or collapses THAT row
            ToggleExpanded(ExpandedSlots, slotId);
            RunApplyChangesSafe();
            return;
        }
        if (argument.StartsWith("more:", StringComparison.Ordinal) && ulong.TryParse(argument[5..], out ulong pagedId))
        {
            TreePages.Add(pagedId);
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
                && !WorldConfigLock.IsConfigComponent(component))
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
                var batch = manager != null ? SlotExistenceUndoBatch.Destroy(World, new[] { selected }) : null;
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
