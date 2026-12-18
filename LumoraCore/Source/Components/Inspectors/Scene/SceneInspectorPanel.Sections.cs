// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Components.UI;
using Lumora.Core.Math;

namespace Lumora.Core.Components;

// one node per component so a section update leaves unrelated editors and active typing alone
public partial class SceneInspectorPanel
{
    private const string SectionNodeName = "Section";

    private sealed class DetailSection
    {
        public Component Component = null!;
        public Slot Node = null!;
        public bool Expanded;
    }

    // built and read on the authority only, it's the machine that builds the pane
    private readonly List<DetailSection> _sections = new();
    private Slot? _sectionsFor;
    private Slot? _componentsRow;
    // a section that should change while a field in it is being typed in, retried from the refresh until the typing
    // ends
    private bool _sectionsWaiting;

    // this machine's own focus, or the mark another machine's editor wrote
    private static bool BeingEdited(Slot? node)
    {
        if (node == null || node.IsDestroyed)
            return false;
        if (TextInput.Focused is { IsDestroyed: false, Slot: { } focused } && (ReferenceEquals(focused, node) || focused.IsDescendantOf(node)))
            return true;
        foreach (var editor in node.GetComponentsInChildren<EditorRow>())
        {
            if (editor.IsBeingEdited)
                return true;
        }
        return false;
    }

    private void ForgetSections()
    {
        _sections.Clear();
        _sectionsFor = null;
        _componentsRow = null;
        _sectionsWaiting = false;
    }

    // false when the pane shows something else and has to be built again whole
    private bool ReconcileComponents()
    {
        var container = _componentsContent.Target;
        var selected = Selected.Target;
        if (container == null || container.IsDestroyed || selected == null || selected.IsDestroyed
            || !ReferenceEquals(selected, _sectionsFor))
            return false;

        _sectionsWaiting = false;
        _builtOrder = OrderSignature(selected);
        var wanted = new List<Component>(InspectedComponents(selected));
        var wantedSet = new HashSet<Component>(wanted);
        for (int i = _sections.Count - 1; i >= 0; i--)
        {
            var section = _sections[i];
            if (section.Node is { IsDestroyed: false } && !section.Component.IsDestroyed && wantedSet.Contains(section.Component))
                continue;
            if (section.Node is { IsDestroyed: false } node)
                node.Destroy();
            _sections.RemoveAt(i);
        }

        // sections always come last, after the slot's own rows
        var nodes = new HashSet<Slot>();
        foreach (var section in _sections)
            nodes.Add(section.Node);
        int first = 0;
        foreach (var child in container.Children)
        {
            if (!nodes.Contains(child))
                first++;
        }

        bool changed = false;
        var placed = new List<DetailSection>(wanted.Count);
        for (int i = 0; i < wanted.Count; i++)
        {
            var component = wanted[i];
            var section = _sections.Find(s => ReferenceEquals(s.Component, component));
            bool expanded = IsExpanded(ExpandedComponents, component.ReferenceID.RawValue);
            if (section != null && section.Expanded != expanded)
            {
                if (BeingEdited(section.Node))
                {
                    _sectionsWaiting = true;
                }
                else
                {
                    section.Node.Destroy();
                    section = null;
                }
            }
            if (section == null)
            {
                section = BuildSection(container, component, first + i);
                changed = true;
            }
            else if (section.Node.SiblingIndex != first + i)
            {
                container.MoveChildToIndex(section.Node, first + i);
                changed = true;
            }
            placed.Add(section);
        }
        _sections.Clear();
        _sections.AddRange(placed);

        if (_componentsRow is { IsDestroyed: false } row && row.ActiveSelf.Value != wanted.Count > 0)
            row.ActiveSelf.Value = wanted.Count > 0;
        if (changed)
        {
            RefreshLocalAccess(scanHierarchy: false);
            container.GetComponent<ScrollContentSizer>()?.Invalidate();
        }
        return true;
    }

