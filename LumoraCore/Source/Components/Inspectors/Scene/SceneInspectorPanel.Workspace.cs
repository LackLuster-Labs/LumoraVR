// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Assets;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Components.UI;
using Lumora.Core.Input;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components;

// spawner builds and authority refreshes so every piece the refresh touches must be a bloody synced ref, not a plain field -xlinka
public partial class SceneInspectorPanel
{
    public readonly SyncRefList<InspectorTab> Tabs = new();
    public readonly SyncRef<InspectorTab> ActiveTab = new();
    public readonly Sync<float> HierarchyWidth = new(DefaultHierarchyWidth);
    public readonly Sync<bool> ShowCompass = new();

    private readonly SyncRef<Slot> _tabStrip = new();
    private readonly SyncRefList<Button> _tools = new();
    private readonly SyncRef<Image> _colorSwatch = new();
    private readonly SyncRef<Text> _objectTitle = new();
    private readonly SyncRef<LayoutElement> _hierarchyColumn = new();
    private readonly SyncRef<ScrollRect> _treeScroll = new();
    private readonly SyncRef<ScrollRect> _componentScroll = new();

    public const float DefaultHierarchyWidth = 380f;
    private const float MinHierarchyWidth = 230f;
    private const float MinDetailWidth = 400f;
    // shell and page padding, both column gaps and the divider, width the hierarchy never gets
    private const float BodyChrome = 80f;
    private const int MaxTabs = 10;
    private const float TabWidth = 210f;
    private const float TabMinWidth = 52f;
    private const float TabCloseWidth = 24f;
    private const float ToolSize = 34f;
    private const float ToolIconSize = 20f;
    private const float ChromeRowHeight = 32f;
    private const float ChromeFontSize = 15f;
    private const float ScrollColumn = 24f;
    private const float HintWidth = 180f;
    private const float HintHeight = 30f;
    // metres toward the viewer so a torn-off tab never shares a plane with the panel it came from
    private const float TearOffLift = 0.03f;
    private const int BranchExpandBudget = RowBudget;
    private const float WorkspaceRefreshInterval = 0.25f;

    private static readonly color ChipHover = new(1f, 1f, 1f, 0.08f);
    private static readonly color ChipPressed = new(1f, 1f, 1f, 0.14f);
    private static readonly color ActiveTabFill = InspectorLook.Card;
    private static readonly color GroupFill = InspectorLook.Well;
    private static readonly color SwatchIdle = new(InspectorUI.MutedColor.r, InspectorUI.MutedColor.g, InspectorUI.MutedColor.b, 0.35f);

    private static readonly (string Key, LocaleText Label, float Width)[] JumpTargets =
    {
        ("root", InspectorLocale.JumpRoot, 50f), ("player", InspectorLocale.JumpPlayer, 62f), ("chest", InspectorLocale.JumpChest, 56f),
        ("head", InspectorLocale.JumpHead, 50f), ("left", InspectorLocale.JumpLeftHand, 64f), ("right", InspectorLocale.JumpRightHand, 64f),
    };

    private sealed class TabChip
    {
        public Button Button = null!;
        public Text Label = null!;
    }

    // local to the machine that built the panel, the scrollbar drags through closures so only it can drive it anyway
    private sealed class QuickScroll
    {
        public RectTransform Viewport = null!;
        public RectTransform Content = null!;
        public Slot Top = null!;
        public Slot Bottom = null!;
    }

    private readonly Dictionary<InspectorTab, TabChip> _tabChips = new();
    private readonly List<DashScrollbar> _scrollbars = new();
    private readonly List<QuickScroll> _quickScrolls = new();
    private string _tabSignature = "";
    private int _builtOrder;
    private float _laidOutHierarchyWidth = DefaultHierarchyWidth;
    private Component? _dropTarget;
    private User? _actionActor;
    private Slot? _compassLine;
    private float3 _compassStart, _compassEnd;
    private float _workspaceRefresh;

    // ---- title bar ---------------------------------------------------------------------------------

    private void BuildHeaderBar()
    {
        var shell = Slot.GetComponent<PanelShell>();
        if (shell?.HeaderSlot == null)
            return;
        var bar = shell.EnsureHeaderContent();
        bar.DestroyChildren();
        _tabChips.Clear();
        _tabSignature = "";
        _tools.Clear();

        var layout = bar.GetOrAttachComponent<HorizontalLayout>();
        layout.Spacing.Value = 10f;
        layout.StretchWidth.Value = false;
        layout.StretchHeight.Value = true;
        var ui = new UIBuilder(bar);
        InspectorUI.ApplyTheme(ui, Slot);

        ui.PushStyle().MinWidth(0f).FlexibleWidth(1f);
        var strip = ui.Next("Tabs");
        ui.PopStyle();
        var stripLayout = strip.AttachComponent<HorizontalLayout>();
        stripLayout.Spacing.Value = 4f;
        stripLayout.StretchWidth.Value = false;
        stripLayout.StretchHeight.Value = true;
        _tabStrip.Target = strip;

        // the tools sit together in one dark strip
        const int toolCount = 6;
        const float toolGap = 2f, stripPad = 3f;
        float toolsWidth = toolCount * ToolSize + (toolCount - 1) * toolGap + stripPad * 2f;
        ui.PushStyle().MinWidth(toolsWidth).PreferredWidth(toolsWidth).FlexibleWidth(0f);
        var tools = ui.Next("Tools");
        ui.PopStyle();
        var toolStrip = tools.AttachComponent<Image>();
        toolStrip.Tint.Value = GroupFill;
        toolStrip.CornerRadius.Value = 11f;
        var toolLayout = tools.AttachComponent<HorizontalLayout>();
        toolLayout.Spacing.Value = toolGap;
        toolLayout.PaddingLeft.Value = toolLayout.PaddingRight.Value = stripPad;
        toolLayout.PaddingTop.Value = toolLayout.PaddingBottom.Value = stripPad;
        toolLayout.StretchWidth.Value = false;
        toolLayout.StretchHeight.Value = true;
        var toolUi = new UIBuilder(tools);
        InspectorUI.ApplyTheme(toolUi, Slot);
        AddToolButton(toolUi, "panel:pin", "pin", InspectorLocale.PinToMe);
        AddToolButton(toolUi, "panel:camera", "camera-off", InspectorLocale.HideFromCameras);
        AddColorButton(toolUi);
        AddToolButton(toolUi, "panel:compass", "compass", InspectorLocale.LineToSelection);
        AddToolButton(toolUi, "panel:lock", "lock", InspectorLocale.LockInPlace);
        AddToolButton(toolUi, "panel:look", "eye", InspectorLocale.ShowToOthers);
    }

