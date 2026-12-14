// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core;
using Lumora.Core.Components.UI;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Networking.Session;

namespace Lumora.Core.Components;

// one component on its own small panel, opened by a press on a component card held with the dev tool. the rows are
// the inspector's own so drives, refs, lists and value cards all work the same, and so does who may look - xlinka
[ComponentCategory("Utility/Inspectors")]
public sealed class ComponentWindow : Component, IInspectorActionHandler, IInspectorActionContextHandler
{
    public readonly SyncRef<Component> Target = new();
    // the slot it sat on, the open button still finds it once the component itself is gone
    private readonly SyncRef<Slot> _home = new();
    private readonly SyncRef<Slot> _rows = new();
    private readonly SyncRef<Text> _name = new();
    private readonly SyncRef<Text> _where = new();
    private readonly SyncRef<Slot> _openButton = new();
    private readonly SyncRef<ReferenceGripSource> _grip = new();
    // the authority's word that the target is gone. Target keeps the dead id so an undo that rebuilds the slot aims it
    // at the new copy, and this stops a late joiner waiting on an id that never lands
    private readonly Sync<bool> _gone = new();

    private static readonly LocaleText Title = "Inspector.ComponentWindow.Title".AsLocale("Component");
    private static LocaleText On(string slot) => "Inspector.ComponentWindow.On".AsLocale("on {0}", slot);
    private static readonly LocaleText OpenInspector = "Inspector.ComponentWindow.OpenInspector".AsLocale("Open in Inspector");
    private static readonly LocaleText ComponentGone = "Inspector.ComponentWindow.Gone".AsLocale("This component was deleted.");
    private static LocaleText SlotGone(string slot) => "Inspector.ComponentWindow.SlotGone".AsLocale("{0} was deleted, and this component with it.", slot);

    // canvas units. tall enough that the permission card fits under the header
    private const float Width = 760f;
    private const float Height = 720f;
    // the handle in the title bar and the gap before the slot line are one width, so the name and the slot line start
    // at the same x
    private const float LeadWidth = 22f;
    private const float RowGap = 6f;
    // the header bar's own inset, the page matches it so the rows and the title bar share both edges
    private const float EdgeInset = 5f;
    private const float OpenWidth = 220f;
    private const float InspectorWidth = 1000f;
    private const float SideGap = 40f;
    private static readonly color HandleHover = new(1f, 1f, 1f, 0.08f);
    private static readonly color HandlePressed = new(1f, 1f, 1f, 0.14f);

    private readonly InspectorAccessView _accessView = new();
    private float _accessRefresh;
    private bool _rowsDirty;
    // what the authority last built, so a delete, an undo or a swap rebuilds once
    private Component? _builtFor;
    private bool _builtGone;
    private bool _built;
    private string _componentName = "";
    private string _slotName = "";

    public static ComponentWindow? Spawn(World world, Component component, float3 position)
    {
        if (world == null || world.IsDestroyed || !world.AllowsWorldEditing || component == null || component.IsDestroyed
            || component.Slot is not { IsDestroyed: false } slot || !ReferenceEquals(component.World, world)
            || ImmutableComponent.IsProtected(slot))
            return null;
        var panelSlot = world.RootSlot.AddSlot("Component Window");
        panelSlot.Persistent.Value = false;
        panelSlot.Tag.Value = "Developer";
        InspectorSpawnPose.PlaceInFront(panelSlot, world, InspectorUI.PanelScale);
        panelSlot.GlobalPosition = position;
        panelSlot.GlobalRotation = InspectorSpawnPose.Facing(world, position, panelSlot.GlobalRotation);
        var window = panelSlot.AttachComponent<ComponentWindow>();
        window._home.Target = slot;
        window.Target.Target = component;
        return window;
    }

    public override void OnAttach()
    {
        base.OnAttach();
        var theme = Slot.GetOrAttachComponent<UITheme>();
        var shell = Slot.GetOrAttachComponent<PanelShell>();
        shell.SetTitle(Title);
        shell.Size.Value = new float2(Width, Height);
        theme.ApplyTo(shell);
        shell.RebuildContent(BuildLayout);
        BuildHeader(shell);
        _rowsDirty = true;
    }

