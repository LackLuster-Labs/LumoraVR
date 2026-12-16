// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Reflection;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.UI;
using Lumora.Core.Localization;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Networking.Session;
using Lumora.Core.Math;
using Lumora.Core.Scripting;

namespace Lumora.Core.Components;

[ComponentCategory("Utility/Inspectors")]
public class MaterialInspectorPanel : Component, IInspectorActionHandler
{
    public readonly SyncRef<MaterialProvider> Target;

    // shader source starts folded, typed fields first, code box is opt-in at the bottom
    public readonly Sync<bool> SourceExpanded;

    private readonly SyncRef<Slot> _content;
    private readonly SyncRef<Text> _title;

    private bool _rowsDirty;
    private bool _hadShaderSource;
    private bool _graphWasOpen;
    private int _builtShape;
    private CustomShaderMaterial? _hookedMaterial;
    private readonly InspectorAccessView _accessView = new();
    private float _accessRefresh;

    private static readonly LocaleText Title = "MaterialInspector.Title".AsLocale("Material");
    private static readonly LocaleText NoMaterial = "MaterialInspector.None".AsLocale("<none>");
    private static LocaleText Header(string type, string slot) => "MaterialInspector.Header".AsLocale("{0} on {1}", type, slot);
    private static readonly LocaleText Uniforms = "MaterialInspector.Section.Uniforms".AsLocale("UNIFORMS");
    private static readonly LocaleText NoUniforms = "MaterialInspector.NoUniforms".AsLocale("no uniforms");
    private static readonly LocaleText Diagnostics = "MaterialInspector.Section.Diagnostics".AsLocale("DIAGNOSTICS");
    private static readonly LocaleText GraphSection = "MaterialInspector.Section.Graph".AsLocale("SHADER GRAPH");
    private static readonly LocaleText OpenGraph = "MaterialInspector.OpenGraph".AsLocale("Open graph");
    private static readonly LocaleText CloseGraph = "MaterialInspector.CloseGraph".AsLocale("Close graph");
    private static readonly LocaleText SourceSection = "MaterialInspector.Section.Source".AsLocale("SHADER SOURCE");
    private static readonly LocaleText EditSource = "MaterialInspector.EditSource".AsLocale("> Edit Source");
    private static readonly LocaleText HideSource = "MaterialInspector.HideSource".AsLocale("v Hide Source");

    public MaterialInspectorPanel()
    {
        Target = new SyncRef<MaterialProvider>(this);
        SourceExpanded = new Sync<bool>(this, false);
        _content = new SyncRef<Slot>(this);
        _title = new SyncRef<Text>(this);
    }

    // action strings: fold/unfold the shader source, destroy the inspected material, undoable
    public void HandleInspectorAction(string argument)
    {
        if (InspectorAccessView.Refuses(Target.Target, InspectorAccessView.Actor(World)))
            return;
        if (argument == "togglesource")
        {
            // build the code editor under an active slot, an inactive one skips the layout pass and the bloody text never shapes
            SourceExpanded.Value = !SourceExpanded.Value;
            _rowsDirty = true;
            MarkChangeDirty();
            return;
        }
        if (argument == "togglegraph" && Target.Target is CustomShaderMaterial { Shader.Target: ShaderGraphSource graph })
        {
            ShaderGraphMaterials.SetOpen(graph, !graph.IsGraphOpen);
            return;
        }
        if (argument == "destroymat" && Target.Target is { IsDestroyed: false } material)
        {
            ComponentUndo.RecordDestroy(this, material);
            // OnUpdate's husk-close poll destroys the panel next frame
        }
    }

    public static MaterialInspectorPanel Spawn(World world, MaterialProvider material)
    {
        var panelSlot = NewSlot(world);
        InspectorSpawnPose.PlaceInFront(panelSlot, world, InspectorUI.PanelScale);
        return Fill(panelSlot, material);
    }

    // beside the thing it belongs to, still turned to the eyes. callers rotation with no head -xlinka
    public static MaterialInspectorPanel Spawn(World world, MaterialProvider material, float3 position, floatQ rotation)
    {
        var panelSlot = NewSlot(world);
        InspectorSpawnPose.PlaceAt(panelSlot, world, position, rotation, InspectorUI.PanelScale);
        return Fill(panelSlot, material);
    }