    private void AddToolButton(UIBuilder ui, string action, string icon, in LocaleText hint)
    {
        ui.PushStyle().BackgroundColor(color.Transparent);
        var button = InspectorUI.RelayButton(ui, this, action, "", ToolSize);
        ui.PopStyle();
        SetChipColors(button, color.Transparent);
        AddIcon(button.Slot, icon, ToolIconSize, InspectorUI.MutedColor);
        AddHint(button.Slot, hint);
        _tools.Add(button);
    }

    private void AddColorButton(UIBuilder ui)
    {
        ui.PushStyle().BackgroundColor(color.Transparent);
        var button = InspectorUI.RelayButton(ui, this, "panel:color", "", ToolSize);
        ui.PopStyle();
        SetChipColors(button, color.Transparent);
        var dot = button.Slot.AddSlot("Swatch");
        Center(dot.AttachComponent<RectTransform>(), 16f);
        var swatch = dot.AttachComponent<Image>();
        swatch.CornerRadius.Value = 8f;
        swatch.Tint.Value = SwatchIdle;
        _colorSwatch.Target = swatch;
        AddHint(button.Slot, InspectorLocale.FrameColour);
        _tools.Add(button);
    }

    private static Image AddIcon(Slot host, string icon, float size, in color tint)
        => InspectorLook.Picture(host, icon, size, tint);

    // hover label above the control not below, the content under the title bar draws later and covers it
    private void AddHint(Slot host, in LocaleText text)
    {
        var tip = host.AddSlot("Tip");
        var rect = tip.AttachComponent<RectTransform>();
        tip.AttachComponent<SkipLayout>();
        rect.AnchorMin.Value = rect.AnchorMax.Value = new float2(0.5f, 1f);
        rect.OffsetMin.Value = new float2(-HintWidth * 0.5f, 8f);
        rect.OffsetMax.Value = new float2(HintWidth * 0.5f, 8f + HintHeight);
        var background = tip.AttachComponent<Image>();
        background.Tint.Value = DashTheme.Surface;
        background.CornerRadius.Value = DashTheme.RadiusChip;
        var ui = new UIBuilder(tip);
        InspectorUI.ApplyTheme(ui, Slot);
        var label = ui.Text(in text, ChromeFontSize, InspectorUI.TextColor);
        InspectorUI.FillParent(label.RectTransform!);
        label.HorizontalAlignment.Value = TextHorizontalAlignment.Center;
        label.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        tip.ActiveSelf.Value = false;
        host.AttachComponent<HoverTip>();
    }

    // ---- selection line ----------------------------------------------------------------------------

    // selected slot left, its object right, then the jump buttons
    private void BuildSelectionRow(Slot page)
    {
        InspectorUI.FixedRow(page, "Selection", ChromeRowHeight, out var ui, Slot);
        BuildHistoryButtons(ui);
        _selectedTitle.Target = ClippedLabel(ui, "Selected", 1.4f, InspectorUI.FontSize + 4f, InspectorUI.TextColor, TextHorizontalAlignment.Left);
        InspectorLook.Embolden(_selectedTitle.Target, Slot);
        _objectTitle.Target = ClippedLabel(ui, "Object", 1f, ChromeFontSize, InspectorUI.MutedColor, TextHorizontalAlignment.Right);

        float width = 6f + (JumpTargets.Length - 1) * 2f;
        foreach (var target in JumpTargets)
            width += target.Width;
        ui.PushStyle().MinWidth(width).PreferredWidth(width).FlexibleWidth(0f);
        var group = ui.Next("Jump");
        ui.PopStyle();
        var fill = group.AttachComponent<Image>();
        fill.Tint.Value = GroupFill;
        fill.CornerRadius.Value = 11f;
        var layout = group.AttachComponent<HorizontalLayout>();
        layout.Spacing.Value = 2f;
        layout.PaddingLeft.Value = layout.PaddingRight.Value = 3f;
        layout.PaddingTop.Value = layout.PaddingBottom.Value = 3f;
        layout.StretchWidth.Value = false;
        layout.StretchHeight.Value = true;
        var jumpUi = new UIBuilder(group);
        InspectorUI.ApplyTheme(jumpUi, Slot);
        jumpUi.FontSize(ChromeFontSize).TextColor(InspectorLook.Soft).BackgroundColor(color.Transparent);
        foreach (var target in JumpTargets)
            SetChipColors(InspectorUI.RelayButton(jumpUi, this, "nav:" + target.Key, target.Label, target.Width), color.Transparent);
    }

    // clipped to its own cell so a long slot name stops at the edge, never runs under its neighbour
    private Text ClippedLabel(UIBuilder ui, string name, float flexible, float size, in color tint, TextHorizontalAlignment align)
    {
        ui.PushStyle().MinWidth(0f).FlexibleWidth(flexible);
        var host = ui.Next(name);
        ui.PopStyle();
        host.AttachComponent<Mask>();
        var labelUi = new UIBuilder(host);
        InspectorUI.ApplyTheme(labelUi, Slot);
        var text = labelUi.Text("", size, tint);
        InspectorUI.FillParent(text.RectTransform!);
        text.HorizontalAlignment.Value = align;
        text.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        // slot names are user content with inline style tags
        text.RichText.Value = true;
        return text;
    }

    private Slot? SelectionObjectRoot() => ObjectRootOf(Selected.Target);

    // the object a slot is part of. an avatar form wins outright cos posing hangs a grab on every bone, else the nearest
    // grab under an object or user root, else that root, else the top slot under the world. a worn avatar used to skip
    // straight to the user root - xlinka
    private static Slot? ObjectRootOf(Slot? slot)
    {
        if (slot == null || slot.IsDestroyed || slot.IsRootSlot)
            return null;
        Slot? held = null;
        var top = slot;
        for (var at = slot; at != null && !at.IsRootSlot; at = at.Parent)
        {
            if (at.GetComponent<AvatarForm>() != null)
                return at;
            if (at.GetComponent<ObjectRoot>() != null || at.GetComponent<UserRoot>() != null)
                return held ?? at;
            if (held == null && at.GetComponent<Grabbable>() != null)
                held = at;
            top = at;
        }
        return held ?? top;
    }

