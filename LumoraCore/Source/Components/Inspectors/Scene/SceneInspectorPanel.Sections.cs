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
        BuildComponentSection(node, component, section.Expanded);
        return section;
    }

    private static Slot SectionHeaderOf(Slot child)
        => child.Name.Value == SectionNodeName && child.ChildCount > 0 ? child.Children[0] : child;

    private void BuildComponentSection(Slot container, Component component, bool expanded)
    {
        ulong componentId = component.ReferenceID.RawValue;

        var header = InspectorUI.FixedRow(container, component.GetType().Name, InspectorUI.RowHeight + 4f, out var ui, Slot);
        var headerImage = header.AttachComponent<Image>();
        headerImage.Tint.Value = InspectorUI.HeaderColor;
        headerImage.CornerRadius.Value = DashTheme.RadiusControl;

        // only the handle at the left pulls the component's card so a squeeze while pressing anything else on the
        // header never hands one over
        var headerSource = header.AttachComponent<ReferenceGripSource>();
        headerSource.Target.Target = component;
        BuildComponentHandle(ui, component, headerSource);

        ui.PushStyle();
        ui.BackgroundColor(color.Transparent);
        ui.TextColor(InspectorUI.MutedColor);
        SetChipColors(InspectorUI.RelayButton(ui, this, $"comp:{componentId}", expanded ? "v" : ">", 26f), color.Transparent);
        ui.PopStyle();

        ui.PushStyle();
        ui.FlexibleWidth(1f);
        var nameText = ui.Text(component is IInspectorNamed named ? named.InspectorName : EditorRowBuilder.NiceTypeName(component.GetType()),
            InspectorUI.FontSize + 1f, InspectorUI.TextColor);
        InspectorUI.FillParent(nameText.RectTransform!);
        nameText.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        nameText.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        ui.PopStyle();

        if (component.TryGetField("Enabled") is IField enabledField)
        {
            ui.PushStyle();
            ui.MinWidth(28f);
            ui.PreferredWidth(28f);
            ui.FlexibleWidth(0f);
            var editorHost = ui.Next("Enabled");
            editorHost.AttachComponent<HorizontalLayout>();
            var editorUi = new UIBuilder(editorHost);
            InspectorUI.ApplyTheme(editorUi, Slot);
            editorHost.AttachComponent<BoolEditor>().Setup(enabledField, "", editorUi);
            ui.PopStyle();
        }

        if (Gizmos.GizmoHelper.CanGizmo(component))
        {
            ui.PushStyle();
            ui.TextColor(InspectorUI.MutedColor);
            var gizmoButton = InspectorUI.RelayButton(ui, this, $"gizmo:{componentId}", InspectorLocale.SectionGizmo, 40f);
            ui.PopStyle();
            var light = gizmoButton.Slot.AttachComponent<ComponentGizmoLight>();
            light.Target.Target = component;
            light.Label.Target = gizmoButton.Slot.GetComponentInChildren<Text>()!;
        }

        bool stays = component is UI.ContextMenuSystem { IsPersonsMenu: true };
        if (!WorldConfigLock.IsConfigComponent(component))
        {
            InspectorUI.RelayButton(ui, this, $"dupcomp:{componentId}", InspectorLocale.SectionDuplicate, 46f);

            ui.PushStyle();
            if (stays)
            {
                ui.MinWidth(46f).PreferredWidth(46f).FlexibleWidth(0f);
                var kept = ui.Text(InspectorLocale.ComponentStays, InspectorUI.FontSize, InspectorUI.MutedColor);
                kept.HorizontalAlignment.Value = TextHorizontalAlignment.Center;
                kept.VerticalAlignment.Value = TextVerticalAlignment.Middle;
            }
            else
            {
                ui.TextColor(InspectorUI.DangerColor).FontSize(InspectorUI.FontSize + 3f);
                InspectorUI.RelayButton(ui, this, $"remove:{componentId}", "×", 30f);
            }
            ui.PopStyle();
        }

        if (expanded)
            BuildComponentBody(container, component, Slot);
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