    private static Slot NewSlot(World world)
    {
        var panelSlot = world.RootSlot.AddSlot("Material Editor");
        panelSlot.Persistent.Value = false;
        panelSlot.Tag.Value = "Developer";
        return panelSlot;
    }

    private static MaterialInspectorPanel Fill(Slot panelSlot, MaterialProvider material)
    {
        var panel = panelSlot.AttachComponent<MaterialInspectorPanel>();
        panel.Target.Target = material;
        return panel;
    }

    public override void OnAttach()
    {
        base.OnAttach();

        var theme = Slot.GetOrAttachComponent<UITheme>();

        var shell = Slot.GetOrAttachComponent<PanelShell>();
        shell.SetTitle(Title);
        shell.Size.Value = new float2(920f, 1120f);
        theme.ApplyTo(shell);

        shell.RebuildContent(BuildLayout);
        _rowsDirty = true;
    }

    private void BuildLayout(UIBuilder ui)
    {
        var page = ui.Current;
        InspectorUI.ApplyTheme(ui, Slot);

        var vLayout = page.AttachComponent<VerticalLayout>();
        vLayout.Spacing.Value = 6f;
        vLayout.PaddingLeft.Value = 8f;
        vLayout.PaddingRight.Value = 8f;
        vLayout.PaddingTop.Value = 8f;
        vLayout.PaddingBottom.Value = 8f;
        vLayout.StretchWidth.Value = true;
        vLayout.StretchHeight.Value = false;

        InspectorUI.FixedRow(page, "Header", 40f, out var headerUi, Slot);
        headerUi.PushStyle();
        headerUi.FlexibleWidth(1f);
        _title.Target = headerUi.Text("", InspectorUI.FontSize + 2f, InspectorUI.TextColor);
        InspectorUI.FillParent(_title.Target.RectTransform!);
        _title.Target.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        _title.Target.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        // slot half of the title is user content with inline style tags
        _title.Target.RichText.Value = true;
        headerUi.PopStyle();

        // destroy is undoable, serialize then destroy, the panel closes itself after
        headerUi.PushStyle();
        headerUi.TextColor(InspectorUI.DangerColor);
        InspectorUI.RelayButton(headerUi, this, "destroymat", InspectorLocale.Destroy, 74f);
        headerUi.PopStyle();

        // scroll list fills the rest, rows stack from the top at fixed heights
        var host = page.AddSlot("Rows");
        host.AttachComponent<RectTransform>();
        var hostLE = host.AttachComponent<LayoutElement>();
        hostLE.FlexibleHeight.Value = 1f;
        hostLE.MinHeight.Value = 300f;

        var scrollUi = new UIBuilder(host);
        InspectorUI.ApplyTheme(scrollUi, Slot);
        var scroll = scrollUi.ScrollRect(out var content, null, InspectorUI.PaneColor);
        scroll.RowsActOnRelease.Value = true;
        scroll.Slot.GetComponent<Image>()!.CornerRadius.Value = DashTheme.RadiusCard;
        InspectorUI.FillParent(scroll.Slot.GetComponent<RectTransform>()!);

        var contentLayout = content.Slot.AttachComponent<VerticalLayout>();
        contentLayout.Spacing.Value = 3f;
        contentLayout.StretchWidth.Value = true;
        contentLayout.StretchHeight.Value = false;
        _content.Target = content.Slot;
    }

    public override void OnUpdate(float delta)
    {
        if (!_accessView.IsReady || (_accessRefresh += delta) >= 0.25f)
        {
            _accessRefresh = 0f;
            RefreshLocalAccess();
        }
        if (World?.IsAuthority != true)
            return;
        using var keep = World.DataModelPermissions?.EnterUiUpkeep(this);

        // close when the inspected material dies
        // RawTarget cos a destroyed refs Target already reads null and null must NOT close a fresh panel
        if (Target.RawTarget is { IsDestroyed: true })
        {
            Slot.Destroy();
            return;
        }

        // shader asset loading after first render never touches Parameters, nothing else re-renders the rows
        // without this edge watch diagnostics stay stale
        if (Target.Target is CustomShaderMaterial custom)
        {
            bool hasSource = !string.IsNullOrWhiteSpace(custom.Shader.Asset?.Source);
            if (hasSource != _hadShaderSource)
            {
                _rowsDirty = true;
                MarkChangeDirty();
            }
            // the node tool opens and closes the graph too, so the button tracks it here
            if (custom.Shader.Target is ShaderGraphSource graph && graph.IsGraphOpen != _graphWasOpen)
            {
                _rowsDirty = true;
                MarkChangeDirty();
            }
            // a recompile changes a property's type or range in place, rebuild its row
            if (ParameterShape(custom) != _builtShape)
            {
                _rowsDirty = true;
                MarkChangeDirty();
            }
        }

        NudgeUnregisteredEditor();
    }