    public override void OnStart()
    {
        base.OnStart();
        SessionEditConsent.Changed += OnEditConsentChanged;
        RefreshLocalAccess();
    }

    public override void OnDestroy()
    {
        SessionEditConsent.Changed -= OnEditConsentChanged;
        _accessView.Dispose();
        base.OnDestroy();
    }

    private void OnEditConsentChanged(World world, User user)
    {
        if (!IsDestroyed && ReferenceEquals(world, World))
            RefreshLocalAccess();
    }

    // handle, then the component's name. the handle pulls the component's card again
    private void BuildHeader(PanelShell shell)
    {
        var bar = shell.EnsureHeaderContent();
        bar.DestroyChildren();
        var layout = bar.GetOrAttachComponent<HorizontalLayout>();
        layout.Spacing.Value = RowGap;
        layout.PaddingLeft.Value = 4f;
        layout.StretchWidth.Value = false;
        layout.StretchHeight.Value = true;
        var ui = new UIBuilder(bar);
        InspectorUI.ApplyTheme(ui, Slot);

        ui.PushStyle().MinWidth(LeadWidth).PreferredWidth(LeadWidth).FlexibleWidth(0f);
        var handle = ui.Next("Handle");
        ui.PopStyle();
        var backing = handle.AttachComponent<Image>();
        backing.Tint.Value = color.Transparent;
        backing.CornerRadius.Value = DashTheme.RadiusChip;
        var press = handle.AttachComponent<PointerElement>();
        var shade = press.AddStateTint(backing.Tint, color.Transparent);
        shade.HoverColor.Value = HandleHover;
        shade.PushedColor.Value = HandlePressed;
        var glyphUi = new UIBuilder(handle);
        InspectorUI.ApplyTheme(glyphUi, Slot);
        var glyph = glyphUi.Text("≡", InspectorUI.FontSize + 2f, InspectorUI.MutedColor);
        InspectorUI.FillParent(glyph.RectTransform!);
        glyph.HorizontalAlignment.Value = TextHorizontalAlignment.Center;
        glyph.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        var grip = bar.AttachComponent<ReferenceGripSource>();
        grip.GrabArea.Target = handle;
        _grip.Target = grip;

        ui.PushStyle().MinWidth(0f).FlexibleWidth(1f);
        var name = ui.Text("", DashTheme.FontTitle, InspectorUI.TextColor);
        ui.PopStyle();
        InspectorUI.FillParent(name.RectTransform!);
        name.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        name.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        name.Ellipsis.Value = true;
        name.RichText.Value = false;
        _name.Target = name;
    }

