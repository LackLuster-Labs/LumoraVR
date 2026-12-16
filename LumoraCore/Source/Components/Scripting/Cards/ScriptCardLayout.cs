// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Math;
using Lumora.Core.Scripting;
using Lumora.Script;

namespace Lumora.Core.Components.Scripting;

// canvas units from the card's top-left, y up
public sealed class ScriptCardLayout
{
    public const float PreviewSize = 200f;
    public const float CompactWidth = 144f;
    public const float CompactHeight = 56f;

    public List<ScriptCardPort> Left { get; } = new();
    public List<ScriptCardPort> Right { get; } = new();
    public List<ScriptCardPort> Settings { get; } = new();
    public int ProblemLines { get; private set; }
    public bool Readout { get; private set; }
    public bool CallButton { get; private set; }
    public bool Preview { get; private set; }
    public bool OutputWell { get; private set; }

    public float InputLabelWidth { get; private set; } = 80f;
    public float OutputLabelWidth { get; private set; } = 104f;
    public float EditorWidth { get; private set; } = 180f;
    public float EditorLeft => ScriptEditorStyle.PortInset + InputLabelWidth + 10f;
    public float OutputLeft => Width - ScriptEditorStyle.PortInset - OutputLabelWidth;
    public float Width { get; private set; } = ScriptEditorStyle.CardWidth;
    public int OptionsRows { get; private set; }
    public bool OptionsOpen { get; set; }

    // the open drawer's own height, 0 till its first page is out
    public float OptionsHeight { get; set; }

    public bool AddInput { get; private set; }
    public bool AddOutput { get; private set; }
    private bool AddRow => AddInput || AddOutput;

    // true shows the button that takes over the called Functions ports, on this machine only
    public bool Offer { get; set; }
    public bool Compact { get; private set; }

    // a row under the problems for the node's comment from the text form
    public bool NoteLine { get; private set; }
    public float NoteTop => ProblemTop(ProblemLines);
    public float OfferTop => NoteTop + (NoteLine ? ScriptEditorStyle.RowHeight : 0f);
    public float OptionsTop => OfferTop + (Offer ? ScriptEditorStyle.RowHeight : 0f) + ScriptEditorStyle.Padding;

    public int PortRows => System.Math.Max(Left.Count, Right.Count);

    public float ExtraHeight => Readout || CallButton ? ScriptEditorStyle.RowHeight * 1.5f : 0f;

    public float PreviewHeight => Preview ? PreviewSize + ScriptEditorStyle.Padding
        : OutputWell ? OutputWellHeight + ScriptEditorStyle.Padding : 0f;

    // preview square with the driven materials beside it, then a button row and a status row
    public static float OutputWellHeight => PreviewSize + ScriptEditorStyle.RowHeight * 2f;

    public float Height => Compact ? CompactHeight
        : ScriptEditorStyle.HeaderHeight + (PortRows + Settings.Count + (AddRow ? 1 : 0) + ProblemLines + (NoteLine ? 1 : 0) + (Offer ? 1 : 0)) * ScriptEditorStyle.RowHeight
        + ExtraHeight + PreviewHeight + ScriptEditorStyle.Padding * 2f
        + (OptionsOpen ? MathF.Max(OptionsHeight, OptionsRows * ScriptEditorStyle.RowHeight) + ScriptEditorStyle.Padding : 0f);

    public float RowTop(int row) => Compact
        ? (CompactHeight - ScriptEditorStyle.RowHeight) * 0.5f + row * ScriptEditorStyle.RowHeight
        : ScriptEditorStyle.HeaderHeight + ScriptEditorStyle.Padding + row * ScriptEditorStyle.RowHeight;

    public float SettingTop(int index) => RowTop(PortRows + index);

    public float AddTop => RowTop(PortRows + Settings.Count);

    public float ExtraTop => RowTop(PortRows + Settings.Count + (AddRow ? 1 : 0));

    public float PreviewTop => ExtraTop + ExtraHeight;

    public float ProblemTop(int line) => PreviewTop + PreviewHeight + line * ScriptEditorStyle.RowHeight;

    public static ScriptCardLayout For(ScriptGraphNode node, int problemLines)
    {
        var overload = node.Overload;
        var layout = For(overload, node.ShaderSpace != null, problemLines);
        if (overload == null)
            layout.OptionsRows = string.IsNullOrEmpty(node.Signature.Value) ? 0 : 1;
        else if (ScriptCardDrawer.HasPage(node))
            layout.OptionsRows = 1;
        else
            layout.OptionsRows = (overload.Definition.IsGeneric || ScriptGraphEditing.SignatureChoices(node).Count > 1 ? 1 : 0)
                + (overload.Definition.IsVariadic || overload.Definition.GrowsPicks || overload.Definition.GrowsRepeats ? 1 : 0)
                + (overload.Definition.GrowsExits ? 1 : 0);
        layout.NoteLine = !layout.Compact && ScriptNodeCard.NoteOf(node).Length > 0;
        return layout;
    }