    public override void OnStart()
    {
        base.OnStart();
        SessionEditConsent.Changed += OnEditConsentChanged;
        RefreshLocalAccess();
    }

    private void RefreshLocalAccess()
    {
        _accessView.Invalidate();
        _accessView.Refresh(this, Target.Target?.Slot,
            statusHost: _content.Target?.FindChild("ConsentHost", recursive: false),
            pendingTarget: !Target.Value.IsNull && Target.Target == null, scanHierarchy: false);
    }

    private void OnEditConsentChanged(World world, User user)
    {
        if (!IsDestroyed && ReferenceEquals(world, World))
            RefreshLocalAccess();
    }

    // scroll content freezes its child list once clean, a late-built host misses enumeration and stays 0-tall, ffs
    // self-heal, force a re-enumerate while expanded and not laid out. afterwards a cheap height check per frame -xlinka
    private void NudgeUnregisteredEditor()
    {
        if (!SourceExpanded.Value)
            return;

        var content = _content.Target;
        var host = content?.FindChild("CodeEditor", recursive: false);
        var hostRt = host?.GetComponent<RectTransform>();
        if (hostRt == null)
            return;
        if (hostRt.ArrangedRect.height > 1f)
            return; // laid out, nothing to do

        var contentRt = content!.GetComponent<RectTransform>();
        contentRt?.MarkChangeDirty();   // content self-dirty so the cached-layout pass cant skip it
        contentRt?.Canvas?.MarkDirty(); // full pass, re-measure + re-register every child
    }

    public override void OnChanges()
    {
        base.OnChanges();
        RefreshLocalAccess();
        if (World?.IsAuthority != true)
            return;
        using var keep = World.DataModelPermissions?.EnterUiUpkeep(this);

        if (Target.GetWasChangedAndClear())
            _rowsDirty = true;

        if (!_rowsDirty)
            return;
        _rowsDirty = false;

        HookParameterEvents();
        RebuildRows();
        RefreshLocalAccess();
    }

    public override void OnDestroy()
    {
        SessionEditConsent.Changed -= OnEditConsentChanged;
        _accessView.Dispose();
        UnhookParameterEvents();
        base.OnDestroy();
    }

    // param list changes, shader reparse or remote edit, re-render the rows
    // flag and defer like the list editor so nothing rebuilds mid-mutation
    private void HookParameterEvents()
    {
        var material = Target.Target as CustomShaderMaterial;
        if (ReferenceEquals(material, _hookedMaterial))
            return;
        UnhookParameterEvents();
        _hookedMaterial = material;
        if (material != null)
        {
            ((ISyncList)material.Parameters).ElementsAdded += OnParamsChanged;
            ((ISyncList)material.Parameters).ElementsRemoved += OnParamsChanged;
        }
    }

    private void UnhookParameterEvents()
    {
        if (_hookedMaterial != null)
        {
            ((ISyncList)_hookedMaterial.Parameters).ElementsAdded -= OnParamsChanged;
            ((ISyncList)_hookedMaterial.Parameters).ElementsRemoved -= OnParamsChanged;
            _hookedMaterial = null;
        }
    }

    private void OnParamsChanged(ISyncList list, int index, int count)
    {
        _rowsDirty = true;
        MarkChangeDirty();
    }

    // hash of each property's name, type and range. value and texture left out, the row's editor follows those
    private static int ParameterShape(CustomShaderMaterial material)
    {
        var hash = new HashCode();
        foreach (var param in material.Parameters)
        {
            hash.Add(param.Name.Value);
            hash.Add(param.Type.Value);
            hash.Add(param.IsColor.Value);
            hash.Add(param.HasRange.Value);
            hash.Add(param.Range.Value);
        }
        return hash.ToHashCode();
    }