    // the slot line with the open button, then the rows in a scroll list filling the rest
    private void BuildLayout(UIBuilder ui)
    {
        var page = ui.Current;
        InspectorUI.ApplyTheme(ui, Slot);
        var layout = page.AttachComponent<VerticalLayout>();
        layout.Spacing.Value = RowGap;
        layout.PaddingLeft.Value = EdgeInset;
        layout.PaddingRight.Value = EdgeInset;
        layout.PaddingTop.Value = 6f;
        layout.PaddingBottom.Value = EdgeInset;
        layout.StretchWidth.Value = true;
        layout.StretchHeight.Value = false;

        var where = InspectorUI.FixedRow(page, "Where", InspectorUI.RowHeight, out var whereUi, Slot);
        where.GetComponent<HorizontalLayout>()!.PaddingRight.Value = 0f;
        whereUi.PushStyle().MinWidth(LeadWidth).PreferredWidth(LeadWidth).FlexibleWidth(0f);
        whereUi.Empty("Lead");
        whereUi.PopStyle();
        whereUi.PushStyle().MinWidth(0f).FlexibleWidth(1f);
        var line = whereUi.Text("", InspectorUI.FontSize, InspectorUI.MutedColor);
        whereUi.PopStyle();
        InspectorUI.FillParent(line.RectTransform!);
        line.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        line.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        line.Ellipsis.Value = true;
        // slot names are user content and can carry inline style tags, same as the inspector shows them
        line.RichText.Value = true;
        _where.Target = line;
        whereUi.PushStyle().TextColor(InspectorUI.AccentColor);
        _openButton.Target = InspectorUI.RelayButton(whereUi, this, "open", OpenInspector, OpenWidth).Slot;
        whereUi.PopStyle();

        var host = page.AddSlot("Rows");
        host.AttachComponent<RectTransform>();
        var hostLE = host.AttachComponent<LayoutElement>();
        hostLE.FlexibleHeight.Value = 1f;
        hostLE.MinHeight.Value = 200f;
        var scrollUi = new UIBuilder(host);
        InspectorUI.ApplyTheme(scrollUi, Slot);
        var scroll = scrollUi.ScrollRect(out var content, null, InspectorUI.PaneColor);
        scroll.RowsActOnRelease.Value = true;
        scroll.Slot.GetComponent<Image>()!.CornerRadius.Value = DashTheme.RadiusCard;
        InspectorUI.FillParent(scroll.Slot.GetComponent<RectTransform>()!);
        var rowsLayout = content.Slot.AttachComponent<VerticalLayout>();
        rowsLayout.Spacing.Value = 3f;
        rowsLayout.StretchWidth.Value = true;
        rowsLayout.StretchHeight.Value = false;
        _rows.Target = content.Slot;
    }

    public override void OnUpdate(float delta)
    {
        if (InspectorLock.Holds(this))
            return;
        if (!_accessView.IsReady || (_accessRefresh += delta) >= 0.25f)
        {
            _accessRefresh = 0f;
            RefreshLocalAccess();
        }
        if (World?.IsAuthority != true || Waiting)
            return;
        var (component, gone) = Showing();
        if (!_built || gone != _builtGone || !ReferenceEquals(component, _builtFor))
        {
            _rowsDirty = true;
            MarkChangeDirty();
            return;
        }
        if (!gone && (DisplayName(component!) != _componentName || (component!.Slot?.SlotName.Value ?? "") != _slotName))
        {
            using var keep = World.DataModelPermissions?.EnterUiUpkeep(this);
            Remember(component!);
            ShowNames(gone: false);
        }
    }

    public override void OnChanges()
    {
        base.OnChanges();
        if (InspectorLock.Holds(this))
            return;
        RefreshLocalAccess();
        if (World?.IsAuthority != true)
            return;
        using var keep = World.DataModelPermissions?.EnterUiUpkeep(this);
        if (Target.GetWasChangedAndClear())
            _rowsDirty = true;
        if (!_rowsDirty)
            return;
        _rowsDirty = false;
        Rebuild();
        RefreshLocalAccess();
    }

    // a ref still on its way, not a deleted one
    private bool Waiting => !Target.Value.IsNull && Target.Target == null && !Target.IsTargetRemoved && !_gone.Value;

    // a slot parked in the undo pen counts as gone. an undo puts it back whole or rebuilds it and aims Target at the
    // copy, the rows come back either way
    private (Component? Component, bool Gone) Showing()
    {
        var component = Target.Target;
        bool gone = component == null || component.Slot is not { IsDestroyed: false } slot || UndoGraveyard.Holds(slot);
        return (component, gone);
    }

    private static string DisplayName(Component component)
        => component is IInspectorNamed named ? named.InspectorName : EditorRowBuilder.NiceTypeName(component.GetType());

    private void Remember(Component component)
    {
        _componentName = DisplayName(component);
        _slotName = component.Slot?.SlotName.Value ?? "";
    }