    private DetailSection BuildSection(Slot container, Component component, int insertIndex)
    {
        var node = container.AddSlot(SectionNodeName);
        node.AttachComponent<RectTransform>();
        var nodeLayout = node.AttachComponent<VerticalLayout>();
        nodeLayout.Spacing.Value = SectionSpacing;
        nodeLayout.StretchWidth.Value = true;
        nodeLayout.StretchHeight.Value = false;
        if (insertIndex >= 0)
            container.MoveChildToIndex(node, insertIndex);
        // code-drawn like every row on the pane, never saved with a copy of the panel
        node.Persistent.Value = false;

        var section = new DetailSection
        {
            Component = component,
            Node = node,
            Expanded = IsExpanded(ExpandedComponents, component.ReferenceID.RawValue),
        };
        // an open component is one card with room around it, so where it ends and the next starts reads at a glance.
        // a folded one is only its header, that already is a card - xlinka
        if (section.Expanded)
        {
            var room = node.AttachComponent<LayoutElement>();
            room.Margin.Value = new float4(0f, SectionGap, 0f, SectionGap);
            // only here for the margin, under the layout's own sizes or it zeroes the section's height - xlinka
            room.Precedence.Value = -1;
            var frame = node.AttachComponent<LookPlate>();
            frame.Tint.Value = InspectorLook.SectionFill;
            frame.Rim.Value = InspectorLook.SectionRim;
            frame.CornerRadius.Value = DashTheme.RadiusCard;
        }
        BuildComponentSection(node, component, section.Expanded);
        return section;
    }

    private static Slot SectionHeaderOf(Slot child)
        => child.Name.Value == SectionNodeName && child.ChildCount > 0 ? child.Children[0] : child;

    private const float HeaderHeight = InspectorUI.RowHeight + 6f;
    private const float BodyIndent = 16f;
    private const float SectionGap = 5f;
    // the open rows stay this far off the card's edge - xlinka
    private const float BodyInset = 7f;

    private void BuildComponentSection(Slot container, Component component, bool expanded)
    {
        ulong componentId = component.ReferenceID.RawValue;

        var header = InspectorUI.FixedRow(container, component.GetType().Name, HeaderHeight, out var ui, Slot);
        header.GetComponent<HorizontalLayout>()!.PaddingRight.Value = 5f;
        var card = header.AttachComponent<LookPlate>();
        card.Tint.Value = InspectorUI.HeaderColor;
        card.Rim.Value = InspectorLook.HeaderRim;
        card.CornerRadius.Value = DashTheme.RadiusCard;

        // only the handle at the left pulls the component's card so a squeeze while pressing anything else on the
        // header never hands one over
        var headerSource = header.AttachComponent<ReferenceGripSource>();
        headerSource.Target.Target = component;
        BuildComponentHandle(ui, component, headerSource);

        ui.PushStyle().MinWidth(26f).PreferredWidth(26f).FlexibleWidth(0f);
        var fold = ui.Next("Button");
        ui.PopStyle();
        var foldButton = InspectorLook.MarkButton(fold, expanded ? "chevron-down" : "forward", 15f, InspectorLook.Ink, InspectorUI.AccentColor, InspectorUI.AccentColor);
        BindRelay(foldButton, $"comp:{componentId}");

        ui.PushStyle().MinWidth(24f).PreferredWidth(24f).FlexibleWidth(0f);
        var kind = ui.Next("Kind");
        ui.PopStyle();
        InspectorLook.Mark(kind, InspectorLook.CategoryIcon(component.GetType()), 18f, InspectorUI.TextColor);

        ui.PushStyle();
        ui.FlexibleWidth(1f);
        var nameText = ui.Text(component is IInspectorNamed named ? named.InspectorName : EditorRowBuilder.NiceTypeName(component.GetType()),
            InspectorUI.FontSize + 1f, InspectorUI.TextColor);
        InspectorUI.FillParent(nameText.RectTransform!);
        nameText.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        nameText.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        nameText.Ellipsis.Value = true;
        InspectorLook.Embolden(nameText, Slot);
        ui.PopStyle();

        if (component.TryGetField("Enabled") is IField enabledField)
        {
            ui.PushStyle();
            ui.MinWidth(46f);
            ui.PreferredWidth(46f);
            ui.FlexibleWidth(0f);
            var editorHost = ui.Next("Enabled");
            var editorUi = new UIBuilder(editorHost);
            InspectorUI.ApplyTheme(editorUi, Slot);
            editorHost.AttachComponent<BoolEditor>().Setup(enabledField, "", editorUi);
            ui.PopStyle();
        }

        if (Gizmos.GizmoHelper.CanGizmo(component))
        {
            ui.PushStyle();
            ui.TextColor(InspectorUI.MutedColor);
            ui.BackgroundColor(InspectorLook.Well);
            var gizmoButton = InspectorUI.RelayButton(ui, this, $"gizmo:{componentId}", InspectorLocale.SectionGizmo, 44f);
            ui.PopStyle();
            if (gizmoButton.Slot.GetComponent<Image>() is { } plate)
                plate.CornerRadius.Value = InspectorLook.WellRadius;
            var light = gizmoButton.Slot.AttachComponent<ComponentGizmoLight>();
            light.Target.Target = component;
            light.Label.Target = gizmoButton.Slot.GetComponentInChildren<Text>()!;
        }

        bool stays = component is UI.ContextMenuSystem { IsPersonsMenu: true };
        if (!WorldConfigLock.IsConfigComponent(component))
        {
            InspectorLook.Button(ui, this, $"dupcomp:{componentId}", InspectorLocale.SectionDuplicate, 76f, "copy", InspectorLook.Tone.Sunk, InspectorUI.FontSize - 2f);

            if (stays)
            {
                ui.PushStyle();
                ui.MinWidth(46f).PreferredWidth(46f).FlexibleWidth(0f);
                var kept = ui.Text(InspectorLocale.ComponentStays, InspectorUI.FontSize, InspectorUI.MutedColor);
                kept.HorizontalAlignment.Value = TextHorizontalAlignment.Center;
                kept.VerticalAlignment.Value = TextVerticalAlignment.Middle;
                ui.PopStyle();
            }
            else
            {
                InspectorLook.IconButton(ui, this, $"remove:{componentId}", "trash", 32f, InspectorLook.Danger, 15f, backed: true);
            }
        }

        if (expanded)
            BuildComponentBody(SectionBody(container), component, Slot);
    }