    private Slot? BoneShortcut(BodyNode bone)
    {
        var selected = Selected.Target;
        var rig = OwnParts.Above<HumanoidRig>(selected)
            ?? OwnParts.Component<HumanoidRig>(selected)
            ?? OwnParts.Component<HumanoidRig>(SelectionObjectRoot());
        if (rig == null)
            return null;
        return rig.TryGetBone(bone) ?? (bone == BodyNode.Chest ? rig.TryGetBone(BodyNode.Spine) : null);
    }

    // ---- body helpers ------------------------------------------------------------------------------

    private void BuildDivider(Slot body)
    {
        var divider = body.AddSlot("Divider");
        divider.AttachComponent<RectTransform>();
        var layout = divider.AttachComponent<LayoutElement>();
        layout.MinWidth.Value = layout.PreferredWidth.Value = 8f;
        layout.FlexibleWidth.Value = 0f;
        layout.FlexibleHeight.Value = 1f;
        // drawn as a slim line in the middle of its width, the whole width still takes the drag
        var image = divider.AttachComponent<Image>();
        image.Tint.Value = InspectorLook.Line;
        image.CornerRadius.Value = 1f;
        image.DrawRect.Value = new Rect(0.375f, 0f, 0.25f, 1f);
        var grip = divider.AttachComponent<InspectorDivider>();
        grip.Panel.Target = this;
        InspectorLook.Shades(grip.AddStateTint(image.Tint), InspectorLook.Line, InspectorLook.Dim, InspectorUI.AccentColor);
    }

    public void SetHierarchyWidth(float width)
    {
        float total = Slot.GetComponent<PanelShell>()?.Size.Value.x ?? 1000f;
        float widest = MathF.Max(MinHierarchyWidth, total - MinDetailWidth - BodyChrome);
        float clamped = System.Math.Clamp(width, MinHierarchyWidth, widest);
        if (HierarchyWidth.Value != clamped)
            HierarchyWidth.Value = clamped;
        ApplyHierarchyWidth();
    }

    private void ApplyHierarchyWidth()
    {
        if (_hierarchyColumn.Target is { IsDestroyed: false } column && column.PreferredWidth.Value != HierarchyWidth.Value)
            column.PreferredWidth.Value = HierarchyWidth.Value;
        RelayoutHierarchyWidth();
    }

    // a width change on a chunk root relays only that chunk but the body layout sizes this column, so dirty the body
    // every peer runs this from its tick, a width off the wire takes the same path -xlinka
    private void RelayoutHierarchyWidth()
    {
        if (_hierarchyColumn.Target is not { IsDestroyed: false } column)
            return;
        float width = column.PreferredWidth.Value;
        if (width == _laidOutHierarchyWidth)
            return;
        _laidOutHierarchyWidth = width;
        column.Slot.Parent?.GetComponent<RectTransform>()?.MarkChangeDirty();
    }

    private void BuildResizeHandle()
    {
        var shell = Slot.GetComponent<PanelShell>();
        var content = shell?.ContentSlot;
        if (shell == null || content == null)
            return;
        // RectTransform before SkipLayout cos UI components attach their own rect when theres none
        // and the anchors below would land on a second dead one, ffs
        var corner = content.AddSlot("Resize");
        var rect = corner.AttachComponent<RectTransform>();
        corner.AttachComponent<SkipLayout>();
        rect.AnchorMin.Value = rect.AnchorMax.Value = new float2(1f, 0f);
        rect.OffsetMin.Value = new float2(-30f, 0f);
        rect.OffsetMax.Value = new float2(0f, 30f);
        var handle = corner.AttachComponent<PanelResizeHandle>();
        handle.Panel.Target = shell;
        handle.Standard.Value = shell.Size.Value;
        AddIcon(corner, "resize", 22f, InspectorUI.MutedColor);
    }

    // right edge scrollbar with jump to top/bottom caps, only shown while there's something to scroll
    private void BuildScrollControls(Slot host, ScrollRect scroll, RectTransform content, bool tree)
    {
        (tree ? _treeScroll : _componentScroll).Target = scroll;
        var bar = DashScrollbar.OnRightEdge(host, (ScrollColumn - DashScrollbar.Width) * 0.5f, ScrollColumn, ScrollColumn);
        bar.Bind(scroll, scroll.RectTransform, content);
        _scrollbars.Add(bar);
        string list = tree ? "tree" : "components";
        _quickScrolls.Add(new QuickScroll
        {
            Viewport = scroll.RectTransform!,
            Content = content,
            Top = BuildQuickScroll(host, $"scroll:{list}:top", "↑", top: true),
            Bottom = BuildQuickScroll(host, $"scroll:{list}:bottom", "↓", top: false),
        });
    }

    private Slot BuildQuickScroll(Slot host, string action, string glyph, bool top)
    {
        var cap = host.AddSlot(top ? "Top" : "Bottom");
        var rect = cap.AttachComponent<RectTransform>();
        rect.AnchorMin.Value = rect.AnchorMax.Value = new float2(1f, top ? 1f : 0f);
        rect.OffsetMin.Value = new float2(-ScrollColumn, top ? -ScrollColumn : 0f);
        rect.OffsetMax.Value = new float2(0f, top ? 0f : ScrollColumn);
        var ui = new UIBuilder(cap);
        InspectorUI.ApplyTheme(ui, Slot);
        ui.BackgroundColor(color.Transparent).TextColor(InspectorUI.MutedColor);
        var button = InspectorUI.RelayButton(ui, this, action, glyph, 0f);
        InspectorUI.FillParent(button.RectTransform!);
        SetChipColors(button, color.Transparent);
        cap.ActiveSelf.Value = false;
        return cap;
    }

    // ---- tabs --------------------------------------------------------------------------------------