    private void Rebuild()
    {
        var rows = _rows.Target;
        if (rows == null || rows.IsDestroyed || Waiting)
            return;
        var (component, gone) = Showing();
        if (_gone.Value != gone)
            _gone.Value = gone;
        _built = true;
        _builtFor = component;
        _builtGone = gone;
        if (!gone)
        {
            Remember(component!);
            if (!ReferenceEquals(_home.Target, component!.Slot))
                _home.Target = component.Slot!;
        }
        var home = _home.Target;
        bool homeLives = home is { IsDestroyed: false } && !UndoGraveyard.Holds(home);
        ShowNames(gone);
        if (_openButton.Target is { IsDestroyed: false } open && open.ActiveSelf.Value != homeLives)
            open.ActiveSelf.Value = homeLives;
        var card = gone ? null : component;
        if (_grip.Target is { IsDestroyed: false } grip && !ReferenceEquals(grip.Target.Target, card))
            grip.Target.Target = card!;

        rows.DestroyChildren();
        if (gone)
        {
            if (_componentName.Length > 0)
                BuildGoneNotice(rows, homeLives ? ComponentGone : SlotGone(_slotName));
        }
        else
        {
            if (InspectorAccessView.HasBoundary(component!.Slot))
                InspectorAccessView.BuildStatusHost(rows, Slot);
            SceneInspectorPanel.BuildComponentBody(rows, component!, Slot);
        }
        rows.GetComponent<ScrollContentSizer>()?.Invalidate();
    }

    private void ShowNames(bool gone)
    {
        if (_name.Target is { IsDestroyed: false } name)
        {
            // a generic type's name has angle brackets of its own, only the placeholder is styled
            bool styled = _componentName.Length == 0;
            if (name.RichText.Value != styled)
                name.RichText.Value = styled;
            LocaleTextRegistry.Bind(name, styled ? InspectorPartsLocale.TargetNull : LocaleText.Plain(_componentName));
            var tint = gone ? InspectorUI.MutedColor : InspectorUI.TextColor;
            if (name.Color.Value != tint)
                name.Color.Value = tint;
        }
        if (_where.Target is { IsDestroyed: false } where)
            LocaleTextRegistry.Bind(where, _slotName.Length > 0 ? On(_slotName) : LocaleText.Plain(""));
    }

    private void BuildGoneNotice(Slot rows, in LocaleText message)
    {
        InspectorUI.FixedRow(rows, "Gone", 96f, out var ui, Slot);
        ui.PushStyle().FlexibleWidth(1f);
        var text = ui.Text(in message, InspectorUI.FontSize, InspectorUI.MutedColor);
        ui.PopStyle();
        InspectorUI.FillParent(text.RectTransform!);
        text.HorizontalAlignment.Value = TextHorizontalAlignment.Center;
        text.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        text.WordWrap.Value = true;
        text.RichText.Value = false;
    }

    private void RefreshLocalAccess()
    {
        var (component, gone) = Showing();
        _accessView.Invalidate();
        _accessView.Refresh(this, gone ? null : component!.Slot,
            statusHost: _rows.Target?.FindChild("ConsentHost", recursive: false),
            pendingTarget: Waiting, scanHierarchy: false);
    }

    public void HandleInspectorAction(string argument, UIInteractionContext context)
    {
        var world = World;
        if (world != null && ReferenceEquals(context.Actor ?? world.LocalUser, world.LocalUser))
            HandleInspectorAction(argument);
    }

    public void HandleInspectorAction(string argument)
    {
        if (argument == "open")
            OpenFullInspector();
    }

    // a new inspector beside this window on the component's slot, the component already unfolded. a new panel like a
    // slot card opens, never a tab on whatever is near - xlinka
    private void OpenFullInspector()
    {
        var world = World;
        var component = Target.Target;
        var slot = component?.Slot ?? _home.Target;
        if (world == null || slot is not { IsDestroyed: false } || UndoGraveyard.Holds(slot))
            return;
        float across = ((Slot.GetComponent<PanelShell>()?.Size.Value.x ?? Width) + InspectorWidth) * 0.5f + SideGap;
        var at = Slot.GlobalPosition + Slot.GlobalRotation * new float3(across * Slot.GlobalScale.x, 0f, 0f);
        SceneInspectorPanel.SpawnAt(world, slot, at, panel =>
        {
            if (component is { IsDestroyed: false } && !SceneInspectorPanel.IsExpanded(panel.ExpandedComponents, component.ReferenceID.RawValue))
                panel.ExpandedComponents.Add(component.ReferenceID.RawValue);
        });
    }
}
