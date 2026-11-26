// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using Helio.UI;
using Lumora.Core.Assets;
using Lumora.Core.Components.Scripting;
using Lumora.Core.Localization;
using Lumora.Core.Scripting;
using Lumora.Script;
using Lumora.Shading;

namespace Lumora.Core.Components.Assets;

// no shader text travels, every machine compiles the graph it has
// a graph with a problem keeps the last shader that compiled -xlinka
[ComponentCategory("Assets/Materials")]
public sealed class ShaderGraphSource : DynamicAssetProvider<ShaderSourceAsset>, ICustomInspectorUI, IInspectorActionHandler,
    IAssetSlotDependencies
{
    public readonly SyncRef<ScriptGraphSpace> Graph = new();

    public readonly SyncRef<CustomShaderMaterial> Material = new();

    private string _source = string.Empty;
    private string _idle = string.Empty;
    private ShaderProgram? _program;
    private ShaderProgram? _taken;
    private ScriptGraphSpace? _compiledFrom;
    private bool _compileQueued;
    private bool _attempted;

    // last compile, failed or not
    public ShaderProgram? LastProgram => _program;

    // last shader that compiled, what the material uses
    public string Source => _source;

    public ShaderProgram? WornProgram => _taken;

    public bool IsGraphOpen => Graph.Target is { IsDestroyed: false, IsShown: true };

    protected override void OnAssetCreated(ShaderSourceAsset asset)
    {
    }

    // compile waits a frame cos a copied, loaded or received orb only gets its wires once all of it is there
    // a shader from half a graph costs the material every property only the whole graph declares
    protected override void UpdateAsset(ShaderSourceAsset asset)
    {
        if ((!_attempted || !ReferenceEquals(_compiledFrom, Graph.Target)) && !_compileQueued)
        {
            _compileQueued = true;
            if (World is { } world)
                world.RunSynchronously(CompileQueued);
            else
                _compileQueued = false;
        }
        asset.SetSource(_source);
    }

    private void CompileQueued()
    {
        _compileQueued = false;
        if (IsDestroyed)
            return;
        if (WaitForCheck())
            return;
        Compile();
        MarkChangeDirty();
    }

    // only a switched-off graph compiles here. switched-on ones check on a worker, one a frame, via TakeCheck
    // compiling here too reads every graph of a world on the main thread during load, no thanks -xlinka
    private bool WaitForCheck()
    {
        var space = Graph.Target;
        if (space is not { IsDestroyed: false } || !space.Enabled.Value || space.Slot is not { IsDestroyed: false, IsActive: true }
            || !ReferenceEquals(space.ShaderSource.Target, this))
            return false;
        _compiledFrom = space;
        _attempted = true;
        if (space.IsChecked && space.LastShader is { } checkedShader && Take(checkedShader))
            MarkChangeDirty();
        return true;
    }

    protected override void OnAssetCleared()
    {
    }

    // worker check result for a switched-on graph, on every machine
    internal void TakeCheck(ScriptGraphSpace space, ShaderProgram program)
    {
        if (!ReferenceEquals(space, Graph.Target))
            return;
        _compiledFrom = space;
        if (Take(program))
            MarkChangeDirty();
    }

    // a graph switched off before its first check would leave the material with no shader
    internal void CompileIfNone(ScriptGraphSpace space)
    {
        if (IsDestroyed || _program != null || !ReferenceEquals(space, Graph.Target))
            return;
        Compile();
        MarkChangeDirty();
    }

    // compiles from the graph's nodes, open or not
    public void CompileNow()
    {
        Compile();
        MarkChangeDirty();
    }

    private void Compile()
    {
        var space = Graph.Target;
        _compiledFrom = space;
        _attempted = true;
        if (space == null || space.IsDestroyed)
        {
            _program = null;
            return;
        }
        var build = ScriptGraphPacking.Build(space.Board, withPositions: false);
        if (ShaderGraphLanguage.Instance.Check(build.Graph).Shader is { } program)
            Take(program);
    }

    private bool Take(ShaderProgram program)
    {
        _program = program;
        if (!program.Succeeded)
            return false;
        var idle = program.Idle.Count == 0 ? string.Empty : string.Join("\n", program.Idle.Select(u => u.Declaration));
        if (program.Source == _source && idle == _idle)
            return false;
        if (_taken != null && World is { IsAuthority: true })
            CarryRenames(_taken, program);
        _taken = program;
        _source = program.Source;
        _idle = idle;
        return true;
    }

    // a renamed property node keeps its property under the new name on every material using this graph, so drives,
    // cards and undo steps holding it stay valid
    // matched by node not name, host only since the list lives there -xlinka
    private void CarryRenames(ShaderProgram before, ShaderProgram after)
    {
        var was = new Dictionary<string, string>(StringComparer.Ordinal);
        var oldNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var uniform in before.Uniforms.Concat(before.Idle))
        {
            oldNames.Add(uniform.Name);
            if (uniform.NodeId != null)
                was.TryAdd(uniform.NodeId, uniform.Name);
        }
        var newNames = new HashSet<string>(after.Uniforms.Concat(after.Idle).Select(u => u.Name), StringComparer.Ordinal);
        List<(string From, string To)>? renames = null;
        foreach (var uniform in after.Uniforms.Concat(after.Idle))
        {
            if (uniform.NodeId == null || !was.TryGetValue(uniform.NodeId, out var old) || old == uniform.Name
                || newNames.Contains(old) || oldNames.Contains(uniform.Name))
                continue;
            (renames ??= new()).Add((old, uniform.Name));
        }
        if (renames == null)
            return;
        using (World?.DataModelPermissions?.EnterSystemBypass())
        {
            foreach (var material in Wearers())
            {
                foreach (var (from, to) in renames)
                {
                    ShaderUniformParam? param = null;
                    bool taken = false;
                    foreach (var candidate in material.Parameters)
                    {
                        if (candidate.Name.Value == from)
                            param ??= candidate;
                        else if (candidate.Name.Value == to)
                            taken = true;
                    }
                    if (param != null && !taken)
                        param.Name.Value = to;
                }
            }
        }
    }

    private List<CustomShaderMaterial> Wearers()
    {
        var found = new List<CustomShaderMaterial>();
        if (Material.Target is { IsDestroyed: false } own && ReferenceEquals(own.Shader.Target, this))
            found.Add(own);
        try
        {
            foreach (var reference in References)
            {
                if (reference is Networking.Sync.SyncElement { Parent: CustomShaderMaterial { IsDestroyed: false } material }
                    && ReferenceEquals(material.Shader.Target, this) && !found.Contains(material))
                    found.Add(material);
            }
        }
        catch (InvalidOperationException)
        {
            // concurrent changes are picked up by the next rename - xlinka
        }
        return found;
    }

    public string IdleDeclarations => _idle;

    public IAssetProvider<TextureAsset>? TextureFor(string uniform)
    {
        if (Material.Target is not { IsDestroyed: false } material)
            return null;
        foreach (var param in material.Parameters)
        {
            if (param.Name.Value == uniform)
                return param.Texture.Target;
        }
        return null;
    }

    // sets a uniform's texture on the material, same as a texture dropped on a card's texture slot
    // creates the property if the host hasn't yet, the host keeps it by name when it rebuilds the list for the new shader
    public ShaderUniformParam? AssignTexture(string uniform, IAssetProvider<TextureAsset>? texture)
    {
        if (Material.Target is not { IsDestroyed: false } material || string.IsNullOrEmpty(uniform))
            return null;
        var param = material.Parameters.FirstOrDefault(p => p.Name.Value == uniform);
        if (param == null)
        {
            param = material.Parameters.Add();
            param.Name.Value = uniform;
            param.Type.Value = ShaderUniformType.Texture2D;
        }
        param.Texture.Target = texture!;
        return param;
    }

    // the nodes are the shader, so saving an object with this material saves the graph too
    public IEnumerable<Slot> SlotDependencies
    {
        get
        {
            if (Graph.Target is { IsDestroyed: false, Slot: { IsDestroyed: false } slot })
                yield return slot;
        }
    }

    public void HandleInspectorAction(string argument)
    {
        if (argument == "togglegraph")
            ShaderGraphMaterials.SetOpen(this, !IsGraphOpen);
    }

    public void BuildInspectorBody(UIBuilder ui)
    {
        var space = Graph.Target;
        bool hasGraph = space != null && !space.IsDestroyed;
        int nodes = hasGraph ? space!.Nodes.Count() : 0;
        var state = !hasGraph ? AssetStatsLocale.None
            : AssetStatsLocale.GraphState(!space!.Packed.Value, nodes, !space.Slot.IsActive);
        StatRow(ui, AssetStatsLocale.Graph, state);
        if (_program == null)
        {
            StatRow(ui, AssetStatsLocale.Shader, AssetStatsLocale.NotCompiledHere);
        }
        else
        {
            var errors = _program.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
            StatRow(ui, AssetStatsLocale.Shader, errors.Count == 0 ? AssetStatsLocale.Compiled : AssetStatsLocale.Problems(errors.Count));
            if (errors.Count > 0)
                StatRow(ui, LocaleText.Empty, errors[0].Message);
            StatRow(ui, AssetStatsLocale.Properties, _program.Uniforms.Count.ToString());
            StatRow(ui, AssetStatsLocale.TextureReads, _program.TextureSamples.ToString());
        }
        if (hasGraph)
        {
            InspectorUI.FixedRow(ui.Root, "Graph", 30f, out var rowUi, ui.Root);
            InspectorUI.RelayButton(rowUi, this, "togglegraph", IsGraphOpen ? AssetStatsLocale.CloseGraph : AssetStatsLocale.OpenGraph, 0f);
        }
    }

    private static void StatRow(UIBuilder ui, in LocaleText label, in LocaleText value)
    {
        // theme from the hosting panel's UI tree, this component's slot has no UITheme above it
        InspectorUI.FixedRow(ui.Root, label.Fallback ?? string.Empty, 24f, out var rowUi, ui.Root);
        rowUi.PushStyle();
        rowUi.MinWidth(150f);
        rowUi.PreferredWidth(190f);
        rowUi.FlexibleWidth(0f);
        var labelText = rowUi.Text(in label, InspectorUI.FontSize - 1f, InspectorUI.MutedColor);
        InspectorUI.FillParent(labelText.RectTransform!);
        labelText.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        labelText.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        rowUi.PopStyle();
        rowUi.PushStyle();
        rowUi.FlexibleWidth(1f);
        var valueText = rowUi.Text(in value, InspectorUI.FontSize - 1f, InspectorUI.TextColor);
        InspectorUI.FillParent(valueText.RectTransform!);
        valueText.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        valueText.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        rowUi.PopStyle();
    }
}