    // the panel's own Root/Selected/expansion fields ARE the live tab, the active tab's component is only written
    // when it gets parked
    private void EnsureTab()
    {
        if (ActiveTab.Target is { IsDestroyed: false } || Root.Target == null)
            return;
        var tab = Slot.AttachComponent<InspectorTab>();
        // tabs are view state, a saved copy has no use for them
        tab.Persistent = false;
        tab.Root.Target = Root.Target;
        tab.Selected.Target = Selected.Target;
        Tabs.Add(tab);
        ActiveTab.Target = tab;
        ParkActiveTab();
    }

    private Slot? TabRoot(InspectorTab tab)
        => ReferenceEquals(tab, ActiveTab.Target) ? Root.Target : tab.Root.Target;

    private void ParkActiveTab()
    {
        if (ActiveTab.Target is not { IsDestroyed: false } tab)
            return;
        SetRef(tab.Root, Root.Target);
        SetRef(tab.Selected, Selected.Target);
        CopyExpansion(ExpandedSlots, tab.ExpandedSlots);
        CopyExpansion(ExpandedComponents, tab.ExpandedComponents);
        if (_treeScroll.Target is { IsDestroyed: false } tree)
            SetValue(tab.TreeScroll, tree.NormalizedPosition);
        if (_componentScroll.Target is { IsDestroyed: false } components)
            SetValue(tab.ComponentScroll, components.NormalizedPosition);
        SetValue(tab.HierarchyWidth, HierarchyWidth.Value);
    }

    private static void CopyExpansion(SyncFieldList<ulong> from, SyncFieldList<ulong> to)
    {
        if (from.SequenceEqual(to))
            return;
        var values = from.ToArray();
        to.Clear();
        to.AddRange(values);
    }

    public void OpenTab(Slot target, bool reuseExisting = true)
    {
        if (target == null || target.IsDestroyed || RefuseProtected(target, "open tab"))
            return;
        EnsureTab();
        if (reuseExisting)
        {
            foreach (var existing in Tabs)
            {
                if (existing is not { IsDestroyed: false } || !ReferenceEquals(TabRoot(existing), target))
                    continue;
                SwitchTab(existing);
                return;
            }
        }
        while (Tabs.Count >= MaxTabs)
        {
            var oldest = Tabs.FirstOrDefault(t => t != null && !ReferenceEquals(t, ActiveTab.Target));
            if (oldest == null)
                break;
            Tabs.Remove(oldest);
            oldest.Destroy();
        }
        var tab = Slot.AttachComponent<InspectorTab>();
        tab.Persistent = false;
        tab.Root.Target = target;
        tab.Selected.Target = target;
        tab.HierarchyWidth.Value = HierarchyWidth.Value;
        Tabs.Add(tab);
        SwitchTab(tab);
    }

    public void SwitchTab(InspectorTab tab)
    {
        if (tab == null || tab.IsDestroyed || !Tabs.Contains(tab) || ReferenceEquals(tab, ActiveTab.Target))
            return;
        ParkActiveTab();
        ActiveTab.Target = tab;
        RestoreTab(tab);
    }

    private void RestoreTab(InspectorTab tab)
    {
        Root.Target = tab.Root.Target is { IsDestroyed: false } root ? root : World.RootSlot;
        Selected.Target = tab.Selected.Target is { IsDestroyed: false } selected ? selected : Root.Target;
        CopyExpansion(tab.ExpandedSlots, ExpandedSlots);
        CopyExpansion(tab.ExpandedComponents, ExpandedComponents);
        SetHierarchyWidth(tab.HierarchyWidth.Value);

        // ScrollRect positions are normalized so restore immediately or a quick switch parks another tabs position
        // setting the position also stops a wheel animation left over from the previous tab
        if (_treeScroll.Target is { IsDestroyed: false } tree)
            tree.NormalizedPosition = tab.TreeScroll.Value;
        if (_componentScroll.Target is { IsDestroyed: false } components)
            components.NormalizedPosition = tab.ComponentScroll.Value;
        _hierarchyDirty = _componentsDirty = _paneRebuild = true;
        RunApplyChangesSafe();
    }

    // closing the last tab closes the panel, otherwise the tab to the right takes over
    public void CloseTab(InspectorTab tab)
    {
        int index = Tabs.IndexOf(tab);
        if (index < 0)
            return;
        if (Tabs.Count == 1)
        {
            Slot.GetComponent<PanelShell>()?.Close();
            return;
        }
        if (ReferenceEquals(tab, ActiveTab.Target))
        {
            var next = Tabs[index + 1 < Tabs.Count ? index + 1 : index - 1];
            if (next != null)
                SwitchTab(next);
        }
        Tabs.Remove(tab);
        tab.Destroy();
        RunApplyChangesSafe();
    }

    // gripped out of the strip, new inspector at this ones spot nudged toward the viewer with the tabs view
    // the hand grabs it the same frame
    public IGrabbable? TearOffTab(InspectorTab tab)
    {
        if (Tabs.Count < 2 || !Tabs.Contains(tab) || RefuseLocked(World))
            return null;
        if (ReferenceEquals(tab, ActiveTab.Target))
            ParkActiveTab();
        var root = tab.Root.Target is { IsDestroyed: false } r ? r : World.RootSlot;
        var pane = SpawnBeside(this, root, new float3(0f, 0f, TearOffLift));
        if (pane == null)
            return null;
        pane.EnsureTab();
        pane.RestoreTab(tab);
        pane.ParkActiveTab();
        if (pane.ActiveTab.Target is { } taken)
            CopyHistory(tab, taken);
        CloseTab(tab);
        return pane.Slot.GetComponent<Grabbable>();
    }

    private void RefreshTabs()
    {
        var strip = _tabStrip.Target;
        if (strip == null || strip.IsDestroyed)
            return;

        // a background tab whose root is gone has nothing to show
        for (int i = Tabs.Count - 1; i >= 0; i--)
        {
            var tab = Tabs[i];
            if (tab is { IsDestroyed: false } && !ReferenceEquals(tab, ActiveTab.Target) && tab.Root.Target == null)
            {
                Tabs.RemoveAt(i);
                tab.Destroy();
            }
        }

        var signature = new System.Text.StringBuilder();
        foreach (var tab in Tabs)
        {
            if (tab is { IsDestroyed: false })
                signature.Append(tab.ReferenceID.RawValue).Append(',');
        }
        if (signature.ToString() != _tabSignature)
        {
            _tabSignature = signature.ToString();
            BuildTabStrip(strip);
        }
        foreach (var pair in _tabChips)
            StyleTab(pair.Key, pair.Value);
    }