    private void RebuildRows()
    {
        var content = _content.Target;
        if (content == null || content.IsDestroyed)
            return;

        var material = Target.Target;
        var title = _title.Target;
        if (title != null && !title.IsDestroyed)
            LocaleTextRegistry.Bind(title, material == null
                ? NoMaterial
                : Header(ComponentLabels.Of(material.GetType()), material.Slot?.SlotName.Value ?? string.Empty));

        content.DestroyChildren();
        if (material == null || material.IsDestroyed)
            return;

        if (InspectorAccessView.HasBoundary(material.Slot))
            InspectorAccessView.BuildStatusHost(content, Slot);

        // gripping the title pulls the material's card. wired here not in BuildLayout, Target is only set after the
        // shell builds
        // the title is plain text so no press lands there by accident
        if (title != null && !title.IsDestroyed)
        {
            var headerSource = title.Slot.GetComponent<ReferenceGripSource>()
                ?? title.Slot.AttachComponent<ReferenceGripSource>();
            headerSource.Target.Target = material;
            headerSource.GrabArea.Target = title.Slot;
        }

        var custom = material as CustomShaderMaterial;
        _hadShaderSource = custom != null && !string.IsNullOrWhiteSpace(custom.Shader.Asset?.Source);
        _builtShape = custom != null ? ParameterShape(custom) : 0;

        // member rows minus the raw Parameters list, which gets its own rows below
        // [Group] fields open sections like the generic builder
        string? currentGroup = null;
        for (int i = 0; i < material.SyncMemberCount; i++)
        {
            var fieldInfo = material.GetSyncMemberFieldInfo(i);
            if (fieldInfo?.GetCustomAttribute<HideInInspectorAttribute>() != null)
                continue;
            var member = material.GetSyncMember(i);
            if (member == null)
                continue;
            if (custom != null && ReferenceEquals(member, custom.Parameters))
                continue;
            var group = fieldInfo?.GetCustomAttribute<GroupAttribute>();
            if (group != null && !string.Equals(group.Name, currentGroup, StringComparison.Ordinal))
            {
                InspectorUI.SectionHeader(content, group.Name.ToUpperInvariant(), Slot);
                currentGroup = group.Name;
            }
            EditorRowBuilder.Build(member, material.GetSyncMemberName(i), fieldInfo, content, Slot);
        }

        if (custom != null)
        {
            InspectorUI.SectionHeader(content, Uniforms, Slot);
            int paramCount = 0;
            foreach (var param in custom.Parameters)
            {
                BuildParamRow(content, param);
                paramCount++;
            }
            if (paramCount == 0)
                BuildCenteredLabel(content, NoUniforms);
        }

        WorkerInspectorBuilder.BuildMethodRows(material, content, Slot);

        // diagnostics block, the sandbox verdict for custom shaders, goes last
        // a Poiyomi materials body is its whole property layout with its own headers
        if (material is ICustomInspectorUI extra)
        {
            if (material is not PoiyomiMaterial)
                InspectorUI.SectionHeader(content, Diagnostics, Slot);
            var bodyHost = content.AddSlot("CustomBody");
            bodyHost.AttachComponent<RectTransform>();
            var bodyLayout = bodyHost.AttachComponent<VerticalLayout>();
            bodyLayout.Spacing.Value = 2f;
            bodyLayout.StretchWidth.Value = true;
            bodyLayout.StretchHeight.Value = false;
            var bodyUi = new UIBuilder(bodyHost);
            InspectorUI.ApplyTheme(bodyUi, Slot);
            try { extra.BuildInspectorBody(bodyUi); }
            catch { /* a broken body mustnt take the panel down, leave the host empty */ }
        }

        // a graph writes this material's code so edit it there
        // applying from the source box repoints the material at a hand-written copy and leaves the graph wired to
        // nothing -xlinka
        if (custom?.Shader.Target is ShaderGraphSource graph)
        {
            _graphWasOpen = graph.IsGraphOpen;
            InspectorUI.SectionHeader(content, GraphSection, Slot);
            InspectorUI.FixedRow(content, "GraphToggle", InspectorUI.RowHeight, out var graphUi, Slot);
            graphUi.PushStyle();
            graphUi.TextColor(InspectorUI.AccentColor);
            InspectorUI.RelayButton(graphUi, this, "togglegraph", _graphWasOpen ? CloseGraph : OpenGraph, 0f);
            graphUi.PopStyle();
        }
        // shader source LAST and FOLDED by default so the code box doesn't take over the panel -xlinka
        else if (custom != null)
        {
            InspectorUI.SectionHeader(content, SourceSection, Slot);
            InspectorUI.FixedRow(content, "SourceToggle", InspectorUI.RowHeight, out var toggleUi, Slot);
            toggleUi.PushStyle();
            toggleUi.TextColor(InspectorUI.AccentColor);
            InspectorUI.RelayButton(toggleUi, this, "togglesource",
                SourceExpanded.Value ? HideSource : EditSource, 0f);
            toggleUi.PopStyle();
            // built ONLY when expanded and always ACTIVE, the editor text needs a live layout pass to shape and an
            // inactive slot never gets one
            // collapse rebuilds without it
            if (SourceExpanded.Value)
                BuildCodeEditor(content, custom);
        }

        // NudgeUnregisteredEditor in OnUpdate fixes the late-built hosts registration while expanded, nothing to arm here -xlinka
    }