    // card layout from the node's ports alone, for placing a node before a slot holds it
    // options drawer not counted, it only adds height once opened and cards start shut
    public static ScriptCardLayout For(NodeOverload? overload, bool preview, int problemLines)
    {
        var layout = new ScriptCardLayout { ProblemLines = System.Math.Clamp(problemLines, 0, ScriptEditorStyle.MaxProblemLines) };
        if (overload == null)
        {
            layout.ProblemLines = System.Math.Max(layout.ProblemLines, 1);
            return layout;
        }

        foreach (var input in overload.FlowInputs)
            layout.Left.Add(new ScriptCardPort(input, ScriptCardHandleKind.FlowInput, null));
        if (overload.Definition.Kind == NodeKind.Relay && layout.ProblemLines == 0)
        {
            layout.Compact = true;
            layout.Width = CompactWidth;
            foreach (var input in overload.Inputs)
            {
                if (input.IsFixed)
                    continue;
                layout.Left.Add(new ScriptCardPort(input.Name, ScriptCardHandleKind.DataInput, input.Type));
            }
            foreach (var exit in overload.FlowOutputs)
                layout.Right.Add(new ScriptCardPort(exit, ScriptCardHandleKind.FlowOutput, null));
            foreach (var output in overload.Outputs)
                layout.Right.Add(new ScriptCardPort(output.Name, ScriptCardHandleKind.DataOutput, output.Type));
            return layout;
        }
        switch (overload.Definition.Kind)
        {
            case NodeKind.StoredVariable:
                layout.Settings.Add(new ScriptCardPort("name", ScriptCardHandleKind.DataInput, ScriptTypes.String));
                layout.Settings.Add(new ScriptCardPort("initial", ScriptCardHandleKind.DataInput, overload.Outputs[0].Type));
                break;
            case NodeKind.WriteVariable:
                layout.Settings.Add(new ScriptCardPort("var", ScriptCardHandleKind.Variable, null));
                break;
            case NodeKind.Function:
                layout.Settings.Add(new ScriptCardPort("name", ScriptCardHandleKind.DataInput, ScriptTypes.String));
                break;
            case NodeKind.Return:
            case NodeKind.CallFunction:
            case NodeKind.EvaluateFunction:
                layout.Settings.Add(new ScriptCardPort("fn", ScriptCardHandleKind.Variable, null));
                break;
            case NodeKind.Await when overload.Definition.IsScriptCall:
                layout.Settings.Add(new ScriptCardPort("function", ScriptCardHandleKind.DataInput, ScriptTypes.String));
                break;
            case NodeKind.Event when overload.Definition.TakesSource:
                layout.Settings.Add(new ScriptCardPort("source", ScriptCardHandleKind.DataInput,
                    ScriptTypes.TryGet(overload.Definition.SourceType, out var sourceType) ? sourceType : ScriptTypes.Get("slot")));
                break;
            case NodeKind.Display:
            case NodeKind.Pulse:
                layout.Readout = true;
                break;
            case NodeKind.Event when overload.Definition.TakesInterval:
                layout.Settings.Add(new ScriptCardPort("seconds", ScriptCardHandleKind.DataInput, ScriptTypes.Float));
                break;
            case NodeKind.Event when overload.PayloadType == typeof(CallPressed):
                layout.CallButton = true;
                break;
        }
        // an old card under a former name doesnt show the inputs it never had -xlinka
        bool hasInputs = false;
        foreach (var input in overload.Inputs)
        {
            if (input.IsFixed)
                continue;
            hasInputs = true;
            (input.IsSetting ? layout.Settings : layout.Left).Add(new ScriptCardPort(input.Name, ScriptCardHandleKind.DataInput, input.Type));
        }

        foreach (var exit in overload.FlowOutputs)
            layout.Right.Add(new ScriptCardPort(exit, ScriptCardHandleKind.FlowOutput, null));
        foreach (var output in overload.Outputs)
            layout.Right.Add(new ScriptCardPort(output.Name, ScriptCardHandleKind.DataOutput, output.Type));
        // a methods ports come from its signature so no buttons to add one
        layout.AddInput = overload.Definition.HasPorts && !overload.Definition.IsMethodCall;
        layout.AddOutput = layout.AddInput || overload.Definition.Kind == NodeKind.Return;
        layout.Preview = preview && overload.Outputs.Count > 0;
        layout.OutputWell = preview && overload.Definition.ClrType == typeof(Lumora.Shading.MaterialOutput);
        foreach (var port in layout.Left)
            layout.InputLabelWidth = MathF.Max(layout.InputLabelWidth, LabelWidth(port.Name));
        foreach (var port in layout.Settings)
            layout.InputLabelWidth = MathF.Max(layout.InputLabelWidth, LabelWidth(port.Name));
        foreach (var port in layout.Right)
            layout.OutputLabelWidth = MathF.Max(layout.OutputLabelWidth, LabelWidth(port.Name));
        bool hasEditor = hasInputs || layout.Settings.Count > 0;
        float leftWidth = hasEditor ? layout.EditorLeft + layout.EditorWidth : ScriptEditorStyle.PortInset + layout.InputLabelWidth;
        layout.Width = MathF.Max(ScriptEditorStyle.CardWidth,
            leftWidth + ScriptEditorStyle.ColumnGap + layout.OutputLabelWidth + ScriptEditorStyle.PortInset);
        return layout;
    }

    private static float LabelWidth(string name)
        => System.Math.Clamp(name.Length * ScriptEditorStyle.FontSize * 0.6f + 12f, 80f, 260f);

    // wire anchor for a port on the card edge, canvas units
    public bool TryAnchor(ScriptCardHandleKind kind, string port, out float2 point)
    {
        point = default;
        if (kind == ScriptCardHandleKind.Material)
        {
            if (!OutputWell)
                return false;
            point = new float2(10f + PreviewSize * 0.5f, -(PreviewTop + PreviewSize * 0.5f));
            return true;
        }
        bool left = kind is ScriptCardHandleKind.FlowInput or ScriptCardHandleKind.DataInput;
        var list = left ? Left : Right;
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i].Kind != kind || list[i].Name != port)
                continue;
            float y = -(RowTop(i) + ScriptEditorStyle.RowHeight * 0.5f);
            point = new float2(left ? 0f : Width, y);
            return true;
        }
        return false;
    }
}