    private void BuildTabStrip(Slot strip)
    {
        strip.DestroyChildren();
        _tabChips.Clear();
        var ui = new UIBuilder(strip);
        InspectorUI.ApplyTheme(ui, Slot);
        foreach (var tab in Tabs)
        {
            if (tab is { IsDestroyed: false })
                _tabChips[tab] = BuildTab(ui, tab);
        }
        InspectorLook.IconButton(ui, this, "tab:new", "plus", ToolSize, InspectorLook.Dim, 16f);
        LeaveUnsaved(strip);
    }

    private TabChip BuildTab(UIBuilder ui, InspectorTab tab)
    {
        ulong id = tab.ReferenceID.RawValue;
        ui.PushStyle().MinWidth(TabMinWidth).PreferredWidth(TabWidth).FlexibleWidth(0f);
        var chip = ui.Next("Tab");
        ui.PopStyle();
        var background = chip.AttachComponent<Image>();
        background.Tint.Value = color.Transparent;
        background.CornerRadius.Value = InspectorLook.Radius;
        var button = chip.AttachComponent<Button>();
        BindRelay(button, $"tab:pick:{id}");
        var grip = chip.AttachComponent<InspectorTabGrip>();
        grip.Panel.Target = this;
        grip.Tab.Target = tab;

        var labelHost = chip.AddSlot("Label");
        var labelRect = labelHost.AttachComponent<RectTransform>();
        labelRect.AnchorMin.Value = float2.Zero;
        labelRect.AnchorMax.Value = float2.One;
        labelRect.OffsetMin.Value = new float2(12f, 0f);
        labelRect.OffsetMax.Value = new float2(-(TabCloseWidth + 6f), 0f);
        labelHost.AttachComponent<Mask>();
        var labelUi = new UIBuilder(labelHost);
        InspectorUI.ApplyTheme(labelUi, Slot);
        var label = labelUi.Text("", ChromeFontSize, InspectorUI.MutedColor);
        InspectorUI.FillParent(label.RectTransform!);
        label.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        label.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        label.RichText.Value = true;

        var close = chip.AddSlot("Close");
        var closeRect = close.AttachComponent<RectTransform>();
        closeRect.AnchorMin.Value = new float2(1f, 0f);
        closeRect.AnchorMax.Value = new float2(1f, 1f);
        closeRect.OffsetMin.Value = new float2(-(TabCloseWidth + 4f), 5f);
        closeRect.OffsetMax.Value = new float2(-4f, -5f);
        var closeImage = close.AttachComponent<Image>();
        closeImage.Tint.Value = color.Transparent;
        closeImage.CornerRadius.Value = DashTheme.RadiusChip;
        var closeButton = close.AttachComponent<Button>();
        BindRelay(closeButton, $"tab:close:{id}");
        SetChipColors(closeButton, color.Transparent);
        InspectorLook.Icon(close, "close", 11f, InspectorLook.Dim);

        return new TabChip { Button = button, Label = label };
    }

    private void StyleTab(InspectorTab tab, TabChip chip)
    {
        if (tab.IsDestroyed || chip.Button.IsDestroyed || chip.Label.IsDestroyed)
            return;
        bool active = ReferenceEquals(tab, ActiveTab.Target);
        SetChipColors(chip.Button, active ? ActiveTabFill : color.Transparent);
        var root = TabRoot(tab);
        SetText(chip.Label, root == null || root.IsDestroyed ? InspectorLocale.TabGone : LocaleText.Plain(root.SlotName.Value ?? "Slot"));
        SetColor(chip.Label.Color, active ? InspectorUI.TextColor : InspectorUI.MutedColor);
    }

    private void BindRelay(Button button, string action)
    {
        var relay = button.Slot.AttachComponent<InspectorButtonRelay>();
        relay.Argument.Value = action;
        relay.Handler.Target = this;
        button.SetAction(relay.OnPressed);
    }

    // ---- actions -----------------------------------------------------------------------------------

    private bool HandleWorkspaceAction(string action, User? actor)
    {
        var workspace = Slot.GetComponent<PanelWorkspace>();
        switch (action)
        {
            case "panel:pin": workspace?.TogglePin(actor ?? World.LocalUser); break;
            case "panel:lock": workspace?.TogglePositionLock(); break;
            case "panel:camera": if (workspace != null) workspace.HideFromCamera.Value = !workspace.HideFromCamera.Value; break;
            case "panel:color": workspace?.CycleColor(); break;
            case "panel:compass": ShowCompass.Value = !ShowCompass.Value; break;
            case "panel:look": ToggleLook(actor ?? World.LocalUser); return true;
            case HistoryBack: StepHistory(-1, actor ?? World.LocalUser); return true;
            case HistoryForward: StepHistory(1, actor ?? World.LocalUser); return true;
            case "tab:new": OpenTab(Selected.Target ?? Root.Target ?? World.RootSlot, reuseExisting: false); return true;
            default: return HandleWorkspaceArgument(action, actor);
        }
        RunApplyChangesSafe();
        return true;
    }

    // shows this panel to everyone here, view only. only the person whose things it shows, from their own machine, the
    // line goes in their own consent record so nobody else can switch it on for them - xlinka
    private void ToggleLook(User? actor)
    {
        var me = World?.LocalUser;
        if (me == null || !ReferenceEquals(actor, me) || !ReferenceEquals(LookOwner(), me))
            return;
        Networking.Session.SessionEditConsent.SetShown(World, this, !Networking.Session.SessionEditConsent.Shows(me, this));
        RefreshLocalAccess();
    }

    // whose things this panel shows, null for the world's own
    private User? LookOwner()
        => (Selected.Target ?? Root.Target) is { IsDestroyed: false } shown
            ? Networking.Session.SessionEditConsent.PersonOf(shown, null)
            : null;