    private void BuildCenteredLabel(Slot content, in LocaleText label)
    {
        InspectorUI.FixedRow(content, "Label", InspectorUI.RowHeight, out var ui, Slot);
        ui.PushStyle();
        ui.FlexibleWidth(1f);
        var text = ui.Text(in label, InspectorUI.FontSize, InspectorUI.TextColor);
        InspectorUI.FillParent(text.RectTransform!);
        text.HorizontalAlignment.Value = TextHorizontalAlignment.Center;
        text.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        ui.PopStyle();
    }

    // chip + fixed-width name, then an editor for the type filling the rest
    private void BuildParamRow(Slot content, ShaderUniformParam param)
    {
        string name = string.IsNullOrEmpty(param.Name.Value) ? "uniform" : param.Name.Value;
        bool isTexture = param.Type.Value.IsTexture();
        // texture uniforms get the 96px preview block, matrices and arrays a line per row, everything else is a
        // compact row
        float height = ShaderUniformParamEditor.Height(param);
        var row = InspectorUI.FixedRow(content, name, height, out var ui, Slot);

        var source = row.AttachComponent<ReferenceGripSource>();
        source.Target.Target = param;
        InspectorUI.MemberChip(ui, isTexture ? InspectorUI.AccentColor : InspectorUI.AxisZColor, source);

        ui.PushStyle();
        ui.MinWidth(150f);
        ui.PreferredWidth(190f);
        ui.FlexibleWidth(0f);
        var label = ui.Text($"{name}:", InspectorUI.FontSize, InspectorUI.MutedColor);
        InspectorUI.FillParent(label.RectTransform!);
        label.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        label.VerticalAlignment.Value = height > InspectorUI.RowHeight && height != ShaderUniformParamEditor.TextureRowHeight
            ? TextVerticalAlignment.Top : TextVerticalAlignment.Middle;
        ShaderUniformParamEditor.AttachDoc(label, param);
        ui.PopStyle();

        ui.PushStyle();
        ui.FlexibleWidth(1f);
        var editorArea = ui.Next("Editor");
        var areaLayout = editorArea.AttachComponent<HorizontalLayout>();
        areaLayout.Spacing.Value = 4f;
        areaLayout.StretchHeight.Value = true;
        ui.DescendInto(editorArea);
        ShaderUniformParamEditor.BuildValueEditor(editorArea, ui, param);
        ui.Ascend();
        ui.PopStyle();
    }

    // gdshader code editor with the material's current source
    // Apply writes a new local asset so the sandbox gate reruns and the params below reparse -xlinka
    private void BuildCodeEditor(Slot content, CustomShaderMaterial custom)
    {
        var host = content.AddSlot("CodeEditor");
        host.AttachComponent<RectTransform>();
        host.AttachComponent<LayoutElement>();
        var editor = host.AttachComponent<Lumora.Core.Components.UI.CodeEditor>();
        // autoGrow so no nested scroll chunk. the inner clip is a fixed canvas-space rect and cant ride the outer scroll -xlinka
        editor.Setup(custom, Slot, autoGrow: true);
    }
}