    // the open rows sit in a little from the card with a faint line down their left
    private static Slot SectionBody(Slot node)
    {
        var body = node.AddSlot("Body");
        body.AttachComponent<RectTransform>();
        var layout = body.AttachComponent<VerticalLayout>();
        layout.Spacing.Value = SectionSpacing;
        layout.PaddingLeft.Value = BodyIndent;
        layout.PaddingTop.Value = 2f;
        layout.PaddingRight.Value = BodyInset;
        layout.PaddingBottom.Value = BodyInset;
        layout.StretchWidth.Value = true;
        layout.StretchHeight.Value = false;
        var rule = body.AttachComponent<EdgeRule>();
        rule.Tint.Value = InspectorLook.Guide;
        rule.Inset.Value = 7f;
        return body;
    }

    // everything under an open component's header. the component window builds the very same rows so both stay one
    // editor - xlinka
    internal static void BuildComponentBody(Slot container, Component component, Slot theme)
    {
        if (component is UI.ContextMenuSystem { IsPersonsMenu: true })
        {
            InspectorUI.FixedRow(container, "Stays", 40f, out var why, theme);
            why.FlexibleWidth(1f);
            var line = why.Text(InspectorLocale.OwnMenuStays, InspectorUI.FontSize, InspectorUI.MutedColor);
            line.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
            line.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        }

        BuildComponentNote(container, component, theme);

        // thumb first so a slot full of textures reads at a glance without scrolling past every field
        if (component is Lumora.Core.Assets.IAssetProvider<Lumora.Core.Assets.TextureAsset> picture)
            TexturePreview.Build(container, picture, theme);
        else if (component is Lumora.Core.Assets.IAssetProvider<Lumora.Core.Assets.LightmapAsset> lightmap)
            LightmapPreview.Build(container, lightmap, theme);

        if (component is ICustomInspectorUI { InspectorBodyFirst: true } first)
            BuildCustomBody(container, first, theme);

        if (component is ICustomEditorRows custom)
        {
            var customHost = container.AddSlot("Custom");
            customHost.AttachComponent<RectTransform>();
            var hostLE = customHost.AttachComponent<LayoutElement>();
            hostLE.MinHeight.Value = 60f;
            var customUi = new UIBuilder(customHost);
            InspectorUI.ApplyTheme(customUi, theme);
            try { custom.BuildEditorRows(customUi); }
            catch { /* the component's own guards log it, leave the host empty */ }
        }
        else
        {
            WorkerInspectorBuilder.BuildMemberRows(component, container, theme);
        }

        WorkerInspectorBuilder.BuildMethodRows(component, container, theme);

        // custom body like mesh stats goes AFTER the reflected rows
        if (component is ICustomInspectorUI { InspectorBodyFirst: false } extra)
            BuildCustomBody(container, extra, theme);
    }

    private static void BuildCustomBody(Slot container, ICustomInspectorUI body, Slot theme)
    {
        var bodyHost = container.AddSlot("CustomBody");
        bodyHost.AttachComponent<RectTransform>();
        var bodyLayout = bodyHost.AttachComponent<VerticalLayout>();
        bodyLayout.Spacing.Value = 2f;
        bodyLayout.StretchWidth.Value = true;
        bodyLayout.StretchHeight.Value = false;
        var bodyUi = new UIBuilder(bodyHost);
        InspectorUI.ApplyTheme(bodyUi, theme);
        try { body.BuildInspectorBody(bodyUi); }
        catch { /* a broken body must not take the section down, leave the host empty */ }
    }
}