    private bool HandleWorkspaceArgument(string action, User? actor)
    {
        var parts = action.Split(':');
        if (parts.Length == 3 && parts[0] == "tab" && ulong.TryParse(parts[2], out var tabId))
        {
            var tab = Tabs.FirstOrDefault(t => t?.ReferenceID.RawValue == tabId);
            if (tab != null)
            {
                if (parts[1] == "pick")
                    SwitchTab(tab);
                else
                    CloseTab(tab);
            }
            return true;
        }
        if (parts.Length == 3 && parts[0] == "scroll")
        {
            var scroll = (parts[1] == "tree" ? _treeScroll : _componentScroll).Target;
            if (scroll != null && !scroll.IsDestroyed)
                scroll.NormalizedPosition = new float2(0f, parts[2] == "bottom" ? 1f : 0f);
            return true;
        }
        if (parts.Length == 2 && parts[0] == "nav")
        {
            var target = parts[1] switch
            {
                "root" => World.RootSlot,
                "player" => (actor ?? World.LocalUser)?.Root?.Slot,
                "chest" => BoneShortcut(BodyNode.Chest),
                "head" => BoneShortcut(BodyNode.Head),
                "left" => BoneShortcut(BodyNode.LeftHand),
                "right" => BoneShortcut(BodyNode.RightHand),
                _ => null,
            };
            if (target != null && !target.IsDestroyed && !IsHiddenFromTree(target))
            {
                if (parts[1] is "root" or "player")
                    Root.Target = target;
                Selected.Target = target;
                RunApplyChangesSafe();
            }
            return true;
        }
        if (parts.Length == 2 && parts[0] == "branch" && ulong.TryParse(parts[1], out var id))
        {
            if (World.ReferenceController.GetObjectOrNull(new RefID(id)) is Slot branch)
                ExpandBranch(branch);
            return true;
        }
        return false;
    }

    // unfolds everything under the slot. capped cos every entry is a synced list element
    // a 20k bone import would flood the list with rows the budget never builds
    private void ExpandBranch(Slot branch)
    {
        if (Searching)
        {
            for (int i = _searchCollapsed.Count - 1; i >= 0; i--)
                if (World.ReferenceController.GetObjectOrNull(new RefID(_searchCollapsed[i])) is Slot slot
                    && (slot == branch || slot.IsDescendantOf(branch)))
                    _searchCollapsed.RemoveAt(i);
            return;
        }
        var pending = new Stack<Slot>();
        pending.Push(branch);
        int added = 0;
        while (pending.Count > 0 && added < BranchExpandBudget)
        {
            var node = pending.Pop();
            if (IsHiddenFromTree(node) || !HasVisibleChildren(node))
                continue;
            if (!IsExpanded(ExpandedSlots, node.ReferenceID.RawValue))
            {
                ExpandedSlots.Add(node.ReferenceID.RawValue);
                added++;
            }
            foreach (var child in node.Children)
                pending.Push(child);
        }
        RunApplyChangesSafe();
    }

    // ---- refresh -----------------------------------------------------------------------------------

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        if (InspectorLock.Holds(this))
            return;
        if (!_accessView.IsReady)
            RefreshLocalAccess(scanHierarchy: false);
        if (_refreshSearchIn > 0f && (_refreshSearchIn -= delta) <= 0f && Searching)
        {
            _refreshSearchDue = true;
            MarkChangeDirty();
        }
        if ((_workspaceRefresh += delta) >= WorkspaceRefreshInterval)
        {
            _workspaceRefresh = 0f;
            RefreshLocalAccess();
            AdoptLocalParts();
            RefreshWorkspace();
            RefreshScrollControls();
            RelayoutHierarchyWidth();
            FitSlotButtons();
        }
        UpdateCompass();
    }

    // polled so every write below is equality-gated
    // a sync write fires change events even on the same value, brilliant, one ungated width write here relays the
    // whole panel several times a second
    private void RefreshWorkspace()
    {
        if (World?.IsAuthority != true || IsDestroyed)
            return;
        using var keep = Upkeep();
        EnsureTab();
        KeepHistory();
        RefreshTabs();
        ApplyHierarchyWidth();

        var selected = Selected.Target;
        // reorders from other peers or panels land on the object, nothing else marks this list stale
        if (selected is { IsDestroyed: false } && !_componentsDirty && (OrderSignature(selected) != _builtOrder || _sectionsWaiting))
        {
            _builtOrder = OrderSignature(selected);
            _componentsDirty = true;
            MarkChangeDirty();
        }
        // what a delete took shows here till something else gets picked
        if (_goneName != null && Selected.Value != _goneAt)
            _goneName = null;
        var objectRoot = SelectionObjectRoot();
        SetText(_objectTitle.Target, _goneName != null ? InspectorLocale.Deleted(_goneName)
            : objectRoot != null && !ReferenceEquals(objectRoot, selected)
            ? InspectorLocale.InObject(objectRoot.SlotName.Value ?? string.Empty) : LocaleText.Empty);
        if (_objectTitle.Target is { IsDestroyed: false } objectLine)
        {
            var tint = _goneName != null ? DashTheme.Warning : InspectorUI.MutedColor;
            if (objectLine.Color.Value != tint)
                objectLine.Color.Value = tint;
        }

        var workspace = Slot.GetComponent<PanelWorkspace>();
        foreach (var button in _tools)
        {
            if (button == null || button.IsDestroyed)
                continue;
            string? action = button.Slot.GetComponent<InspectorButtonRelay>()?.Argument.Value;
            if (action is HistoryBack or HistoryForward)
            {
                StyleHistoryButton(button, action == HistoryBack ? -1 : 1);
                continue;
            }
            bool? on = action switch
            {
                "panel:pin" => workspace?.PinnedUser.Target != null,
                "panel:camera" => workspace?.HideFromCamera.Value == true,
                "panel:compass" => ShowCompass.Value,
                "panel:lock" => workspace?.PositionLocked.Value == true,
                "panel:look" => Networking.Session.SessionEditConsent.Shows(LookOwner(), this),
                _ => null,
            };
            if (on == null)
                continue;
            SetChipColors(button, on.Value ? DashTheme.AccentSoft : color.Transparent);
            if (button.Slot.FindChild("Icon", recursive: false)?.GetComponent<Image>() is { } icon)
                SetColor(icon.Tint, on.Value ? DashTheme.AccentHover : InspectorUI.MutedColor);
        }
        if (_colorSwatch.Target is { IsDestroyed: false } swatch)
            SetColor(swatch.Tint, workspace?.FrameColor ?? SwatchIdle);
    }

    // the slot's own buttons sit in columns that a narrow panel squeezes, see InspectorLook.FitIcon
    private void FitSlotButtons()
    {
        if (World?.IsAuthority != true || _componentsContent.Target is not { IsDestroyed: false } pane)
            return;
        using var keep = Upkeep();
        foreach (var row in pane.Children)
        {
            if (row.GetComponent<MemberStateTint>() != null || row.Name.Value == SectionNodeName)
                continue;
            foreach (var relay in row.GetComponentsInChildren<InspectorButtonRelay>())
                InspectorLook.FitIcon(relay.Slot);
        }
    }

    private void RefreshScrollControls()
    {
        foreach (var bar in _scrollbars)
            bar.Refresh();
        foreach (var quick in _quickScrolls)
        {
            if (quick.Viewport.IsDestroyed || quick.Content.IsDestroyed)
                continue;
            bool overflow = quick.Content.ArrangedRect.height > quick.Viewport.ArrangedRect.height + 1f;
            SetActive(quick.Top, overflow);
            SetActive(quick.Bottom, overflow);
        }
    }

    private void UpdateCompass()
    {
        var target = Selected.Target;
        bool visible = ShowCompass.Value && target is { IsDestroyed: false } && !target.IsRootSlot;
        if (!visible)
        {
            if (_compassLine is { IsDestroyed: false } && _compassLine.ActiveSelf.Value)
                _compassLine.ActiveSelf.Value = false;
            return;
        }
        if (_compassLine == null || _compassLine.IsDestroyed)
        {
            _compassLine = Slot.AddLocalSlot("Selection compass");
            _compassLine.Persistent.Value = false;
            var mesh = _compassLine.AttachComponent<CylinderMesh>();
            mesh.Radius.Value = 0.5f;
            mesh.Height.Value = 1f;
            mesh.Segments.Value = 8;
            var material = _compassLine.AttachComponent<UnlitOverlayMaterial>();
            material.BlendMode.Value = BlendMode.Alpha;
            material.BaseColor.Value = new colorHDR(0.3f, 0.8f, 1f, 1f);
            material.HiddenColor.Value = new colorHDR(0.3f, 0.8f, 1f, 0.4f);
            var renderer = _compassLine.AttachComponent<MeshRenderer>();
            renderer.Mesh.Target = mesh;
            renderer.Material.Target = material;
            renderer.ShadowCastMode.Value = ShadowCastMode.Off;
            _compassStart = _compassEnd = float3.Zero;
        }
        if (!_compassLine.ActiveSelf.Value)
            _compassLine.ActiveSelf.Value = true;

        var size = Slot.GetComponent<PanelShell>()?.Size.Value ?? float2.Zero;
        var start = Slot.LocalPointToGlobal(new float3(-size.x * 0.5f, size.y * 0.5f, 0f));
        var end = target!.GlobalPosition;
        if (start == _compassStart && end == _compassEnd)
            return;
        _compassStart = start;
        _compassEnd = end;
        var delta = end - start;
        _compassLine.GlobalPosition = (start + end) * 0.5f;
        _compassLine.GlobalRotation = HandPoseHelper.FromToRotation(float3.Up, delta);
        float width = 0.002f * (World.LocalUser?.Root?.GlobalScale ?? 1f);
        _compassLine.GlobalScale = new float3(width, MathF.Max(0.001f, delta.Length), width);
    }

    // ---- component order and notes -----------------------------------------------------------------

    private IEnumerable<Component> OrderedComponents(Slot selected)
    {
        var order = selected.GetComponent<InspectorComponentOrder>();
        var all = selected.GetAllComponents().Where(c => c != null && !c.IsDestroyed).ToArray();
        if (order == null)
            return all;
        return all.OrderBy(c =>
        {
            int index = order.Items.IndexOf(c);
            return index < 0 ? int.MaxValue : index;
        });
    }

    private static int OrderSignature(Slot slot)
    {
        var order = slot.GetComponent<InspectorComponentOrder>();
        if (order == null)
            return 0;
        var hash = new HashCode();
        foreach (var item in order.Items)
            hash.Add(item?.ReferenceID.RawValue ?? 0UL);
        return hash.ToHashCode();
    }

    // one handle, press and drag reorders, grab pulls the components card. its backing draws the dots
    private void BuildComponentHandle(UIBuilder ui, Component component, ReferenceGripSource source)
    {
        ui.PushStyle().MinWidth(22f).PreferredWidth(22f).FlexibleWidth(0f);
        var handle = ui.Next("Handle");
        ui.PopStyle();
        var face = (LookGlyph)InspectorLook.Mark(handle, "grip-dots", 15f, InspectorLook.GripInk);
        var drag = handle.AttachComponent<InspectorComponentDrag>();
        drag.Panel.Target = this;
        drag.Target.Target = component;
        var driver = drag.AddStateTint(face.Tint, InspectorLook.GripInk);
        InspectorLook.Shades(driver, InspectorLook.GripInk, InspectorLook.Ink, InspectorUI.AccentColor);
        source.GrabArea.Target = handle;
    }

    private static void BuildComponentNote(Slot container, Component target, Slot theme)
    {
        var row = InspectorUI.FixedRow(container, "Note", 28f, out var ui, theme);
        var editor = row.AttachComponent<InspectorNoteEditor>();
        editor.Target.Target = target;
        ui.FlexibleWidth(1f).FontSize(ChromeFontSize);
        ui.CornerRadius(InspectorLook.WellRadius);
        editor.Input.Target = ui.TextInput(InspectorComponentNote.Find(target)?.Note.Value ?? "", "Note", editor.OnTyped, background: InspectorUI.RowColor);
    }

    // header rows come from the list, not a map filled at build time, so a drag works on any peer and not only the builder
    private IEnumerable<(Component Component, Slot Header)> ComponentHeaders()
    {
        var container = _componentsContent.Target;
        if (container == null || container.IsDestroyed)
            yield break;
        foreach (var child in container.Children)
        {
            var row = SectionHeaderOf(child);
            if (row.GetComponent<ReferenceGripSource>()?.Target.Target is Component component && !component.IsDestroyed
                && row.GetComponentInChildren<InspectorComponentDrag>() != null)
                yield return (component, row);
        }
    }

    public void PreviewComponentDrop(Component? dragged, UIInteractionContext context)
    {
        var actor = InspectorAccessView.Actor(World, context.Actor);
        if (InspectorAccessView.Refuses(Selected.Target, actor) || InspectorAccessView.Refuses(Root.Target, actor))
        {
            ClearComponentDropPreview();
            return;
        }
        Component? hovered = null;
        foreach (var (component, header) in ComponentHeaders())
        {
            if (ReferenceEquals(component, dragged))
                continue;
            var rect = header.GetComponent<RectTransform>();
            if (rect != null && rect.ArrangedRect.Contains(context.PointIn(header)))
            {
                hovered = component;
                break;
            }
        }
        if (ReferenceEquals(hovered, _dropTarget))
            return;
        TintHeader(_dropTarget, InspectorUI.HeaderColor);
        _dropTarget = hovered;
        TintHeader(_dropTarget, InspectorUI.AccentColor);
    }

    public void ClearComponentDropPreview()
    {
        TintHeader(_dropTarget, InspectorUI.HeaderColor);
        _dropTarget = null;
    }

    private void TintHeader(Component? component, in color tint)
    {
        if (component == null)
            return;
        foreach (var (candidate, header) in ComponentHeaders())
        {
            if (!ReferenceEquals(candidate, component))
                continue;
            if (header.GetComponent<LookPlate>() is { } card)
                SetColor(card.Tint, tint);
            else if (header.GetComponent<Image>() is { } image)
                SetColor(image.Tint, tint);
            return;
        }
    }

    public void DropComponent(Component? dragged, UIInteractionContext context)
    {
        PreviewComponentDrop(dragged, context);
        var target = _dropTarget;
        if (dragged != null && target != null)
            MoveComponentTo(dragged, target);
    }

    // takes the targets place, dragging down lands after it and dragging up before
    public void MoveComponentTo(Component dragged, Component target)
    {
        if (ReferenceEquals(dragged, target) || dragged.IsDestroyed || target.IsDestroyed || dragged.Slot != target.Slot)
            return;
        if (InspectorAccessView.Refuses(dragged, InspectorAccessView.Actor(World)))
            return;
        var items = OrderedComponents(dragged.Slot)
            .Where(c => c.GetType().GetCustomAttribute<HideInInspectorAttribute>() == null).ToList();
        int from = items.IndexOf(dragged);
        int to = items.IndexOf(target);
        if (from < 0 || to < 0)
            return;
        items.RemoveAt(from);
        items.Insert(to, dragged);
        var order = dragged.Slot.GetOrAttachComponent<InspectorComponentOrder>();
        order.Items.Clear();
        foreach (var item in items)
            order.Items.Add(item);
        _componentsDirty = true;
        RunApplyChangesSafe();
    }

    // ---- small helpers -----------------------------------------------------------------------------

    // never waits on a favourite's first fetch, a torn-off tab is in the hand the frame it comes out
    // so an unfetched favourite loses to the built-in this once
    private static SceneInspectorPanel? SpawnBeside(SceneInspectorPanel origin, Slot rootTarget, float3 offset)
    {
        if (origin == null || RefuseLocked(origin.World) || RefuseProtected(rootTarget, "open beside"))
            return null;
        // world root even when the origin is pinned under a user, the new panel isn't pinned
        var panelSlot = origin.World.RootSlot.AddSlot("Inspector");
        panelSlot.Persistent.Value = false;
        panelSlot.Tag.Value = "Developer";
        panelSlot.GlobalPosition = origin.Slot.GlobalPosition + origin.Slot.GlobalRotation * offset;
        panelSlot.GlobalRotation = origin.Slot.GlobalRotation;
        panelSlot.GlobalScale = origin.Slot.GlobalScale;
        return Fill(panelSlot, rootTarget, null, wait: false);
    }

    // explicit hover and press shades, the driver derives them from the base colours alpha so a transparent button
    // never visibly hovers
    private static void SetChipColors(Button button, in color normal)
    {
        var driver = button.Slot.GetComponent<StateTint>();
        if (driver == null || driver.IsDestroyed)
            return;
        bool clear = normal.a < 0.01f;
        var hover = clear ? ChipHover : WithAlpha(normal, MathF.Min(1f, normal.a + 0.10f));
        var pressed = clear ? ChipPressed : WithAlpha(normal, MathF.Min(1f, normal.a + 0.20f));
        bool changed = SetColor(driver.RestColor, normal);
        changed |= SetColor(driver.HoverColor, hover);
        changed |= SetColor(driver.PushedColor, pressed);
        changed |= SetColor(driver.DisabledColor, normal);
        if (changed)
            driver.Apply(button);
    }

    private static color WithAlpha(in color value, float alpha) => new(value.r, value.g, value.b, alpha);

    private static void Center(RectTransform rect, float size)
    {
        rect.AnchorMin.Value = rect.AnchorMax.Value = new float2(0.5f, 0.5f);
        rect.OffsetMin.Value = new float2(-size * 0.5f, -size * 0.5f);
        rect.OffsetMax.Value = new float2(size * 0.5f, size * 0.5f);
    }

    private static bool SetColor(Sync<color> field, in color value)
    {
        if (EqualityComparer<color>.Default.Equals(field.Value, value))
            return false;
        field.Value = value;
        return true;
    }

    // polled, Bind writes nothing when key, arguments and shown text already match
    private static void SetText(Text? text, in LocaleText value)
    {
        if (text != null && !text.IsDestroyed)
            LocaleTextRegistry.Bind(text, in value);
    }

    private static void SetActive(Slot? slot, bool active)
    {
        if (slot != null && !slot.IsDestroyed && slot.ActiveSelf.Value != active)
            slot.ActiveSelf.Value = active;
    }

    private static void SetValue<T>(Sync<T> field, T value)
    {
        if (!EqualityComparer<T>.Default.Equals(field.Value, value))
            field.Value = value;
    }

    private static void SetRef<T>(SyncRef<T> field, T? value) where T : class, IWorldElement
    {
        if (!ReferenceEquals(field.Target, value))
            field.Target = value!;
    }
}
